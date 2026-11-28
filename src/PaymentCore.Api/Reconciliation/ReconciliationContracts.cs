using PaymentCore.Domain.Reconciliation;

namespace PaymentCore.Api.Reconciliation;

/// <param name="Clean">True when the ledger is internally consistent and agrees with the bank.</param>
/// <param name="PendingPayouts">Payouts still waiting for the bank's answer. Not an error by itself; old ones need a look.</param>
public sealed record ReconciliationReport(
    DateOnly Date,
    bool Clean,
    LedgerCheck Ledger,
    BankCheck Bank,
    IReadOnlyList<PendingPayout> PendingPayouts);

/// <param name="Balanced">Total debits equal total credits in every currency.</param>
/// <param name="AccountsOutOfSync">Accounts whose cached balance differs from the sum of their ledger lines.</param>
public sealed record LedgerCheck(
    bool Balanced,
    IReadOnlyList<CurrencyTotals> Currencies,
    IReadOnlyList<AccountOutOfSync> AccountsOutOfSync);

public sealed record CurrencyTotals(string Currency, long Debits, long Credits);

public sealed record AccountOutOfSync(Guid Id, string Code, long Balance, long LedgerBalance);

public sealed record BankCheck(int StatementLines, int Matched, IReadOnlyList<Discrepancy> Discrepancies);

public sealed record PendingPayout(Guid Id, long Amount, string Currency, DateTimeOffset CreatedAt);
