namespace PaymentCore.Domain.Accounts;

/// <summary>
/// Determines the account's normal side: assets grow with debits,
/// liabilities grow with credits.
/// </summary>
public enum AccountType
{
    /// <summary>Money the platform holds, for example the settlement bank account.</summary>
    Asset = 1,

    /// <summary>Money the platform owes to someone, for example a customer or merchant wallet.</summary>
    Liability = 2,
}
