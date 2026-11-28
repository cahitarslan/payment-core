using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace PaymentCore.Infrastructure.Observability;

/// <summary>
/// The service's own traces and metrics. Names follow OpenTelemetry semantic
/// conventions where one exists. Tags are low-cardinality on purpose: a status
/// or a type, never an account or payment id.
/// </summary>
public static class Telemetry
{
    public const string Name = "PaymentCore";

    public static readonly ActivitySource ActivitySource = new(Name);

    private static readonly Meter Meter = new(Name);

    public static readonly Counter<long> Payments =
        Meter.CreateCounter<long>("paymentcore.payments", description: "Payment attempts, by status.");

    public static readonly Counter<long> Refunds =
        Meter.CreateCounter<long>("paymentcore.refunds", description: "Refunds issued.");

    public static readonly Counter<long> Payouts =
        Meter.CreateCounter<long>("paymentcore.payouts", description: "Payout state changes, by status.");

    public static readonly Counter<long> IdempotentReplays =
        Meter.CreateCounter<long>("paymentcore.idempotency.replays", description: "Duplicate requests answered from the stored response.");

    public static readonly Counter<long> OutboxPublished =
        Meter.CreateCounter<long>("paymentcore.outbox.published", description: "Outbox messages handed to the broker.");

    public static readonly Counter<long> ReconciliationDiscrepancies =
        Meter.CreateCounter<long>("paymentcore.reconciliation.discrepancies", description: "Differences found between ledger and bank, by kind.");

    public static KeyValuePair<string, object?> Tag(string key, object? value) => new(key, value);
}
