using PaymentCore.Domain.Payouts;
using PaymentCore.Domain.Reconciliation;

namespace PaymentCore.UnitTests;

public class ReconcilerTests
{
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();

    private static BankStatementLine Line(Guid reference, long amount, string currency = "TRY") =>
        new($"BNK-{reference:N}", reference, amount, currency);

    [Fact]
    public void Identical_records_match()
    {
        var result = Reconciler.Compare(
            [Line(A, 100), Line(B, 200)],
            [new LedgerPayout(A, 100, "TRY", PayoutStatus.Completed), new LedgerPayout(B, 200, "TRY", PayoutStatus.Completed)]);

        Assert.Equal(2, result.Matched);
        Assert.Empty(result.Discrepancies);
    }

    [Fact]
    public void Bank_transfer_unknown_to_the_ledger_is_missing_in_ledger()
    {
        var result = Reconciler.Compare([Line(A, 100)], []);

        Assert.Equal(new Discrepancy(DiscrepancyKind.MissingInLedger, A, null, 100), Assert.Single(result.Discrepancies));
    }

    [Fact]
    public void Completed_payout_absent_from_the_statement_is_missing_in_bank()
    {
        var result = Reconciler.Compare([], [new LedgerPayout(A, 100, "TRY", PayoutStatus.Completed)]);

        Assert.Equal(new Discrepancy(DiscrepancyKind.MissingInBank, A, 100, null), Assert.Single(result.Discrepancies));
    }

    [Theory]
    [InlineData(99, "TRY")]
    [InlineData(100, "USD")]
    public void Different_amount_or_currency_is_a_mismatch(long bankAmount, string bankCurrency)
    {
        var result = Reconciler.Compare(
            [Line(A, bankAmount, bankCurrency)],
            [new LedgerPayout(A, 100, "TRY", PayoutStatus.Completed)]);

        Assert.Equal(DiscrepancyKind.AmountMismatch, Assert.Single(result.Discrepancies).Kind);
        Assert.Equal(0, result.Matched);
    }

    [Theory]
    [InlineData(PayoutStatus.Pending)]
    [InlineData(PayoutStatus.Failed)]
    public void Money_the_bank_moved_for_a_payout_the_ledger_did_not_complete_is_reported(PayoutStatus status)
    {
        var result = Reconciler.Compare([Line(A, 100)], [new LedgerPayout(A, 100, "TRY", status)]);

        Assert.Equal(DiscrepancyKind.NotCompletedInLedger, Assert.Single(result.Discrepancies).Kind);
    }

    [Fact]
    public void Pending_payout_the_bank_has_not_seen_is_not_a_discrepancy()
    {
        var result = Reconciler.Compare([], [new LedgerPayout(A, 100, "TRY", PayoutStatus.Pending)]);

        Assert.Empty(result.Discrepancies);
    }
}
