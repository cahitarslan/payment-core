namespace PaymentCore.Infrastructure.Messaging;

// Messages other services may consume. They carry ids and amounts only, never
// internal state, and fields are only ever added, never renamed or removed.

public sealed record PaymentCaptured(Guid PaymentId, Guid PayerAccountId, Guid PayeeAccountId, long Amount, string Currency);

public sealed record PaymentRefunded(Guid PaymentId, Guid RefundId, long Amount, string Currency);

/// <summary>Asks the payout worker to send a reserved payout to the bank.</summary>
public sealed record PayoutRequested(Guid PayoutId);

public static class IntegrationMessages
{
    /// <summary>
    /// The only types the outbox will deserialize. A stored type name is looked
    /// up here instead of being handed to Type.GetType, so a tampered row cannot
    /// make the dispatcher instantiate an arbitrary type.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, Type> ByName = new[]
    {
        typeof(PaymentCaptured),
        typeof(PaymentRefunded),
        typeof(PayoutRequested),
    }.ToDictionary(type => type.Name);
}
