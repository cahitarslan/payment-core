using PaymentCore.Domain.Payouts;

namespace PaymentCore.Api.Payouts;

/// <param name="Amount">Amount in minor units (kuruş, cent). 1050 means 10.50.</param>
/// <param name="Destination">IBAN of the receiving bank account.</param>
public sealed record CreatePayoutRequest(long Amount, string Currency, string Destination);

public sealed record PayoutResponse(
    Guid Id,
    Guid AccountId,
    long Amount,
    string Currency,
    string Destination,
    PayoutStatus Status,
    string? FailureReason,
    string? BankTransferId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SettledAt)
{
    public static PayoutResponse From(Payout payout) => new(
        payout.Id,
        payout.AccountId,
        payout.Amount,
        payout.Currency,
        payout.Destination,
        payout.Status,
        payout.FailureReason,
        payout.BankTransferId,
        payout.CreatedAt,
        payout.SettledAt);
}
