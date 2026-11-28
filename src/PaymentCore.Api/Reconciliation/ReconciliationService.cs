using Microsoft.EntityFrameworkCore;
using PaymentCore.Api.Bank;
using PaymentCore.Domain.Payouts;
using PaymentCore.Domain.Reconciliation;
using PaymentCore.Infrastructure.Observability;
using PaymentCore.Infrastructure.Persistence;

namespace PaymentCore.Api.Reconciliation;

/// <summary>
/// End-of-day reconciliation. Two independent questions:
///   1. Is the ledger consistent with itself? Debits equal credits, and every
///      cached balance equals the sum of its lines.
///   2. Does the ledger agree with the bank? Every transfer on the bank's
///      statement for the day is matched to a completed payout, and vice versa.
/// The report only reports. It never fixes anything by itself: a difference
/// between two records of money is something a person should look at.
/// </summary>
internal sealed partial class ReconciliationService(
    PaymentCoreDbContext db,
    BankClient bank,
    ILogger<ReconciliationService> logger)
{
    public async Task<ReconciliationReport> RunAsync(DateOnly date, CancellationToken cancellationToken)
    {
        var ledger = await CheckLedgerAsync(cancellationToken);
        var bankCheck = await CheckBankAsync(date, cancellationToken);

        var pending = await db.Payouts
            .AsNoTracking()
            .Where(p => p.Status == PayoutStatus.Pending)
            .OrderBy(p => p.CreatedAt)
            .Select(p => new PendingPayout(p.Id, p.Amount, p.Currency, p.CreatedAt))
            .ToListAsync(cancellationToken);

        var clean = ledger.Balanced && ledger.AccountsOutOfSync.Count == 0 && bankCheck.Discrepancies.Count == 0;
        foreach (var discrepancy in bankCheck.Discrepancies)
        {
            Telemetry.ReconciliationDiscrepancies.Add(1, Telemetry.Tag("kind", discrepancy.Kind.ToString()));
        }

        LogReport(logger, date, clean, bankCheck.Matched, bankCheck.Discrepancies.Count, ledger.AccountsOutOfSync.Count);
        return new ReconciliationReport(date, clean, ledger, bankCheck, pending);
    }

    private async Task<LedgerCheck> CheckLedgerAsync(CancellationToken cancellationToken)
    {
        var totals = await db.Database
            .SqlQuery<CurrencyTotals>($"""
                SELECT currency,
                       COALESCE(SUM(amount) FILTER (WHERE direction = 'Debit'), 0)::bigint AS debits,
                       COALESCE(SUM(amount) FILTER (WHERE direction = 'Credit'), 0)::bigint AS credits
                FROM journal_lines
                GROUP BY currency
                ORDER BY currency
                """)
            .ToListAsync(cancellationToken);

        // Assets grow with debits, liabilities with credits.
        var outOfSync = await db.Database
            .SqlQuery<AccountOutOfSync>($"""
                SELECT a.id, a.code, a.balance, COALESCE(l.ledger_balance, 0)::bigint AS ledger_balance
                FROM accounts a
                LEFT JOIN (
                    SELECT jl.account_id,
                           SUM(CASE WHEN (acc.type = 'Asset') = (jl.direction = 'Debit') THEN jl.amount ELSE -jl.amount END) AS ledger_balance
                    FROM journal_lines jl
                    JOIN accounts acc ON acc.id = jl.account_id
                    GROUP BY jl.account_id
                ) l ON l.account_id = a.id
                WHERE a.balance <> COALESCE(l.ledger_balance, 0)
                ORDER BY a.code
                """)
            .ToListAsync(cancellationToken);

        return new LedgerCheck(totals.All(t => t.Debits == t.Credits), totals, outOfSync);
    }

    private async Task<BankCheck> CheckBankAsync(DateOnly date, CancellationToken cancellationToken)
    {
        var statement = await bank.GetStatementAsync(date, cancellationToken);
        var references = statement.Select(line => line.Reference).ToArray();

        var payouts = await db.Payouts
            .AsNoTracking()
            .Where(p => p.BankBookingDate == date || references.Contains(p.Id))
            .Select(p => new LedgerPayout(p.Id, p.Amount, p.Currency, p.Status))
            .ToListAsync(cancellationToken);

        var result = Reconciler.Compare(statement, payouts);
        return new BankCheck(statement.Count, result.Matched, result.Discrepancies);
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Reconciliation for {Date}: clean={Clean}, matched={Matched}, discrepancies={Discrepancies}, accounts out of sync={OutOfSync}")]
    private static partial void LogReport(ILogger logger, DateOnly date, bool clean, int matched, int discrepancies, int outOfSync);
}
