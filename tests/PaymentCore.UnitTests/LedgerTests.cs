using PaymentCore.Domain;
using PaymentCore.Domain.Accounts;
using PaymentCore.Domain.Ledger;
using PaymentCore.Domain.Payments;

namespace PaymentCore.UnitTests;

public class LedgerTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private static Account Wallet(string code, string currency = "TRY") =>
        Account.Open(code, AccountType.Liability, currency, Now);

    private static Account Settlement(string currency = "TRY") =>
        Account.Open($"SYSTEM_SETTLEMENT_{currency}", AccountType.Asset, currency, Now);

    private static Account FundedWallet(string code, long balance)
    {
        var wallet = Wallet(code);
        JournalEntry.PostTransfer(JournalEntryKind.Deposit, wallet.Id, Settlement(), wallet, Money.Positive(balance, "TRY"), Now);
        return wallet;
    }

    [Fact]
    public void Deposit_increases_both_the_asset_and_the_liability()
    {
        var settlement = Settlement();
        var wallet = Wallet("alice");

        var entry = JournalEntry.PostTransfer(
            JournalEntryKind.Deposit, wallet.Id, settlement, wallet, Money.Positive(10_000, "TRY"), Now);

        Assert.Equal(10_000, settlement.Balance);
        Assert.Equal(10_000, wallet.Balance);
        Assert.Equal(2, entry.Lines.Count);
        Assert.Equal(
            entry.Lines.Where(l => l.Direction == EntryDirection.Debit).Sum(l => l.Amount),
            entry.Lines.Where(l => l.Direction == EntryDirection.Credit).Sum(l => l.Amount));
    }

    [Fact]
    public void Captured_payment_moves_money_from_payer_to_payee()
    {
        var payer = FundedWallet("alice", 10_000);
        var payee = Wallet("shop");

        var (payment, entry) = Payment.Attempt(payer, payee, Money.Positive(2_500, "TRY"), "  order 42  ", Now);

        Assert.Equal(PaymentStatus.Captured, payment.Status);
        Assert.Equal("order 42", payment.Description);
        Assert.NotNull(entry);
        Assert.Equal(payment.Id, entry.ReferenceId);
        Assert.Equal(7_500, payer.Balance);
        Assert.Equal(2_500, payee.Balance);
    }

    [Fact]
    public void Payment_beyond_balance_is_declined_and_moves_nothing()
    {
        var payer = FundedWallet("alice", 1_000);
        var payee = Wallet("shop");

        var (payment, entry) = Payment.Attempt(payer, payee, Money.Positive(1_001, "TRY"), null, Now);

        Assert.Equal(PaymentStatus.Declined, payment.Status);
        Assert.Equal(ErrorCodes.InsufficientFunds, payment.DeclineReason);
        Assert.Null(entry);
        Assert.Equal(1_000, payer.Balance);
        Assert.Equal(0, payee.Balance);
    }

    [Fact]
    public void Payment_of_the_exact_balance_is_captured()
    {
        var payer = FundedWallet("alice", 1_000);
        var payee = Wallet("shop");

        var (payment, _) = Payment.Attempt(payer, payee, Money.Positive(1_000, "TRY"), null, Now);

        Assert.Equal(PaymentStatus.Captured, payment.Status);
        Assert.Equal(0, payer.Balance);
    }

    [Fact]
    public void Payment_across_currencies_is_rejected_without_touching_balances()
    {
        var payer = FundedWallet("alice", 1_000);
        var payee = Wallet("usd-shop", "USD");

        var ex = Assert.Throws<DomainException>(() => Payment.Attempt(payer, payee, Money.Positive(100, "TRY"), null, Now));

        Assert.Equal(ErrorCodes.CurrencyMismatch, ex.Code);
        Assert.Equal(1_000, payer.Balance);
        Assert.Equal(0, payee.Balance);
    }

    [Fact]
    public void Transfer_with_mismatched_credit_currency_leaves_the_debit_side_untouched()
    {
        var debit = FundedWallet("alice", 1_000);
        var credit = Wallet("usd-shop", "USD");

        var ex = Assert.Throws<DomainException>(() => JournalEntry.PostTransfer(
            JournalEntryKind.Payment, Guid.NewGuid(), debit, credit, Money.Positive(100, "TRY"), Now));

        Assert.Equal(ErrorCodes.CurrencyMismatch, ex.Code);
        Assert.Equal(1_000, debit.Balance);
    }

    [Fact]
    public void Paying_yourself_is_rejected()
    {
        var wallet = FundedWallet("alice", 1_000);

        var ex = Assert.Throws<DomainException>(() => Payment.Attempt(wallet, wallet, Money.Positive(100, "TRY"), null, Now));

        Assert.Equal(ErrorCodes.SameAccount, ex.Code);
    }

    [Fact]
    public void Long_descriptions_are_truncated()
    {
        var payer = FundedWallet("alice", 1_000);
        var (payment, _) = Payment.Attempt(payer, Wallet("shop"), Money.Positive(1, "TRY"), new string('x', 500), Now);

        Assert.Equal(Payment.MaxDescriptionLength, payment.Description!.Length);
    }
}
