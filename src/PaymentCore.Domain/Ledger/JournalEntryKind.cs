namespace PaymentCore.Domain.Ledger;

public enum JournalEntryKind
{
    Deposit = 1,
    Payment = 2,
    Refund = 3,

    /// <summary>Wallet to the payout clearing account: the money is reserved, not yet sent.</summary>
    PayoutRequested = 4,

    /// <summary>Clearing account to the settlement account: the bank confirmed the transfer.</summary>
    PayoutCompleted = 5,

    /// <summary>Clearing account back to the wallet: the bank refused the transfer.</summary>
    PayoutReversed = 6,
}
