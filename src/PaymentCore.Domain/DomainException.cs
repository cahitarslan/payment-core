namespace PaymentCore.Domain;

/// <summary>
/// Base type for business rule violations. The API layer maps each
/// <see cref="Code"/> to an HTTP status, so the domain stays transport-agnostic.
/// </summary>
public class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public static class ErrorCodes
{
    public const string InvalidAmount = "invalid_amount";
    public const string InvalidCurrency = "invalid_currency";
    public const string InvalidAccountCode = "invalid_account_code";
    public const string CurrencyMismatch = "currency_mismatch";
    public const string SameAccount = "same_account";
    public const string UnbalancedEntry = "unbalanced_entry";
    public const string InsufficientFunds = "insufficient_funds";
    public const string AccountNotFound = "account_not_found";
    public const string AccountCodeTaken = "account_code_taken";
    public const string PaymentNotFound = "payment_not_found";
    public const string PaymentNotRefundable = "payment_not_refundable";
    public const string RefundExceedsPayment = "refund_exceeds_payment";
    public const string PayoutNotFound = "payout_not_found";
    public const string PayoutNotPending = "payout_not_pending";
    public const string InvalidDestination = "invalid_destination";
    public const string IdempotencyKeyMissing = "idempotency_key_missing";
    public const string IdempotencyKeyInvalid = "idempotency_key_invalid";
    public const string IdempotencyKeyReused = "idempotency_key_reused";
}
