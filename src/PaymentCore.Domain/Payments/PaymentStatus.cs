namespace PaymentCore.Domain.Payments;

public enum PaymentStatus
{
    /// <summary>Funds moved from the payer to the payee.</summary>
    Captured = 1,

    /// <summary>Rejected by a business rule; no money moved.</summary>
    Declined = 2,

    /// <summary>Part of the captured amount was returned to the payer.</summary>
    PartiallyRefunded = 3,

    /// <summary>The whole captured amount was returned to the payer.</summary>
    Refunded = 4,
}
