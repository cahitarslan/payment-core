using PaymentCore.Domain.Payments;

namespace PaymentCore.Api.Payments;

/// <param name="Amount">Amount in minor units (kuruş, cent). 1050 means 10.50.</param>
public sealed record CreatePaymentRequest(
    Guid PayerAccountId,
    Guid PayeeAccountId,
    long Amount,
    string Currency,
    string? Description);

public sealed record PaymentResponse(
    Guid Id,
    Guid PayerAccountId,
    Guid PayeeAccountId,
    long Amount,
    string Currency,
    string? Description,
    PaymentStatus Status,
    string? DeclineReason,
    long RefundedAmount,
    DateTimeOffset CreatedAt)
{
    public static PaymentResponse From(Payment payment) => new(
        payment.Id,
        payment.PayerAccountId,
        payment.PayeeAccountId,
        payment.Amount,
        payment.Currency,
        payment.Description,
        payment.Status,
        payment.DeclineReason,
        payment.RefundedAmount,
        payment.CreatedAt);
}

/// <param name="Amount">Amount to return in minor units. Omit to refund everything that is left.</param>
public sealed record RefundRequest(long? Amount, string? Reason);

/// <param name="PaymentStatus">The payment's status after this refund.</param>
/// <param name="PaymentRefundedAmount">Total refunded on the payment so far, including this refund.</param>
public sealed record RefundResponse(
    Guid Id,
    Guid PaymentId,
    long Amount,
    string Currency,
    string? Reason,
    PaymentStatus PaymentStatus,
    long PaymentRefundedAmount,
    DateTimeOffset CreatedAt)
{
    public static RefundResponse From(Refund refund, Payment payment) => new(
        refund.Id,
        refund.PaymentId,
        refund.Amount,
        refund.Currency,
        refund.Reason,
        payment.Status,
        payment.RefundedAmount,
        refund.CreatedAt);
}
