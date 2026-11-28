using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PaymentCore.Infrastructure.Messaging;

namespace PaymentCore.IntegrationTests;

public class OutboxTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Captured_payment_writes_its_event_and_the_dispatcher_publishes_it()
    {
        var payer = await api.OpenWalletAsync(balance: 1_000);
        var payee = await api.OpenWalletAsync();

        var payment = await api.CapturePaymentAsync(payer.Id, payee.Id, 250);

        var message = await WaitForPublishedAsync(nameof(PaymentCaptured), payment.Id);
        var captured = JsonSerializer.Deserialize<PaymentCaptured>(message.Payload)!;
        Assert.Equal(250, captured.Amount);
        Assert.Equal(payer.Id, captured.PayerAccountId);
    }

    [Fact]
    public async Task Declined_and_failed_payments_write_no_event()
    {
        var payer = await api.OpenWalletAsync(balance: 100);
        var payee = await api.OpenWalletAsync();

        var declined = await api.CapturePaymentAsync(payer.Id, payee.Id, 500);
        var failed = await api.PayAsync(payer.Id, Guid.NewGuid(), 50, ApiFixture.NewKey());

        Assert.Equal("declined", declined.Status);
        Assert.Equal(HttpStatusCode.NotFound, failed.StatusCode);
        var events = await api.QueryAsync(db => db.OutboxMessages
            .Where(m => m.Type == nameof(PaymentCaptured) && m.Payload.Contains(payer.Id.ToString()))
            .CountAsync());
        Assert.Equal(0, events);
    }

    [Fact]
    public async Task Replayed_request_does_not_write_a_second_event()
    {
        var payer = await api.OpenWalletAsync(balance: 1_000);
        var payee = await api.OpenWalletAsync();
        var key = ApiFixture.NewKey();

        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => api.PayAsync(payer.Id, payee.Id, 100, key)));

        var events = await api.QueryAsync(db => db.OutboxMessages
            .Where(m => m.Type == nameof(PaymentCaptured) && m.Payload.Contains(payer.Id.ToString()))
            .CountAsync());
        Assert.Equal(1, events);
    }

    [Fact]
    public void Unregistered_message_types_are_refused()
    {
        Assert.Throws<ArgumentException>(() => OutboxMessage.From(new { Anything = 1 }, DateTimeOffset.UtcNow));
    }

    private async Task<OutboxMessage> WaitForPublishedAsync(string type, Guid id)
    {
        for (var i = 0; i < 400; i++)
        {
            var message = await api.QueryAsync(db => db.OutboxMessages
                .AsNoTracking()
                .Where(m => m.Type == type && m.Payload.Contains(id.ToString()) && m.PublishedAt != null)
                .SingleOrDefaultAsync());
            if (message is not null)
            {
                return message;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException($"{type} for {id} was not published.");
    }
}
