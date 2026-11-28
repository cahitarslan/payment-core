using Microsoft.EntityFrameworkCore;
using PaymentCore.Api.Common;
using PaymentCore.Domain;
using PaymentCore.Domain.Payments;
using PaymentCore.Infrastructure.Idempotency;
using PaymentCore.Infrastructure.Persistence;

namespace PaymentCore.Api.Payments;

internal sealed partial class PaymentService(
    PaymentCoreDbContext db,
    IdempotentExecutor idempotency,
    TimeProvider clock,
    ILogger<PaymentService> logger)
{
    private const string Scope = "payments";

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

                var (payment, entry) = Payment.Attempt(
                    accounts[request.PayerAccountId],
                    accounts[request.PayeeAccountId],
                    amount,
                    request.Description,
                    clock.GetUtcNow());

                db.Payments.Add(payment);
                if (entry is not null)
                {
                    db.JournalEntries.Add(entry);
                }

                await db.SaveChangesAsync(ct);
                LogPayment(logger, payment.Id, payment.Status, payment.Amount, payment.Currency);
                return (StatusCodes.Status201Created, ApiJson.Serialize(PaymentResponse.From(payment)));
            },
            cancellationToken);
    }

    public async Task<PaymentResponse> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var payment = await db.Payments.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new DomainException(ErrorCodes.PaymentNotFound, $"Payment {id} was not found.");
        return PaymentResponse.From(payment);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Payment {PaymentId} {Status}: {Amount} {Currency} (minor units)")]
    private static partial void LogPayment(ILogger logger, Guid paymentId, PaymentStatus status, long amount, string currency);
}
