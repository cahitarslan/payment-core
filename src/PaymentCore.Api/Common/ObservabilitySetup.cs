using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using PaymentCore.Infrastructure.Observability;

namespace PaymentCore.Api.Common;

internal static class ObservabilitySetup
{
    private const string MassTransitSource = "MassTransit";

    /// <summary>
    /// Traces and metrics for HTTP in, HTTP out (bank), SQL, messaging and the
    /// service's own counters. Data is exported over OTLP only when the standard
    /// OTEL_EXPORTER_OTLP_ENDPOINT variable is set, so the service runs without
    /// a collector and does not log connection errors when there is none.
    /// </summary>
    public static IServiceCollection AddObservability(this IServiceCollection services, IConfiguration configuration)
    {
        var telemetry = services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService("payment-core"))
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddNpgsql()
                .AddSource(Telemetry.Name)
                .AddSource(MassTransitSource))
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddMeter(Telemetry.Name)
                .AddMeter(MassTransitSource));

        if (!string.IsNullOrWhiteSpace(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            telemetry.UseOtlpExporter();
        }

        return services;
    }
}
