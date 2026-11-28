using PaymentCore.Domain.Accounts;
using PaymentCore.Domain.Ledger;

namespace PaymentCore.Domain.Payouts;

/// <summary>
/// A withdrawal from a wallet to an external bank account.
///
/// A bank call cannot sit inside a database transaction, so a payout takes two
/// steps. Requesting it moves the money from the wallet into a clearing
/// account, where it can no longer be spent. When the bank answers, the money
/// either leaves the platform (completed) or returns to the wallet (failed).
/// At every moment the ledger says where the money is.
/// </summary>
public sealed class Payout
{
    public const int MaxDestinationLength = 34;

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public long Amount { get; private set; }
    public string Currency { get; private set; } = null!;

    /// <summary>The receiving bank account, an IBAN in a real system.</summary>
    public string Destination { get; private set; } = null!;

    public PayoutStatus Status { get; private set; }
    public string? FailureReason { get; private set; }

    /// <summary>The bank's own id for the transfer, kept for reconciliation.</summary>
    public string? BankTransferId { get; private set; }

    /// <summary>The day the bank booked the transfer; the end-of-day statement is matched on it.</summary>
    public DateOnly? BankBookingDate { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? SettledAt { get; private set; }

    private Payout()
    {
    }

    /// <summary>Reserves the money. Callers must hold row locks on both accounts.</summary>
    public static (Payout Payout, JournalEntry Entry) Request(
        Account wallet,
        Account clearing,
        Money amount,
        string destination,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(wallet);
        ArgumentNullException.ThrowIfNull(clearing);

        var payout = new Payout
        {
            Id = Guid.CreateVersion7(now),
            AccountId = wallet.Id,
            Amount = amount.MinorUnits,
            Currency = amount.Currency,
            Destination = NormalizeDestination(destination),
            Status = PayoutStatus.Pending,
            CreatedAt = now,
        };

        var entry = JournalEntry.PostTransfer(JournalEntryKind.PayoutRequested, payout.Id, wallet, clearing, amount, now);
        return (payout, entry);
    }

    /// <summary>The bank confirmed: the reserved money leaves the platform's bank account.</summary>
    public JournalEntry Complete(
        Account clearing,
        Account settlement,
        string bankTransferId,
        DateOnly bankBookingDate,
        DateTimeOffset now)
    {
        EnsurePending();
        var entry = JournalEntry.PostTransfer(
            JournalEntryKind.PayoutCompleted, Id, clearing, settlement, Money.Positive(Amount, Currency), now);

        Status = PayoutStatus.Completed;
        BankTransferId = bankTransferId;
        BankBookingDate = bankBookingDate;
        SettledAt = now;
        return entry;
    }

    /// <summary>The bank refused: the reserved money returns to the wallet.</summary>
    public JournalEntry Fail(Account clearing, Account wallet, string reason, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(wallet);
        if (wallet.Id != AccountId)
        {
            throw new ArgumentException("Wallet does not belong to this payout.", nameof(wallet));
        }

        EnsurePending();
        var entry = JournalEntry.PostTransfer(
            JournalEntryKind.PayoutReversed, Id, clearing, wallet, Money.Positive(Amount, Currency), now);

        Status = PayoutStatus.Failed;
        FailureReason = reason;
        SettledAt = now;
        return entry;
    }

    public static string NormalizeDestination(string? destination)
    {
        var normalized = destination?.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        if (normalized is not { Length: >= 15 and <= MaxDestinationLength } || !normalized.All(char.IsAsciiLetterOrDigit))
        {
            throw new DomainException(
                ErrorCodes.InvalidDestination,
                $"Destination must be an IBAN of 15-{MaxDestinationLength} letters and digits.");
        }

        return normalized;
    }

    private void EnsurePending()
    {
        if (Status != PayoutStatus.Pending)
        {
            throw new DomainException(ErrorCodes.PayoutNotPending, $"Payout {Id} is already {Status}.");
        }
    }
}
