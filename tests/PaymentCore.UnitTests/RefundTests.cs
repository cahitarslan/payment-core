using PaymentCore.Domain;
using PaymentCore.Domain.Accounts;
using PaymentCore.Domain.Ledger;
using PaymentCore.Domain.Payments;

namespace PaymentCore.UnitTests;

public class RefundTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    private static (Payment Payment, Account Payer, Account Payee) CapturedPayment(long amount)
    {
        var settlement = Account.Open("SYSTEM_SETTLEMENT_TRY", AccountType.Asset, "TRY", Now);
        var payer = Account.Open("alice", AccountType.Liability, "TRY", Now);
        var payee = Account.Open("shop", AccountType.Liability, "TRY", Now);
        JournalEntry.PostTransfer(JournalEntryKind.Deposit, payer.Id, settlement, payer, Money.Positive(amount, "TRY"), Now);
        var (payment, _) = Payment.Attempt(payer, payee, Money.Positive(amount, "TRY"), null, Now);
        return (payment, payer, payee);
    }

    [Fact]
    public void Full_refund_mirrors_the_payment()
    {
        var (payment, payer, payee) = CapturedPayment(1_000);

        var (refund, entry) = payment.Refund(payer, payee, null, "changed my mind", Now);

        Assert.Equal(1_000, refund.Amount);
        Assert.Equal(PaymentStatus.Refunded, payment.Status);
        Assert.Equal(1_000, payer.Balance);
        Assert.Equal(0, payee.Balance);
        Assert.Equal(JournalEntryKind.Refund, entry.Kind);
        Assert.Equal(payee.Id, entry.Lines.Single(l => l.Direction == EntryDirection.Debit).AccountId);
    }

    [Fact]
    public void Partial_refunds_accumulate_until_nothing_is_left()
    {
        var (payment, payer, payee) = CapturedPayment(1_000);

        payment.Refund(payer, payee, 400, null, Now);
        Assert.Equal(PaymentStatus.PartiallyRefunded, payment.Status);

        payment.Refund(payer, payee, 600, null, Now);
        Assert.Equal(PaymentStatus.Refunded, payment.Status);
        Assert.Equal(1_000, payment.RefundedAmount);
    }

    [Fact]
    public void Refund_larger_than_what_is_left_is_rejected_and_changes_nothing()
    {
        var (payment, payer, payee) = CapturedPayment(1_000);
        payment.Refund(payer, payee, 700, null, Now);

        var ex = Assert.Throws<DomainException>(() => payment.Refund(payer, payee, 301, null, Now));

        Assert.Equal(ErrorCodes.RefundExceedsPayment, ex.Code);
        Assert.Equal(700, payment.RefundedAmount);
        Assert.Equal(700, payer.Balance);
    }

    [Fact]
    public void Refund_the_payee_cannot_cover_leaves_the_payment_untouched()
    {
        var (payment, payer, payee) = CapturedPayment(1_000);
        var other = Account.Open("other", AccountType.Liability, "TRY", Now);
        Payment.Attempt(payee, other, Money.Positive(900, "TRY"), null, Now);

        var ex = Assert.Throws<DomainException>(() => payment.Refund(payer, payee, 500, null, Now));

        Assert.Equal(ErrorCodes.InsufficientFunds, ex.Code);
        Assert.Equal(PaymentStatus.Captured, payment.Status);
        Assert.Equal(0, payment.RefundedAmount);
        Assert.Equal(0, payer.Balance);
    }

    [Fact]
    public void Declined_payment_cannot_be_refunded()
    {
        var payer = Account.Open("alice", AccountType.Liability, "TRY", Now);
        var payee = Account.Open("shop", AccountType.Liability, "TRY", Now);
        var (payment, _) = Payment.Attempt(payer, payee, Money.Positive(100, "TRY"), null, Now);

        var ex = Assert.Throws<DomainException>(() => payment.Refund(payer, payee, null, null, Now));

        Assert.Equal(ErrorCodes.PaymentNotRefundable, ex.Code);
    }
}
