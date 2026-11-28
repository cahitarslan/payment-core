using PaymentCore.Domain.Accounts;

namespace PaymentCore.Domain.Ledger;

/// <summary>
/// A double-entry bookkeeping record. Every entry moves the same amount out of
/// one account and into another, so the sum of all debits always equals the sum
/// of all credits and money can neither appear nor vanish.
/// </summary>
public sealed class JournalEntry
{
    private readonly List<JournalLine> _lines = [];

    public Guid Id { get; private set; }
    public JournalEntryKind Kind { get; private set; }

    /// <summary>The business record that caused this entry, for example a payment id.</summary>
    public Guid ReferenceId { get; private set; }

    public DateTimeOffset PostedAt { get; private set; }
    public IReadOnlyList<JournalLine> Lines => _lines;

    private JournalEntry()
    {
    }

    /// <summary>
    /// Posts a transfer: debits one account, credits the other and updates both
    /// cached balances. Callers must hold row locks on both accounts.
    /// </summary>
    public static JournalEntry PostTransfer(
        JournalEntryKind kind,
        Guid referenceId,
        Account debit,
        Account credit,
        Money amount,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(debit);
        ArgumentNullException.ThrowIfNull(credit);

        if (debit.Id == credit.Id)
        {
            throw new DomainException(ErrorCodes.SameAccount, "Debit and credit accounts must be different.");
        }

        var entry = new JournalEntry
        {
            Id = Guid.CreateVersion7(now),
            Kind = kind,
            ReferenceId = referenceId,
            PostedAt = now,
        };

        // Validate everything that can fail on the credit side first, so that a
        // rejected transfer never leaves one account updated and the other not.
        if (debit.Currency != amount.Currency || credit.Currency != amount.Currency)
        {
            throw new DomainException(
                ErrorCodes.CurrencyMismatch,
                "Both accounts must use the currency of the transferred amount.");
        }

        debit.Apply(EntryDirection.Debit, amount);
        credit.Apply(EntryDirection.Credit, amount);

        entry._lines.Add(new JournalLine(entry.Id, debit.Id, EntryDirection.Debit, amount));
        entry._lines.Add(new JournalLine(entry.Id, credit.Id, EntryDirection.Credit, amount));
        entry.EnsureBalanced();
        return entry;
    }

    private void EnsureBalanced()
    {
        var debits = _lines.Where(l => l.Direction == EntryDirection.Debit).Sum(l => l.Amount);
        var credits = _lines.Where(l => l.Direction == EntryDirection.Credit).Sum(l => l.Amount);
        if (_lines.Count < 2 || debits != credits)
        {
            throw new DomainException(ErrorCodes.UnbalancedEntry, "Journal entry debits and credits must be equal.");
        }
    }
}
