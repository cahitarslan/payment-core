using Microsoft.EntityFrameworkCore;
using PaymentCore.Api.Bank;
using PaymentCore.Api.Common;
using PaymentCore.Domain;
using PaymentCore.Domain.Payouts;
using PaymentCore.Infrastructure.Observability;
using PaymentCore.Infrastructure.Persistence;

namespace PaymentCore.Api.Payouts;

/// <summary>
/// Sends a reserved payout to the bank and records the bank's answer.
///
/// The message that triggers this can arrive more than once, and the bank call
/// can fail in ways that leave the outcome unknown. Three rules keep it safe:
///   1. The bank is called outside any database transaction.
///   2. The bank deduplicates on the payout id, so calling it twice sends the
///      money once.
///   3. The result is recorded only if the payout is still pending, checked
///      under a row lock, so two deliveries cannot both post ledger entries.
/// If the bank cannot be reached, nothing is recorded and the exception makes
/// the broker redeliver the message later.
/// </summary>
internal sealed partial class PayoutProcessor(
    PaymentCoreDbContext db,
    BankClient bank,
    TimeProvider clock,
    ILogger<PayoutProcessor> logger)
{
    public async Task ProcessAsync(Guid payoutId, CancellationToken cancellationToken)
    {
        var pending = await db.Payouts.AsNoTracking().SingleOrDefaultAsync(p => p.Id == payoutId, cancellationToken);
        if (pending is null || pending.Status != PayoutStatus.Pending)
        {
            LogSkipped(logger, payoutId);
            return;
        }

        var result = await bank.TransferAsync(
            pending.Id, Money.Positive(pending.Amount, pending.Currency), pending.Destination, cancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var payout = await db.Payouts
            .FromSql($"SELECT * FROM payouts WHERE id = {payoutId} FOR UPDATE")
            .SingleAsync(cancellationToken);
        if (payout.Status != PayoutStatus.Pending)
        {
            // A duplicate delivery got here first while we were talking to the bank.
            LogSkipped(logger, payoutId);
            return;
        }

        var clearingId = await db.EnsurePayoutClearingAsync(payout.Currency, clock, cancellationToken);
        var now = clock.GetUtcNow();

        if (result.Accepted)
        {
            var settlementId = await db.EnsureSettlementAsync(payout.Currency, clock, cancellationToken);
            var accounts = await db.LockAccountsAsync([clearingId, settlementId], cancellationToken);
            db.JournalEntries.Add(payout.Complete(
                accounts[clearingId], accounts[settlementId], result.TransferId!, result.BookingDate!.Value, now));
        }
        else
        {
            var accounts = await db.LockAccountsAsync([clearingId, payout.AccountId], cancellationToken);
            db.JournalEntries.Add(payout.Fail(accounts[clearingId], accounts[payout.AccountId], result.DeclineCode!, now));
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        Telemetry.Payouts.Add(1, Telemetry.Tag("status", payout.Status.ToString()));
        LogSettled(logger, payout.Id, payout.Status);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Payout {PayoutId} {Status}")]
    private static partial void LogSettled(ILogger logger, Guid payoutId, PayoutStatus status);

    [LoggerMessage(Level = LogLevel.Information, Message = "Payout {PayoutId} is not pending; nothing to do")]
    private static partial void LogSkipped(ILogger logger, Guid payoutId);
}
