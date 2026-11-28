using Microsoft.EntityFrameworkCore;
using PaymentCore.Api.Common;
using PaymentCore.Domain;
using PaymentCore.Domain.Payouts;
using PaymentCore.Infrastructure.Idempotency;
using PaymentCore.Infrastructure.Messaging;
using PaymentCore.Infrastructure.Observability;
using PaymentCore.Infrastructure.Persistence;

namespace PaymentCore.Api.Payouts;

internal sealed class PayoutService(PaymentCoreDbContext db, IdempotentExecutor idempotency, TimeProvider clock)
{
    private const string Scope = "payouts";

    /// <summary>
    /// Accepts a payout: reserves the money and queues the bank call. The bank
    /// is not called here. An HTTP call inside this transaction would hold row
    /// locks for as long as the bank takes to answer, and a crash after the
    /// bank moved the money but before the commit would lose track of it.
    /// </summary>
    public Task<IdempotentResponse> RequestAsync(
        Guid accountId,
        CreatePayoutRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var amount = Money.Positive(request.Amount, request.Currency);
        var destination = Payout.NormalizeDestination(request.Destination);

        return idempotency.ExecuteAsync(
            Scope,
            idempotencyKey,
            new { accountId, request.Amount, amount.Currency, destination },
            async ct =>
            {
                var clearingId = await db.EnsurePayoutClearingAsync(amount.Currency, clock, ct);
                var accounts = await db.LockAccountsAsync([accountId, clearingId], ct);

                var now = clock.GetUtcNow();
                var (payout, entry) = Payout.Request(accounts[accountId], accounts[clearingId], amount, destination, now);

                db.Payouts.Add(payout);
                db.JournalEntries.Add(entry);
                db.OutboxMessages.Add(OutboxMessage.From(new PayoutRequested(payout.Id), now));

                await db.SaveChangesAsync(ct);
                Telemetry.Payouts.Add(1, Telemetry.Tag("status", payout.Status.ToString()));
                return (StatusCodes.Status202Accepted, ApiJson.Serialize(PayoutResponse.From(payout)));
            },
            cancellationToken);
    }

    public async Task<PayoutResponse> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var payout = await db.Payouts.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new DomainException(ErrorCodes.PayoutNotFound, $"Payout {id} was not found.");
        return PayoutResponse.From(payout);
    }
}
