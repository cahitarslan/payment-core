using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PaymentCore.Domain.Ledger;

namespace PaymentCore.IntegrationTests;

public class RefundTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Full_refund_returns_the_money_and_posts_a_reversing_entry()
    {
        var payer = await api.OpenWalletAsync(balance: 10_000);
        var payee = await api.OpenWalletAsync();
        var payment = await api.CapturePaymentAsync(payer.Id, payee.Id, 2_500);

        var response = await api.RefundAsync(payment.Id, amount: null, ApiFixture.NewKey());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var refund = (await response.Content.ReadFromJsonAsync<RefundDto>())!;
        Assert.Equal(2_500, refund.Amount);
        Assert.Equal("refunded", refund.PaymentStatus);
        Assert.Equal(10_000, (await api.GetAccountAsync(payer.Id)).Balance);
        Assert.Equal(0, (await api.GetAccountAsync(payee.Id)).Balance);

        // The original payment entry is untouched; the refund is a second entry.
        var kinds = await api.QueryAsync(db => db.JournalEntries
            .Where(e => e.ReferenceId == payment.Id || e.ReferenceId == refund.Id)
            .OrderBy(e => e.PostedAt)
            .Select(e => e.Kind)
            .ToListAsync());
        Assert.Equal([JournalEntryKind.Payment, JournalEntryKind.Refund], kinds);
    }

    [Fact]
    public async Task Partial_refunds_add_up_and_cannot_exceed_the_payment()
    {
        var payer = await api.OpenWalletAsync(balance: 1_000);
        var payee = await api.OpenWalletAsync();
        var payment = await api.CapturePaymentAsync(payer.Id, payee.Id, 1_000);

        var first = await (await api.RefundAsync(payment.Id, 300, ApiFixture.NewKey())).Content.ReadFromJsonAsync<RefundDto>();
        var second = await (await api.RefundAsync(payment.Id, 600, ApiFixture.NewKey())).Content.ReadFromJsonAsync<RefundDto>();
        var tooMuch = await api.RefundAsync(payment.Id, 101, ApiFixture.NewKey());
        var rest = await (await api.RefundAsync(payment.Id, amount: null, ApiFixture.NewKey())).Content.ReadFromJsonAsync<RefundDto>();
        var afterEverything = await api.RefundAsync(payment.Id, 1, ApiFixture.NewKey());

        Assert.Equal("partially_refunded", first!.PaymentStatus);
        Assert.Equal(900, second!.PaymentRefundedAmount);
        Assert.Equal("refund_exceeds_payment", (await tooMuch.Content.ReadFromJsonAsync<ProblemDto>())!.Code);
        Assert.Equal(100, rest!.Amount);
        Assert.Equal("refunded", rest.PaymentStatus);
        Assert.Equal("payment_not_refundable", (await afterEverything.Content.ReadFromJsonAsync<ProblemDto>())!.Code);
        Assert.Equal(1_000, (await api.GetAccountAsync(payer.Id)).Balance);
    }

    [Fact]
    public async Task Retried_refund_is_replayed_and_refunds_once()
    {
        var payer = await api.OpenWalletAsync(balance: 1_000);
        var payee = await api.OpenWalletAsync();
        var payment = await api.CapturePaymentAsync(payer.Id, payee.Id, 1_000);
        var key = ApiFixture.NewKey();

        var first = await api.RefundAsync(payment.Id, 400, key);
        var retry = await api.RefundAsync(payment.Id, 400, key);

        Assert.Equal(await first.Content.ReadAsStringAsync(), await retry.Content.ReadAsStringAsync());
        Assert.Equal("true", retry.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal(400, (await api.GetAccountAsync(payer.Id)).Balance);
    }

    [Fact]
    public async Task Concurrent_refunds_never_return_more_than_was_paid()
    {
        var payer = await api.OpenWalletAsync(balance: 1_000);
        var payee = await api.OpenWalletAsync();
        var payment = await api.CapturePaymentAsync(payer.Id, payee.Id, 1_000);

        // 10 refunds of 300 race for a payment that covers only 3 of them.
        var responses = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ => api.RefundAsync(payment.Id, 300, ApiFixture.NewKey())));

        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));
        Assert.Equal(900, (await api.GetAccountAsync(payer.Id)).Balance);
        Assert.Equal(100, (await api.GetAccountAsync(payee.Id)).Balance);
        var fetched = await api.Client.GetFromJsonAsync<PaymentDto>($"/payments/{payment.Id}");
        Assert.Equal(900, fetched!.RefundedAmount);
    }

    [Fact]
    public async Task Refund_fails_cleanly_when_the_payee_has_already_spent_the_money()
    {
        var payer = await api.OpenWalletAsync(balance: 1_000);
        var payee = await api.OpenWalletAsync();
        var someoneElse = await api.OpenWalletAsync();
        var payment = await api.CapturePaymentAsync(payer.Id, payee.Id, 1_000);
        await api.CapturePaymentAsync(payee.Id, someoneElse.Id, 800);

        var response = await api.RefundAsync(payment.Id, 500, ApiFixture.NewKey());

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("insufficient_funds", (await response.Content.ReadFromJsonAsync<ProblemDto>())!.Code);
        var fetched = await api.Client.GetFromJsonAsync<PaymentDto>($"/payments/{payment.Id}");
        Assert.Equal("captured", fetched!.Status);
        Assert.Equal(0, fetched.RefundedAmount);
    }

    [Fact]
    public async Task Declined_and_unknown_payments_cannot_be_refunded()
    {
        var payer = await api.OpenWalletAsync(balance: 100);
        var payee = await api.OpenWalletAsync();
        var declined = await api.CapturePaymentAsync(payer.Id, payee.Id, 500);

        var onDeclined = await api.RefundAsync(declined.Id, null, ApiFixture.NewKey());
        var onUnknown = await api.RefundAsync(Guid.NewGuid(), null, ApiFixture.NewKey());

        Assert.Equal("payment_not_refundable", (await onDeclined.Content.ReadFromJsonAsync<ProblemDto>())!.Code);
        Assert.Equal(HttpStatusCode.NotFound, onUnknown.StatusCode);
    }
}
