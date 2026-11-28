using System.Diagnostics;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PaymentCore.Infrastructure.Observability;
using PaymentCore.Infrastructure.Persistence;

namespace PaymentCore.Infrastructure.Messaging;

/// <summary>
/// Publishes outbox rows to the message broker.
///
/// A row is marked published only after the broker has confirmed it. If the
/// process dies between the two, the row is published again on restart:
/// delivery is at least once, never zero times, and consumers must tolerate a
/// duplicate. FOR UPDATE SKIP LOCKED lets several instances of the service run
/// the dispatcher at once without publishing the same row twice concurrently.
/// </summary>
public sealed partial class OutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    IOptions<OutboxOptions> options,
    TimeProvider clock,
    ILogger<OutboxDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var published = await DispatchBatchAsync(settings.BatchSize, stoppingToken);
                if (published < settings.BatchSize)
                {
                    await Task.Delay(settings.PollInterval, clock, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
#pragma warning disable CA1031 // A broker or database outage must not kill the loop; the rows stay and are retried.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogDispatchFailed(logger, ex);
                await Task.Delay(settings.PollInterval, clock, stoppingToken);
            }
        }
    }

    private async Task<int> DispatchBatchAsync(int batchSize, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentCoreDbContext>();
        var bus = scope.ServiceProvider.GetRequiredService<IBus>();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var messages = await db.OutboxMessages
            .FromSql($"""
                SELECT * FROM outbox_messages
                WHERE published_at IS NULL
                ORDER BY id
                LIMIT {batchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

        foreach (var message in messages)
        {
            // Continue the trace of the request that wrote the row, so one trace
            // shows the HTTP call, the publish and the consumer.
            ActivityContext.TryParse(message.TraceParent, null, out var parent);
            using var activity = Telemetry.ActivitySource.StartActivity("outbox publish", ActivityKind.Producer, parent);
            activity?.SetTag("messaging.message.id", message.MessageId);
            activity?.SetTag("paymentcore.message.type", message.Type);

            var payload = message.Deserialize();
            await bus.Publish(payload, payload.GetType(), context => context.MessageId = message.MessageId, cancellationToken);

            message.MarkPublished(clock.GetUtcNow());
            Telemetry.OutboxPublished.Add(1, new KeyValuePair<string, object?>("type", message.Type));
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return messages.Count;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox dispatch failed; unpublished messages will be retried")]
    private static partial void LogDispatchFailed(ILogger logger, Exception exception);
}
