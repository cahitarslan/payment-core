using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PaymentCore.Domain.Accounts;
using PaymentCore.Domain.Ledger;

namespace PaymentCore.IntegrationTests;

/// <summary>
/// The tests that justify the design: they fire requests in parallel at a real
/// database and assert that money is neither created nor lost.
/// </summary>
public class ConcurrencyTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Concurrent_duplicates_of_one_request_charge_exactly_once()
    {
        var payer = await api.OpenWalletAsync(balance: 10_000);
        var payee = await api.OpenWalletAsync();
        var key = ApiFixture.NewKey();

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => api.PayAsync(payer.Id, payee.Id, 1_000, key)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var bodies = await Task.WhenAll(responses.Select(r => r.Content.ReadAsStringAsync()));
        Assert.Single(bodies.Distinct());
        Assert.Equal(1, responses.Count(r => !r.Headers.Contains("Idempotent-Replayed")));
        Assert.Equal(9_000, (await api.GetAccountAsync(payer.Id)).Balance);
        Assert.Equal(1, await api.QueryAsync(db => db.Payments.CountAsync(p => p.PayerAccountId == payer.Id)));
    }

    [Fact]
    public async Task Concurrent_payments_never_overdraw_a_wallet()
    {
        var payer = await api.OpenWalletAsync(balance: 1_000);
        var payee = await api.OpenWalletAsync();

        // 30 payments of 100 race for a balance that covers only 10 of them.
        var responses = await Task.WhenAll(
            Enumerable.Range(0, 30).Select(_ => api.PayAsync(payer.Id, payee.Id, 100, ApiFixture.NewKey())));

        var payments = await Task.WhenAll(responses.Select(r => r.Content.ReadFromJsonAsync<PaymentDto>()));
        Assert.Equal(10, payments.Count(p => p!.Status == "captured"));
        Assert.Equal(20, payments.Count(p => p!.Status == "declined"));
        Assert.Equal(0, (await api.GetAccountAsync(payer.Id)).Balance);
        Assert.Equal(1_000, (await api.GetAccountAsync(payee.Id)).Balance);
    }

    [Fact]
    public async Task Opposite_transfers_between_two_wallets_do_not_deadlock()
    {
        var a = await api.OpenWalletAsync(balance: 5_000);
        var b = await api.OpenWalletAsync(balance: 5_000);

        var responses = await Task.WhenAll(Enumerable.Range(0, 40).Select(i => i % 2 == 0
            ? api.PayAsync(a.Id, b.Id, 10, ApiFixture.NewKey())
            : api.PayAsync(b.Id, a.Id, 10, ApiFixture.NewKey())));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        Assert.Equal(5_000, (await api.GetAccountAsync(a.Id)).Balance);
        Assert.Equal(5_000, (await api.GetAccountAsync(b.Id)).Balance);
    }

    [Fact]
    public async Task Ledger_stays_balanced_and_matches_cached_balances_after_concurrent_load()
    {
        var wallets = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => api.OpenWalletAsync(balance: 2_000)));
        var random = new Random(42);
        var transfers = Enumerable.Range(0, 100).Select(_ =>
        {
            var from = random.Next(wallets.Length);
            var to = (from + 1 + random.Next(wallets.Length - 1)) % wallets.Length;
            return api.PayAsync(wallets[from].Id, wallets[to].Id, random.Next(1, 900), ApiFixture.NewKey());
        });

        await Task.WhenAll(transfers);

        var lines = await api.QueryAsync(db => db.JournalLines.AsNoTracking().ToListAsync());
        var accounts = await api.QueryAsync(db => db.Accounts.AsNoTracking().ToListAsync());

        // Rule 1: across the whole ledger, debits equal credits.
        Assert.Equal(
            lines.Where(l => l.Direction == EntryDirection.Debit).Sum(l => l.Amount),
            lines.Where(l => l.Direction == EntryDirection.Credit).Sum(l => l.Amount));

        // Rule 2: every cached balance equals the balance recomputed from the lines.
        foreach (var account in accounts)
        {
            var debits = lines.Where(l => l.AccountId == account.Id && l.Direction == EntryDirection.Debit).Sum(l => l.Amount);
            var credits = lines.Where(l => l.AccountId == account.Id && l.Direction == EntryDirection.Credit).Sum(l => l.Amount);
            var expected = account.Type == AccountType.Asset ? debits - credits : credits - debits;
            Assert.Equal(expected, account.Balance);
        }

        // Rule 3: no wallet is ever negative, and no money left the five wallets.
        Assert.All(accounts.Where(a => a.Type == AccountType.Liability), a => Assert.True(a.Balance >= 0));
        var after = await Task.WhenAll(wallets.Select(w => api.GetAccountAsync(w.Id)));
        Assert.Equal(10_000, after.Sum(w => w.Balance));
    }

    [Fact]
    public async Task Ledger_rows_cannot_be_updated_or_deleted()
    {
        await api.OpenWalletAsync(balance: 100);

        var update = await Assert.ThrowsAsync<PostgresException>(() =>
            api.QueryAsync(db => db.Database.ExecuteSqlRawAsync("UPDATE journal_lines SET amount = amount + 1")));
        var delete = await Assert.ThrowsAsync<PostgresException>(() =>
            api.QueryAsync(db => db.Database.ExecuteSqlRawAsync("DELETE FROM journal_entries")));

        Assert.Contains("append-only", update.MessageText, StringComparison.Ordinal);
        Assert.Contains("append-only", delete.MessageText, StringComparison.Ordinal);
    }
}
