using System.Net;
using System.Net.Http.Json;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using PaymentCore.BankSimulator;
using PaymentCore.Domain.Ledger;
using PaymentCore.Infrastructure.Messaging;

namespace PaymentCore.IntegrationTests;

/// <summary>
/// Payouts cross a process boundary: database, message broker, bank. These
/// tests break the bank in specific ways and assert the money still ends up in
/// exactly one place.
/// </summary>
public class PayoutTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Payout_is_accepted_at_once_and_completed_after_the_bank_confirms()
    {
        var wallet = await api.OpenWalletAsync(balance: 10_000);
        var settlementBefore = await api.SystemBalanceAsync("SYSTEM_SETTLEMENT_TRY");

        var response = await api.PayoutAsync(wallet.Id, 4_000, ApiFixture.NewKey());

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var accepted = (await response.Content.ReadFromJsonAsync<PayoutDto>())!;
        Assert.Equal("pending", accepted.Status);

        var payout = await api.WaitForPayoutAsync(accepted.Id);
        Assert.Equal("completed", payout.Status);
        Assert.NotNull(payout.BankTransferId);
        Assert.Equal(6_000, (await api.GetAccountAsync(wallet.Id)).Balance);
        Assert.Equal(settlementBefore - 4_000, await api.SystemBalanceAsync("SYSTEM_SETTLEMENT_TRY"));

        var kinds = await api.QueryAsync(db => db.JournalEntries
            .Where(e => e.ReferenceId == payout.Id).OrderBy(e => e.PostedAt).Select(e => e.Kind).ToListAsync());
        Assert.Equal([JournalEntryKind.PayoutRequested, JournalEntryKind.PayoutCompleted], kinds);
    }

    [Fact]
    public async Task Payout_the_bank_refuses_is_reversed_back_to_the_wallet()
    {
        var wallet = await api.OpenWalletAsync(balance: 10_000);

        var accepted = await api.RequestPayoutAsync(wallet.Id, 4_000, ApiFixture.ClosedIban);
        var payout = await api.WaitForPayoutAsync(accepted.Id);

        Assert.Equal("failed", payout.Status);
        Assert.Equal("account_closed", payout.FailureReason);
        Assert.Equal(10_000, (await api.GetAccountAsync(wallet.Id)).Balance);
    }

    [Fact]
    public async Task Bank_outage_shorter_than_the_retry_budget_is_invisible_to_the_customer()
    {
        var wallet = await api.OpenWalletAsync(balance: 10_000);
        api.Bank.SetFault(new FaultRequest(FaultMode.Unavailable, Count: 2));

        var accepted = await api.RequestPayoutAsync(wallet.Id, 1_000);
        var payout = await api.WaitForPayoutAsync(accepted.Id);

        Assert.Equal("completed", payout.Status);
        Assert.Equal(9_000, (await api.GetAccountAsync(wallet.Id)).Balance);
    }

    [Fact]
    public async Task Bank_that_moves_the_money_but_fails_to_answer_is_not_paid_twice()
    {
        var wallet = await api.OpenWalletAsync(balance: 10_000);

        // The bank books the transfer and then returns an error. The caller
        // cannot know the money moved, so it retries. Without the reference
        // acting as an idempotency key this would send the money twice.
        api.Bank.SetFault(new FaultRequest(FaultMode.BookThenFail, Count: 1));

        var accepted = await api.RequestPayoutAsync(wallet.Id, 2_500);
        var payout = await api.WaitForPayoutAsync(accepted.Id);

        Assert.Equal("completed", payout.Status);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var booked = api.Bank.Statement(today).Concat(api.Bank.Statement(today.AddDays(-1))).Where(t => t.Reference == payout.Id);
        Assert.Equal(2_500, Assert.Single(booked).Amount);
        Assert.Equal(7_500, (await api.GetAccountAsync(wallet.Id)).Balance);
    }

    [Fact]
    public async Task Message_delivered_twice_settles_the_payout_once()
    {
        var wallet = await api.OpenWalletAsync(balance: 10_000);
        var accepted = await api.RequestPayoutAsync(wallet.Id, 1_000);
        await api.WaitForPayoutAsync(accepted.Id);

        // Brokers deliver at least once. Simulate the duplicate.
        await api.QueryAsync(async db =>
        {
            db.OutboxMessages.Add(OutboxMessage.From(new PayoutRequested(accepted.Id), DateTimeOffset.UtcNow));
            return await db.SaveChangesAsync();
        });
        await WaitForOutboxAsync();

        var entries = await api.QueryAsync(db => db.JournalEntries.CountAsync(e => e.ReferenceId == accepted.Id));
        Assert.Equal(2, entries);
        Assert.Equal(9_000, (await api.GetAccountAsync(wallet.Id)).Balance);
    }

    [Fact]
    public async Task Payout_beyond_balance_is_rejected_and_reserves_nothing()
    {
        var wallet = await api.OpenWalletAsync(balance: 500);

        var response = await api.PayoutAsync(wallet.Id, 501, ApiFixture.NewKey());

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("insufficient_funds", (await response.Content.ReadFromJsonAsync<ProblemDto>())!.Code);
        Assert.Equal(500, (await api.GetAccountAsync(wallet.Id)).Balance);
    }

    [Fact]
    public async Task Retried_payout_request_creates_one_payout()
    {
        var wallet = await api.OpenWalletAsync(balance: 10_000);
        var key = ApiFixture.NewKey();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => api.PayoutAsync(wallet.Id, 1_000, key)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Accepted, r.StatusCode));
        Assert.Equal(1, await api.QueryAsync(db => db.Payouts.CountAsync(p => p.AccountId == wallet.Id)));
        var payout = (await responses[0].Content.ReadFromJsonAsync<PayoutDto>())!;
        await api.WaitForPayoutAsync(payout.Id);
        Assert.Equal(9_000, (await api.GetAccountAsync(wallet.Id)).Balance);
    }

    [Theory]
    [InlineData("")]
    [InlineData("TR33")]
    [InlineData("TR33 0006 1005 1978 6457 8413 26 !!")]
    public async Task Invalid_destination_is_rejected(string destination)
    {
        var wallet = await api.OpenWalletAsync(balance: 1_000);

        var response = await api.PayoutAsync(wallet.Id, 100, ApiFixture.NewKey(), destination);

        Assert.Equal("invalid_destination", (await response.Content.ReadFromJsonAsync<ProblemDto>())!.Code);
    }

    private async Task WaitForOutboxAsync()
    {
        for (var i = 0; i < 400; i++)
        {
            if (!await api.QueryAsync(db => db.OutboxMessages.AnyAsync(m => m.PublishedAt == null)))
            {
                // Published is not consumed: give the in-memory consumer a moment.
                await Task.Delay(300);
                return;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException("Outbox was not drained.");
    }
}
