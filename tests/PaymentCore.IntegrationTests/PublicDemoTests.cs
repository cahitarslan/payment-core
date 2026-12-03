using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using PaymentCore.Api.Demo;

namespace PaymentCore.IntegrationTests;

/// <summary>The API configured as the public, anonymous demo.</summary>
public sealed class PublicDemoFixture : ApiFixture
{
    public const int Burst = 40;
    public const long MaxAmount = 100_000;

    protected override void ConfigureHost(IWebHostBuilder builder) => builder
        .UseSetting("PublicDemo:Enabled", "true")
        .UseSetting("PublicDemo:ClientIpHeader", "X-Forwarded-For")
        .UseSetting("PublicDemo:PerClientBurst", Burst.ToString(System.Globalization.CultureInfo.InvariantCulture))
        .UseSetting("PublicDemo:PerClientPerMinute", "6")
        .UseSetting("PublicDemo:MaxAmount", MaxAmount.ToString(System.Globalization.CultureInfo.InvariantCulture));
}

public class PublicDemoTests(PublicDemoFixture api) : IClassFixture<PublicDemoFixture>
{
    [Fact]
    public async Task Amounts_above_the_cap_are_refused_before_they_reach_the_ledger()
    {
        var wallet = await api.OpenWalletAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/accounts/{wallet.Id}/deposits")
        {
            Content = JsonContent.Create(new { amount = PublicDemoFixture.MaxAmount + 1, currency = "TRY" }),
        };
        request.Headers.Add("Idempotency-Key", ApiFixture.NewKey());

        var response = await api.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(PublicDemoSetup.AmountLimitCode, (await response.Content.ReadFromJsonAsync<ProblemDto>())!.Code);
        Assert.Equal(0, (await api.GetAccountAsync(wallet.Id)).Balance);
    }

    [Fact]
    public async Task A_visitor_past_the_burst_is_told_when_to_come_back()
    {
        const string visitor = "203.0.113.7";
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < PublicDemoFixture.Burst + 5; i++)
        {
            statuses.Add((await GetAsVisitorAsync($"/accounts/{Guid.NewGuid()}", visitor)).StatusCode);
        }

        Assert.Equal(PublicDemoFixture.Burst, statuses.Count(s => s == HttpStatusCode.NotFound));
        var limited = await GetAsVisitorAsync($"/accounts/{Guid.NewGuid()}", visitor);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.Headers.RetryAfter);
        Assert.Equal(PublicDemoSetup.RateLimitedCode, (await limited.Content.ReadFromJsonAsync<ProblemDto>())!.Code);

        // Another visitor and the health probe are not affected.
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsVisitorAsync($"/accounts/{Guid.NewGuid()}", "198.51.100.9")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsVisitorAsync("/health", visitor)).StatusCode);
    }

    [Fact]
    public async Task Only_the_endpoints_the_demo_uses_are_exposed()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await api.Client.GetAsync("/reconciliation")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Client.GetAsync($"/payouts/{Guid.NewGuid()}")).StatusCode);

        var root = await api.Client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, root.StatusCode);
        Assert.Equal("/demo/", root.Headers.Location?.ToString());
    }

    [Fact]
    public async Task The_demo_page_is_served_with_a_content_security_policy()
    {
        var page = await api.Client.GetAsync("/demo/");

        page.EnsureSuccessStatusCode();
        Assert.Contains("frame-ancestors 'none'", page.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Wiping_empties_every_table_and_the_api_keeps_working()
    {
        var payer = await api.OpenWalletAsync(balance: 5_000);
        var payee = await api.OpenWalletAsync();
        await api.CapturePaymentAsync(payer.Id, payee.Id, 1_000);

        await api.QueryAsync(async db =>
        {
            await DemoReset.WipeAsync(db, CancellationToken.None);
            return true;
        });

        Assert.Equal(0, await api.QueryAsync(db => db.Accounts.CountAsync()));
        Assert.Equal(0, await api.QueryAsync(db => db.JournalEntries.CountAsync()));
        Assert.Equal(HttpStatusCode.NotFound, (await api.Client.GetAsync($"/accounts/{payer.Id}")).StatusCode);

        // System accounts are recreated on first use.
        var freshPayer = await api.OpenWalletAsync(balance: 5_000);
        var freshPayee = await api.OpenWalletAsync();
        var payment = await api.CapturePaymentAsync(freshPayer.Id, freshPayee.Id, 1_000);
        Assert.Equal("captured", payment.Status);
    }

    [Theory]
    [InlineData("/robots.txt", "text/plain", "Sitemap: https://payment-core.cahitarslan.com/sitemap.xml")]
    [InlineData("/sitemap.xml", "text/xml", "<loc>https://payment-core.cahitarslan.com/demo/</loc>")]
    [InlineData("/llms.txt", "text/plain", "# Payment Core")]
    public async Task Search_engines_find_the_demo_and_its_summary(string path, string mediaType, string expected)
    {
        var response = await GetAsVisitorAsync(path, "192.0.2.44");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(mediaType, response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(expected, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("2026-11-29T00:30:00Z", "2026-11-29T01:00:00Z")]
    [InlineData("2026-11-29T01:00:00Z", "2026-11-30T01:00:00Z")]
    [InlineData("2026-11-29T23:59:00Z", "2026-11-30T01:00:00Z")]
    public void The_next_wipe_is_the_next_reset_time_strictly_after_now(string now, string expected) =>
        Assert.Equal(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            DemoReset.NextReset(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture), new TimeOnly(1, 0)));

    private Task<HttpResponseMessage> GetAsVisitorAsync(string path, string address)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("X-Forwarded-For", address);
        return api.Client.SendAsync(request);
    }
}
