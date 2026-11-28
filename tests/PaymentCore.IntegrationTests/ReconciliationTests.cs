using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;

namespace PaymentCore.IntegrationTests;

public class ReconciliationTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Ledger_and_bank_agree_after_normal_operation()
    {
        var wallet = await api.OpenWalletAsync(balance: 10_000);
        var completed = await api.WaitForPayoutAsync((await api.RequestPayoutAsync(wallet.Id, 1_000)).Id);
        var failed = await api.WaitForPayoutAsync((await api.RequestPayoutAsync(wallet.Id, 2_000, ApiFixture.ClosedIban)).Id);

        var report = await RunAsync();

        Assert.True(report.Ledger.Balanced);
        Assert.Empty(report.Ledger.AccountsOutOfSync);
        Assert.DoesNotContain(report.Bank.Discrepancies, d => d.Reference == completed.Id || d.Reference == failed.Id);
        Assert.True(report.Bank.Matched >= 1);
    }

    [Fact]
    public async Task Transfer_the_ledger_never_asked_for_is_reported()
    {
        var stray = api.Bank.Inject(Guid.NewGuid(), 777, "TRY");

        var report = await RunAsync();

        var discrepancy = Assert.Single(report.Bank.Discrepancies, d => d.Reference == stray.Reference);
        Assert.Equal("missing_in_ledger", discrepancy.Kind);
        Assert.Equal(777, discrepancy.BankAmount);
        Assert.False(report.Clean);
        api.Bank.Forget(stray.Reference);
    }

    [Fact]
    public async Task Payout_the_bank_has_no_record_of_is_reported()
    {
        var wallet = await api.OpenWalletAsync(balance: 5_000);
        var payout = await api.WaitForPayoutAsync((await api.RequestPayoutAsync(wallet.Id, 1_500)).Id);
        api.Bank.Forget(payout.Id);

        var report = await RunAsync();

        var discrepancy = Assert.Single(report.Bank.Discrepancies, d => d.Reference == payout.Id);
        Assert.Equal("missing_in_bank", discrepancy.Kind);
        Assert.Equal(1_500, discrepancy.LedgerAmount);
        api.Bank.Inject(payout.Id, 1_500, "TRY");
    }

    [Fact]
    public async Task Amount_that_differs_between_ledger_and_bank_is_reported()
    {
        var wallet = await api.OpenWalletAsync(balance: 5_000);
        var payout = await api.WaitForPayoutAsync((await api.RequestPayoutAsync(wallet.Id, 1_500)).Id);
        api.Bank.Inject(payout.Id, 1_499, "TRY");

        var report = await RunAsync();

        var discrepancy = Assert.Single(report.Bank.Discrepancies, d => d.Reference == payout.Id);
        Assert.Equal("amount_mismatch", discrepancy.Kind);
        Assert.Equal((1_500, 1_499), (discrepancy.LedgerAmount, discrepancy.BankAmount));
        api.Bank.Inject(payout.Id, 1_500, "TRY");
    }

    [Fact]
    public async Task Balance_changed_behind_the_ledgers_back_is_reported()
    {
        var wallet = await api.OpenWalletAsync(balance: 5_000);

        // Someone "fixes" a balance by hand. The ledger lines still say 5,000.
        await api.QueryAsync(db => db.Database.ExecuteSqlAsync($"UPDATE accounts SET balance = 4999 WHERE id = {wallet.Id}"));

        var report = await RunAsync();

        var account = Assert.Single(report.Ledger.AccountsOutOfSync, a => a.Id == wallet.Id);
        Assert.Equal((4_999, 5_000), (account.Balance, account.LedgerBalance));
        Assert.False(report.Clean);
        await api.QueryAsync(db => db.Database.ExecuteSqlAsync($"UPDATE accounts SET balance = 5000 WHERE id = {wallet.Id}"));
    }

    private async Task<ReportDto> RunAsync() =>
        (await api.Client.GetFromJsonAsync<ReportDto>($"/reconciliation?date={DateTime.UtcNow:yyyy-MM-dd}"))!;

    private sealed record ReportDto(bool Clean, LedgerDto Ledger, BankDto Bank, List<PendingDto> PendingPayouts);

    private sealed record LedgerDto(bool Balanced, List<OutOfSyncDto> AccountsOutOfSync);

    private sealed record OutOfSyncDto(Guid Id, long Balance, long LedgerBalance);

    private sealed record BankDto(int StatementLines, int Matched, List<DiscrepancyDto> Discrepancies);

    private sealed record DiscrepancyDto(string Kind, Guid Reference, long? LedgerAmount, long? BankAmount);

    private sealed record PendingDto(Guid Id, long Amount);
}
