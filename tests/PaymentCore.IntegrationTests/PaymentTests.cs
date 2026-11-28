using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;

namespace PaymentCore.IntegrationTests;

public class PaymentTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Captured_payment_moves_money_and_can_be_fetched()
    {
        var payer = await api.OpenWalletAsync(balance: 10_000);
        var payee = await api.OpenWalletAsync();

        var response = await api.PayAsync(payer.Id, payee.Id, 2_500, ApiFixture.NewKey());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var payment = (await response.Content.ReadFromJsonAsync<PaymentDto>())!;
        Assert.Equal("captured", payment.Status);
        Assert.Equal(7_500, (await api.GetAccountAsync(payer.Id)).Balance);
        Assert.Equal(2_500, (await api.GetAccountAsync(payee.Id)).Balance);

        var fetched = await api.Client.GetFromJsonAsync<PaymentDto>($"/payments/{payment.Id}");
        Assert.Equal(payment, fetched);
    }

    [Fact]
    public async Task Payment_beyond_balance_is_recorded_as_declined_without_a_ledger_entry()
    {
        var payer = await api.OpenWalletAsync(balance: 100);
        var payee = await api.OpenWalletAsync();

        var response = await api.PayAsync(payer.Id, payee.Id, 101, ApiFixture.NewKey());

        var payment = (await response.Content.ReadFromJsonAsync<PaymentDto>())!;
        Assert.Equal("declined", payment.Status);
        Assert.Equal("insufficient_funds", payment.DeclineReason);
        Assert.Equal(100, (await api.GetAccountAsync(payer.Id)).Balance);
        Assert.False(await api.QueryAsync(db => db.JournalEntries.AnyAsync(e => e.ReferenceId == payment.Id)));
    }

    [Fact]
    public async Task Retry_with_the_same_key_replays_the_response_and_charges_once()
    {
        var payer = await api.OpenWalletAsync(balance: 10_000);
        var payee = await api.OpenWalletAsync();
        var key = ApiFixture.NewKey();

        var first = await api.PayAsync(payer.Id, payee.Id, 1_000, key);
        var retry = await api.PayAsync(payer.Id, payee.Id, 1_000, key);

        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await retry.Content.ReadAsStringAsync());
        Assert.False(first.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal("true", retry.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal(9_000, (await api.GetAccountAsync(payer.Id)).Balance);
    }

    [Fact]
    public async Task Reusing_a_key_for_a_different_request_is_rejected()
    {
        var payer = await api.OpenWalletAsync(balance: 10_000);
        var payee = await api.OpenWalletAsync();
        var key = ApiFixture.NewKey();
        await api.PayAsync(payer.Id, payee.Id, 1_000, key);

        var response = await api.PayAsync(payer.Id, payee.Id, 2_000, key);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("idempotency_key_reused", (await response.Content.ReadFromJsonAsync<ProblemDto>())!.Code);
        Assert.Equal(9_000, (await api.GetAccountAsync(payer.Id)).Balance);
    }

    [Fact]
    public async Task Payment_without_an_idempotency_key_is_rejected()
    {
        var payer = await api.OpenWalletAsync(balance: 1_000);
        var payee = await api.OpenWalletAsync();

        var response = await api.PayAsync(payer.Id, payee.Id, 100, key: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("idempotency_key_missing", (await response.Content.ReadFromJsonAsync<ProblemDto>())!.Code);
    }

    [Fact]
    public async Task Failed_request_does_not_consume_the_idempotency_key()
    {
        var payer = await api.OpenWalletAsync(balance: 1_000);
        var payee = await api.OpenWalletAsync();
        var key = ApiFixture.NewKey();

        var notFound = await api.PayAsync(payer.Id, Guid.NewGuid(), 100, key);
        var corrected = await api.PayAsync(payer.Id, payee.Id, 100, key);

        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
        Assert.Equal(HttpStatusCode.Created, corrected.StatusCode);
    }

    [Theory]
    [InlineData(0, "TRY", "invalid_amount")]
    [InlineData(-5, "TRY", "invalid_amount")]
    [InlineData(100, "TL", "invalid_currency")]
    [InlineData(100, "USD", "currency_mismatch")]
    public async Task Invalid_payments_are_rejected(long amount, string currency, string expectedCode)
    {
        var payer = await api.OpenWalletAsync(balance: 1_000);
        var payee = await api.OpenWalletAsync();

        var response = await api.PayAsync(payer.Id, payee.Id, amount, ApiFixture.NewKey(), currency);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(expectedCode, (await response.Content.ReadFromJsonAsync<ProblemDto>())!.Code);
        Assert.Equal(1_000, (await api.GetAccountAsync(payer.Id)).Balance);
    }

    [Fact]
    public async Task Malformed_json_is_a_bad_request_not_a_server_error()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/payments")
        {
            Content = new StringContent("not json", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", ApiFixture.NewKey());

        var response = await api.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("malformed_request", (await response.Content.ReadFromJsonAsync<ProblemDto>())!.Code);
    }

    [Fact]
    public async Task Duplicate_account_code_is_a_conflict()
    {
        var body = new { code = $"dup-{Guid.NewGuid():N}", currency = "TRY" };
        (await api.Client.PostAsJsonAsync("/accounts", body)).EnsureSuccessStatusCode();

        var response = await api.Client.PostAsJsonAsync("/accounts", body);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Health_endpoint_reports_healthy()
    {
        var response = await api.Client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
