using PaymentCore.Domain.Payouts;

namespace PaymentCore.Domain.Reconciliation;

/// <summary>One transfer as the bank's end-of-day statement reports it.</summary>
public sealed record BankStatementLine(string BankTransferId, Guid Reference, long Amount, string Currency);

/// <summary>What the ledger knows about a payout the statement mentions or should mention.</summary>
public sealed record LedgerPayout(Guid Id, long Amount, string Currency, PayoutStatus Status);

public enum DiscrepancyKind
{
    /// <summary>The bank moved money for a reference the ledger has never seen.</summary>
    MissingInLedger = 1,

    /// <summary>The ledger says the bank booked this payout on the day, the statement does not have it.</summary>
    MissingInBank = 2,

    /// <summary>Both sides have the transfer, with different amounts or currencies.</summary>
    AmountMismatch = 3,

    /// <summary>The bank moved the money but the ledger has not completed the payout (still pending, or reversed).</summary>
    NotCompletedInLedger = 4,
}

public sealed record Discrepancy(DiscrepancyKind Kind, Guid Reference, long? LedgerAmount, long? BankAmount);

public sealed record ReconciliationResult(int Matched, IReadOnlyList<Discrepancy> Discrepancies);

/// <summary>
/// Compares the bank's statement for one day with the ledger's payouts. A pure
/// function: no database, no clock, no HTTP, so every rule is unit tested.
/// </summary>
public static class Reconciler
{
    /// <param name="statement">Every transfer the bank booked on the day.</param>
    /// <param name="ledgerPayouts">
    /// Payouts the ledger completed with that booking date, plus any payout a
    /// statement line refers to, whatever its state.
    /// </param>
    public static ReconciliationResult Compare(
        IReadOnlyCollection<BankStatementLine> statement,
        IReadOnlyCollection<LedgerPayout> ledgerPayouts)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(ledgerPayouts);

        var ledgerById = ledgerPayouts.ToDictionary(p => p.Id);
        var seenAtBank = new HashSet<Guid>();
        var discrepancies = new List<Discrepancy>();
        var matched = 0;

        foreach (var line in statement)
        {
            seenAtBank.Add(line.Reference);

            if (!ledgerById.TryGetValue(line.Reference, out var payout))
            {
                discrepancies.Add(new Discrepancy(DiscrepancyKind.MissingInLedger, line.Reference, null, line.Amount));
            }
            else if (payout.Status != PayoutStatus.Completed)
            {
                discrepancies.Add(new Discrepancy(DiscrepancyKind.NotCompletedInLedger, line.Reference, payout.Amount, line.Amount));
            }
            else if (payout.Amount != line.Amount || payout.Currency != line.Currency)
            {
                discrepancies.Add(new Discrepancy(DiscrepancyKind.AmountMismatch, line.Reference, payout.Amount, line.Amount));
            }
            else
            {
                matched++;
            }
        }

        foreach (var payout in ledgerPayouts)
        {
            if (payout.Status == PayoutStatus.Completed && !seenAtBank.Contains(payout.Id))
            {
                discrepancies.Add(new Discrepancy(DiscrepancyKind.MissingInBank, payout.Id, payout.Amount, null));
            }
        }

        return new ReconciliationResult(matched, discrepancies);
    }
}
