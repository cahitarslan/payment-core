using MassTransit;
using PaymentCore.Infrastructure.Messaging;

namespace PaymentCore.Api.Payouts;

internal sealed class PayoutRequestedConsumer(PayoutProcessor processor) : IConsumer<PayoutRequested>
{
    public Task Consume(ConsumeContext<PayoutRequested> context) =>
        processor.ProcessAsync(context.Message.PayoutId, context.CancellationToken);
}
