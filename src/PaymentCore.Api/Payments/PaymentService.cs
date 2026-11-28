using Microsoft.EntityFrameworkCore;
using PaymentCore.Api.Common;
using PaymentCore.Domain;
using PaymentCore.Domain.Payments;
using PaymentCore.Infrastructure.Idempotency;
using PaymentCore.Infrastructure.Messaging;
using PaymentCore.Infrastructure.Observability;
using PaymentCore.Infrastructure.Persistence;

namespace PaymentCore.Api.Payments;

internal sealed partial class PaymentService(
    PaymentCoreDbContext db,
    IdempotentExecutor idempotency,
    TimeProvider clock,
    ILogger<PaymentService> logger)
{
    private const string Scope = "payments";
    private const string RefundScope = "refunds";

    public Task<IdempotentResponse> CreateAsync(
        CreatePaymentRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        // Shape validation happens before the key is claimed: a malformed
        // request is rejected without consuming the idempotency key.
        var amount = Money.Positive(request.Amount, request.Currency);
        if (request.PayerAccountId == request.PayeeAccountId)
        {
            throw new DomainException(ErrorCodes.SameAccount, "Payer and payee must be different accounts.");
        }

        return idempotency.ExecuteAsync(
            Scope,
            idempotencyKey,
            request with { Currency = amount.Currency },
            async ct =>
            {
                var accounts = await db.LockAccountsAsync([request.PayerAccountId, request.PayeeAccountId], ct);

                var now = clock.GetUtcNow();
                var (payment, entry) = Payment.Attempt(
                    accounts[request.PayerAccountId],
                    accounts[request.PayeeAccountId],
                    amount,
                    request.Description,
                    now);

                db.Payments.Add(payment);
                if (entry is not null)
                {
                    db.JournalEntries.Add(entry);

                    // Same transaction as the money movement: the event exists
                    // if and only if the payment does.
                    db.OutboxMessages.Add(OutboxMessage.From(
                        new PaymentCaptured(payment.Id, payment.PayerAccountId, payment.PayeeAccountId, payment.Amount, payment.Currency),
                        now));
                }

                await db.SaveChangesAsync(ct);
                Telemetry.Payments.Add(1, Telemetry.Tag("status", payment.Status.ToString()));
                LogPayment(logger, payment.Id, payment.Status, payment.Amount, payment.Currency);
                return (StatusCodes.Status201Created, ApiJson.Serialize(PaymentResponse.From(payment)));
            },
            cancellationToken);
    }

    public Task<IdempotentResponse> RefundAsync(
        Guid paymentId,
        RefundRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        if (request.Amount is <= 0)
        {
            throw new DomainException(ErrorCodes.InvalidAmount, "Amount must be greater than zero.");
        }

        return idempotency.ExecuteAsync(
            RefundScope,
            idempotencyKey,
            new { paymentId, request.Amount, request.Reason },
            async ct =>
            {
                var parties = await db.Payments
                    .AsNoTracking()
                    .Where(p => p.Id == paymentId)
                    .Select(p => new { p.PayerAccountId, p.PayeeAccountId })
                    .SingleOrDefaultAsync(ct)
                    ?? throw new DomainException(ErrorCodes.PaymentNotFound, $"Payment {paymentId} was not found.");

                // Every refund of a payment locks the same two accounts, so
                // concurrent refunds queue up here. The payment row is read only
                // after the locks are held; otherwise two refunds could both see
                // the same "left to refund" amount and together return too much.
                var accounts = await db.LockAccountsAsync([parties.PayerAccountId, parties.PayeeAccountId], ct);
                var payment = await db.Payments.SingleAsync(p => p.Id == paymentId, ct);

                var now = clock.GetUtcNow();
                var (refund, entry) = payment.Refund(
                    accounts[parties.PayerAccountId],
                    accounts[parties.PayeeAccountId],
                    request.Amount,
                    request.Reason,
                    now);

                db.Refunds.Add(refund);
                db.JournalEntries.Add(entry);
                db.OutboxMessages.Add(OutboxMessage.From(
                    new PaymentRefunded(payment.Id, refund.Id, refund.Amount, refund.Currency),
                    now));

                await db.SaveChangesAsync(ct);
                Telemetry.Refunds.Add(1);
                LogRefund(logger, refund.Id, payment.Id, refund.Amount, refund.Currency);
                return (StatusCodes.Status201Created, ApiJson.Serialize(RefundResponse.From(refund, payment)));
            },
            cancellationToken);
    }

    public async Task<PaymentResponse> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var payment = await db.Payments.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new DomainException(ErrorCodes.PaymentNotFound, $"Payment {id} was not found.");
        return PaymentResponse.From(payment);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Refund {RefundId} of payment {PaymentId}: {Amount} {Currency} (minor units)")]
    private static partial void LogRefund(ILogger logger, Guid refundId, Guid paymentId, long amount, string currency);

    [LoggerMessage(Level = LogLevel.Information, Message = "Payment {PaymentId} {Status}: {Amount} {Currency} (minor units)")]
    private static partial void LogPayment(ILogger logger, Guid paymentId, PaymentStatus status, long amount, string currency);
}
