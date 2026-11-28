namespace PaymentCore.Domain.Payouts;

public enum PayoutStatus
{
    /// <summary>Money is reserved in the clearing account; the bank's answer is not known yet.</summary>
    Pending = 1,

    /// <summary>The bank confirmed the transfer and the money left the platform.</summary>
    Completed = 2,

    /// <summary>The bank refused the transfer and the money went back to the wallet.</summary>
    Failed = 3,
}
