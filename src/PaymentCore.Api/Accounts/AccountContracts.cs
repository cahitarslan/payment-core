using PaymentCore.Domain.Accounts;

namespace PaymentCore.Api.Accounts;

public sealed record OpenAccountRequest(string Code, string Currency);

/// <param name="Amount">Amount in minor units (kuruş, cent). 1050 means 10.50.</param>
public sealed record DepositRequest(long Amount, string Currency);

/// <param name="Balance">Balance in minor units.</param>
public sealed record AccountResponse(Guid Id, string Code, AccountType Type, string Currency, long Balance, DateTimeOffset CreatedAt)
{
    public static AccountResponse From(Account account) =>
        new(account.Id, account.Code, account.Type, account.Currency, account.Balance, account.CreatedAt);
}
