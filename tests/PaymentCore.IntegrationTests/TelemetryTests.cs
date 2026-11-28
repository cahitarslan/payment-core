using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using PaymentCore.Infrastructure.Observability;

namespace PaymentCore.IntegrationTests;

public class TelemetryTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Payments_and_replays_are_counted()
    {
        var measurements = new ConcurrentBag<(string Instrument, string? Tag)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == Telemetry.Name)
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, _, tags, _) =>
            measurements.Add((instrument.Name, tags.Length > 0 ? tags[0].Value?.ToString() : null)));
        listener.Start();

        var payer = await api.OpenWalletAsync(balance: 100);
        var payee = await api.OpenWalletAsync();
        var key = ApiFixture.NewKey();
        await api.PayAsync(payer.Id, payee.Id, 60, key);
        await api.PayAsync(payer.Id, payee.Id, 60, key);
        await api.PayAsync(payer.Id, payee.Id, 60, ApiFixture.NewKey());

        Assert.Contains(("paymentcore.payments", "Captured"), measurements);
        Assert.Contains(("paymentcore.payments", "Declined"), measurements);
        Assert.Contains(("paymentcore.idempotency.replays", "payments"), measurements);
    }
}
