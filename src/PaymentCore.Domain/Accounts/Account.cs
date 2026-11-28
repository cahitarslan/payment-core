using PaymentCore.Domain.Ledger;

namespace PaymentCore.Domain.Accounts;

public sealed class Account
{
    public const int MaxCodeLength = 64;

    public Guid Id { get; private set; }
    public string Code { get; private set; } = null!;
    public AccountType Type { get; private set; }
    public string Currency { get; private set; } = null!;

    /// <summary>
    /// Balance on the account's normal side, in minor units. It is a cached
    /// projection of the journal lines; the lines remain the source of truth.
    /// </summary>
    public long Balance { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    private Account()
    {
    }

    public static Account Open(string code, AccountType type, string currency, DateTimeOffset now)
    {
        var trimmed = code?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxCodeLength)
        {
            throw new DomainException(
                ErrorCodes.InvalidAccountCode,
                $"Account code is required and must be at most {MaxCodeLength} characters.");
        }

        if (!Enum.IsDefined(type))
        {
            throw new DomainException(ErrorCodes.InvalidAccountCode, "Unknown account type.");
        }

        return new Account
        {
            Id = Guid.CreateVersion7(now),
            Code = trimmed,
            Type = type,
            Currency = Money.NormalizeCurrency(currency),
            CreatedAt = now,
        };
    }

    /// <summary>
    /// Applies one journal line to the cached balance. Liability accounts
    /// (wallets) may never go below zero: the platform cannot owe a negative amount.
    /// </summary>
    internal void Apply(EntryDirection direction, Money amount)
    {
        if (amount.Currency != Currency)
        {
            throw new DomainException(
                ErrorCodes.CurrencyMismatch,
                $"Account {Code} is in {Currency} but the entry is in {amount.Currency}.");
        }

        var increases = (Type, direction) is (AccountType.Asset, EntryDirection.Debit)
            or (AccountType.Liability, EntryDirection.Credit);
        var next = checked(increases ? Balance + amount.MinorUnits : Balance - amount.MinorUnits);

        if (Type == AccountType.Liability && next < 0)
        {
            throw new DomainException(ErrorCodes.InsufficientFunds, $"Account {Code} has insufficient funds.");
        }

        Balance = next;
    }
}
