using System.Diagnostics;
using System.Text.Json;

namespace PaymentCore.Infrastructure.Messaging;

/// <summary>
/// A message waiting to be published. It is inserted in the same database
/// transaction as the business change that caused it, so either both exist or
/// neither does. A background dispatcher publishes it afterwards.
/// </summary>
public sealed class OutboxMessage
{
    public long Id { get; private set; }

    /// <summary>Sent as the broker message id, so a consumer can recognize a redelivery.</summary>
    public Guid MessageId { get; private set; }

    public string Type { get; private set; } = null!;
    public string Payload { get; private set; } = null!;

    /// <summary>W3C trace context of the request that produced the message.</summary>
    public string? TraceParent { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }

    private OutboxMessage()
    {
    }

    public static OutboxMessage From<TMessage>(TMessage message, DateTimeOffset now)
        where TMessage : class
    {
        var type = typeof(TMessage).Name;
        if (!IntegrationMessages.ByName.ContainsKey(type))
        {
            throw new ArgumentException($"{type} is not a registered integration message.", nameof(message));
        }

        return new OutboxMessage
        {
            MessageId = Guid.CreateVersion7(now),
            Type = type,
            Payload = JsonSerializer.Serialize(message),
            TraceParent = Activity.Current?.Id,
            CreatedAt = now,
        };
    }

    public object Deserialize() =>
        JsonSerializer.Deserialize(Payload, IntegrationMessages.ByName[Type])
        ?? throw new InvalidOperationException($"Outbox message {Id} has an empty payload.");

    public void MarkPublished(DateTimeOffset now) => PublishedAt = now;
}
