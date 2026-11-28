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
        payment.CreatedAt);
}
