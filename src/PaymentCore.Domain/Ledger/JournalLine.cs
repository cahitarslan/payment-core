namespace PaymentCore.Domain.Ledger;

/// <summary>One side of a journal entry. Lines are append-only and never edited.</summary>
public sealed class JournalLine
{
    public long Id { get; private set; }
    public Guid JournalEntryId { get; private set; }
    public Guid AccountId { get; private set; }
    public EntryDirection Direction { get; private set; }
    public long Amount { get; private set; }
    public string Currency { get; private set; } = null!;

    private JournalLine()
    {
    }

    internal JournalLine(Guid journalEntryId, Guid accountId, EntryDirection direction, Money amount)
    {
        JournalEntryId = journalEntryId;
        AccountId = accountId;
        Direction = direction;
        Amount = amount.MinorUnits;
        Currency = amount.Currency;
    }
}
