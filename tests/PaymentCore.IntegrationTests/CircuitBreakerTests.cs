using System.Net;
using System.Net.Http.Json;
using PaymentCore.BankSimulator;

namespace PaymentCore.IntegrationTests;

/// <summary>A fixture whose circuit breaker opens after a handful of calls, as it would under real load.</summary>
public sealed class SensitiveCircuitFixture : ApiFixture
{
    protected override int CircuitMinimumThroughput => 4;
}

public class CircuitBreakerTests(SensitiveCircuitFixture api) : IClassFixture<SensitiveCircuitFixture>
{
    [Fact]
    public async Task Bank_that_stays_down_stops_being_called_and_the_money_stays_reserved()
    {
        var wallet = await api.OpenWalletAsync(balance: 10_000);
        api.Bank.SetFault(new FaultRequest(FaultMode.Unavailable, Count: null));
        var callsBefore = api.Bank.TransferCalls;

        var accepted = await api.RequestPayoutAsync(wallet.Id, 3_000);

        // 3 deliveries (1 + 2 redeliveries) of 4 HTTP attempts each would be 12
        // calls. The breaker opens after the first few failures and the rest
        // fail fast without reaching the bank.
        await Task.Delay(TimeSpan.FromSeconds(2));
        var calls = api.Bank.TransferCalls - callsBefore;
        Assert.InRange(calls, 4, 11);

        // Nothing is known about the transfer, so nothing is decided: the
        // payout is still pending, the money is neither spendable nor gone.
        var payout = await api.Client.GetFromJsonAsync<PayoutDto>($"/payouts/{accepted.Id}");
        Assert.Equal("pending", payout!.Status);
        Assert.Equal(7_000, (await api.GetAccountAsync(wallet.Id)).Balance);
        Assert.Equal(3_000, await api.SystemBalanceAsync("SYSTEM_PAYOUT_CLEARING_TRY"));

        // Reconciliation needs the bank too. It says so instead of failing vaguely.
        var reconciliation = await api.Client.GetAsync("/reconciliation");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reconciliation.StatusCode);
        Assert.Equal("bank_unavailable", (await reconciliation.Content.ReadFromJsonAsync<ProblemDto>())!.Code);
    }
}
