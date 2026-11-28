using PaymentCore.Domain.Accounts;
using PaymentCore.Domain.Ledger;

namespace PaymentCore.Domain.Payments;

public sealed class Payment
{
    public const int MaxDescriptionLength = 200;

    public Guid Id { get; private set; }
    public Guid PayerAccountId { get; private set; }
    public Guid PayeeAccountId { get; private set; }
    public long Amount { get; private set; }
    public string Currency { get; private set; } = null!;
    public string? Description { get; private set; }
    public PaymentStatus Status { get; private set; }
    public string? DeclineReason { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private Payment()
    {
    }

    /// <summary>
    /// Attempts the payment. A captured payment returns the journal entry to
    /// persist with it. A declined payment (insufficient funds) is still
    /// recorded, without a journal entry, so there is an audit trail of the attempt.
    /// Callers must hold row locks on both accounts.
    /// </summary>
    public static (Payment Payment, JournalEntry? Entry) Attempt(
        Account payer,
        Account payee,
        Money amount,
        string? description,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(payer);
        ArgumentNullException.ThrowIfNull(payee);

        if (payer.Id == payee.Id)
        {
            throw new DomainException(ErrorCodes.SameAccount, "Payer and payee must be different accounts.");
        }

        if (payer.Currency != amount.Currency || payee.Currency != amount.Currency)
        {
            throw new DomainException(
                ErrorCodes.CurrencyMismatch,
                "Payer, payee and payment must all use the same currency.");
        }

        var payment = new Payment
        {
            Id = Guid.CreateVersion7(now),
            PayerAccountId = payer.Id,
            PayeeAccountId = payee.Id,
            Amount = amount.MinorUnits,
            Currency = amount.Currency,
            Description = NormalizeDescription(description),
            CreatedAt = now,
        };

        try
        {
            // A wallet is a liability: paying debits the payer and credits the payee.
            var entry = JournalEntry.PostTransfer(JournalEntryKind.Payment, payment.Id, payer, payee, amount, now);
            payment.Status = PaymentStatus.Captured;
            return (payment, entry);
        }
        catch (DomainException ex) when (ex.Code == ErrorCodes.InsufficientFunds)
        {
            payment.Status = PaymentStatus.Declined;
            payment.DeclineReason = ErrorCodes.InsufficientFunds;
            return (payment, null);
        }
    }

    private static string? NormalizeDescription(string? description)
    {
        var trimmed = description?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length <= MaxDescriptionLength ? trimmed : trimmed[..MaxDescriptionLength];
    }
}
