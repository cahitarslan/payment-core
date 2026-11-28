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

    /// <summary>Total returned to the payer so far, in minor units. Never exceeds <see cref="Amount"/>.</summary>
    public long RefundedAmount { get; private set; }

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

    /// <summary>
    /// Returns part or all of a captured payment to the payer by posting a new
    /// entry in the opposite direction; the original entry is never edited.
    /// Passing no amount refunds whatever is left. Callers must hold row locks
    /// on both accounts, which also serializes refunds of the same payment.
    /// </summary>
    public (Refund Refund, JournalEntry Entry) Refund(
        Account payer,
        Account payee,
        long? amountMinorUnits,
        string? reason,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(payer);
        ArgumentNullException.ThrowIfNull(payee);

        if (payer.Id != PayerAccountId || payee.Id != PayeeAccountId)
        {
            throw new ArgumentException("Accounts do not belong to this payment.");
        }

        if (Status is not (PaymentStatus.Captured or PaymentStatus.PartiallyRefunded))
        {
            throw new DomainException(
                ErrorCodes.PaymentNotRefundable,
                $"A payment in status {Status} cannot be refunded.");
        }

        var remaining = Amount - RefundedAmount;
        var amount = Money.Positive(amountMinorUnits ?? remaining, Currency);
        if (amount.MinorUnits > remaining)
        {
            throw new DomainException(
                ErrorCodes.RefundExceedsPayment,
                $"Only {remaining} of this payment is left to refund.");
        }

        var refund = new Refund(Id, amount, NormalizeDescription(reason), now);

        // The mirror image of the payment: debit the payee, credit the payer.
        // Throws insufficient_funds if the payee has already spent the money.
        var entry = JournalEntry.PostTransfer(JournalEntryKind.Refund, refund.Id, payee, payer, amount, now);

        RefundedAmount += amount.MinorUnits;
        Status = RefundedAmount == Amount ? PaymentStatus.Refunded : PaymentStatus.PartiallyRefunded;
        return (refund, entry);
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
