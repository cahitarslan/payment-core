namespace PaymentCore.Domain.Payments;

/// <summary>Money returned to the payer of a captured payment. Created through <see cref="Payment.Refund"/>.</summary>
public sealed class Refund
{
    public Guid Id { get; private set; }
    public Guid PaymentId { get; private set; }
    public long Amount { get; private set; }
    public string Currency { get; private set; } = null!;
    public string? Reason { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private Refund()
    {
    }

    internal Refund(Guid paymentId, Money amount, string? reason, DateTimeOffset now)
    {
        Id = Guid.CreateVersion7(now);
        PaymentId = paymentId;
        Amount = amount.MinorUnits;
        Currency = amount.Currency;
        Reason = reason;
        CreatedAt = now;
    }
}
