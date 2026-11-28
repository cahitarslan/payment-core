using PaymentCore.Domain;
using PaymentCore.Domain.Accounts;
using PaymentCore.Domain.Ledger;
using PaymentCore.Domain.Payouts;

namespace PaymentCore.UnitTests;

public class PayoutTests
{
    private const string Iban = "TR330006100519786457841326";
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    private readonly Account _settlement = Account.Open("SYSTEM_SETTLEMENT_TRY", AccountType.Asset, "TRY", Now);
    private readonly Account _clearing = Account.Open("SYSTEM_PAYOUT_CLEARING_TRY", AccountType.Liability, "TRY", Now);
    private readonly Account _wallet = Account.Open("alice", AccountType.Liability, "TRY", Now);

    public PayoutTests()
    {
        JournalEntry.PostTransfer(JournalEntryKind.Deposit, _wallet.Id, _settlement, _wallet, Money.Positive(10_000, "TRY"), Now);
    }

    [Fact]
    public void Requesting_a_payout_reserves_the_money_without_it_leaving_the_platform()
    {
        var (payout, _) = Payout.Request(_wallet, _clearing, Money.Positive(4_000, "TRY"), "tr33 0006 1005 1978 6457 8413 26", Now);

        Assert.Equal(PayoutStatus.Pending, payout.Status);
        Assert.Equal(Iban, payout.Destination);
        Assert.Equal(6_000, _wallet.Balance);
        Assert.Equal(4_000, _clearing.Balance);
        Assert.Equal(10_000, _settlement.Balance);
    }

    [Fact]
    public void Completing_a_payout_takes_the_money_out_of_the_bank_account()
    {
        var (payout, _) = Payout.Request(_wallet, _clearing, Money.Positive(4_000, "TRY"), Iban, Now);

        payout.Complete(_clearing, _settlement, "BNK-1", new DateOnly(2026, 11, 28), Now);

        Assert.Equal(PayoutStatus.Completed, payout.Status);
        Assert.Equal(0, _clearing.Balance);
        Assert.Equal(6_000, _settlement.Balance);
        Assert.Equal(_settlement.Balance, _wallet.Balance + _clearing.Balance);
    }

    [Fact]
    public void Failing_a_payout_gives_the_money_back()
    {
        var (payout, _) = Payout.Request(_wallet, _clearing, Money.Positive(4_000, "TRY"), Iban, Now);

        payout.Fail(_clearing, _wallet, "account_closed", Now);

        Assert.Equal(PayoutStatus.Failed, payout.Status);
        Assert.Equal(10_000, _wallet.Balance);
        Assert.Equal(0, _clearing.Balance);
    }

    [Fact]
    public void A_settled_payout_cannot_be_settled_again()
    {
        var (payout, _) = Payout.Request(_wallet, _clearing, Money.Positive(4_000, "TRY"), Iban, Now);
        payout.Complete(_clearing, _settlement, "BNK-1", new DateOnly(2026, 11, 28), Now);

        var again = Assert.Throws<DomainException>(() => payout.Complete(_clearing, _settlement, "BNK-1", new DateOnly(2026, 11, 28), Now));
        var reverse = Assert.Throws<DomainException>(() => payout.Fail(_clearing, _wallet, "late", Now));

        Assert.Equal(ErrorCodes.PayoutNotPending, again.Code);
        Assert.Equal(ErrorCodes.PayoutNotPending, reverse.Code);
        Assert.Equal(6_000, _settlement.Balance);
    }

    [Fact]
    public void Payout_beyond_balance_is_rejected()
    {
        var ex = Assert.Throws<DomainException>(() => Payout.Request(_wallet, _clearing, Money.Positive(10_001, "TRY"), Iban, Now));

        Assert.Equal(ErrorCodes.InsufficientFunds, ex.Code);
        Assert.Equal(10_000, _wallet.Balance);
    }
}
