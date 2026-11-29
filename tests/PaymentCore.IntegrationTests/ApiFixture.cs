using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PaymentCore.Api.Bank;
using PaymentCore.BankSimulator;
using PaymentCore.Infrastructure.Persistence;
using Testcontainers.PostgreSql;

namespace PaymentCore.IntegrationTests;

/// <summary>
/// Hosts the real API in memory against a real PostgreSQL database. Locking and
/// idempotency are database behaviours, so an in-memory fake would prove nothing.
///
/// The bank simulator is hosted in memory next to it, and the API's bank client
/// talks to it through the real HTTP pipeline, retries and circuit breaker
/// included. Messages travel over MassTransit's in-memory transport, so the
/// outbox, the dispatcher and the consumer all run; only RabbitMQ is absent.
///
/// By default a throwaway PostgreSQL container is started (Docker required).
/// Set PAYMENTCORE_TEST_POSTGRES to an admin connection string to use an
/// existing server instead; each fixture still gets its own database.
/// </summary>
public class ApiFixture : IAsyncLifetime
{
    private const string ServerVariable = "PAYMENTCORE_TEST_POSTGRES";

    private readonly string _databaseName = $"payment_core_test_{Guid.NewGuid():N}";
    private PostgreSqlContainer? _container;
    private string _adminConnectionString = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private WebApplicationFactory<Bank> _bankFactory = null!;

    public HttpClient Client { get; private set; } = null!;

    /// <summary>The simulated bank's state, for arranging faults and inspecting what it booked.</summary>
    public Bank Bank => _bankFactory.Services.GetRequiredService<Bank>();

    /// <summary>Calls the circuit breaker must see before it may open. High by default so fault tests do not trip it.</summary>
    protected virtual int CircuitMinimumThroughput => 1_000;

    /// <summary>Extra host settings for fixtures that test a differently configured API.</summary>
    protected virtual void ConfigureHost(IWebHostBuilder builder)
    {
    }

    public async Task InitializeAsync()
    {
        _adminConnectionString = Environment.GetEnvironmentVariable(ServerVariable) ?? await StartContainerAsync();

        await ExecuteAdminAsync($"CREATE DATABASE \"{_databaseName}\"");

        // Test classes run in parallel, each with its own database and pool, and
        // PostgreSQL allows 100 connections by default. A small pool per fixture
        // keeps the total under that; requests simply queue for a connection.
        var connectionString = new NpgsqlConnectionStringBuilder(_adminConnectionString)
        {
            Database = _databaseName,
            MaxPoolSize = 10,
        }.ConnectionString;
        _bankFactory = new WebApplicationFactory<Bank>();
        _ = _bankFactory.Server;

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => ConfigureHost(builder
            .UseSetting("ConnectionStrings:Postgres", connectionString)
            .UseSetting("Database:MigrateOnStartup", "true")
            .UseSetting("Messaging:Transport", "InMemory")
            .UseSetting("Messaging:RetryIntervals:0", "00:00:00.050")
            .UseSetting("Messaging:RetryIntervals:1", "00:00:00.050")
            .UseSetting("Outbox:PollInterval", "00:00:00.050")
            .UseSetting("Bank:RetryBaseDelay", "00:00:00.010")
            .UseSetting("Bank:CircuitMinimumThroughput", CircuitMinimumThroughput.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .ConfigureTestServices(services => services
                .AddHttpClient<BankClient>()
                .ConfigurePrimaryHttpMessageHandler(() => _bankFactory.Server.CreateHandler()))));
        Client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    public async Task DisposeAsync()
    {
        Client.Dispose();
        await _factory.DisposeAsync();
        await _bankFactory.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await ExecuteAdminAsync($"DROP DATABASE IF EXISTS \"{_databaseName}\" WITH (FORCE)");

        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }

    /// <summary>Runs a query against the test database with a fresh DbContext.</summary>
    public async Task<T> QueryAsync<T>(Func<PaymentCoreDbContext, Task<T>> query)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<PaymentCoreDbContext>());
    }

    public async Task<AccountDto> OpenWalletAsync(string currency = "TRY", long balance = 0)
    {
        var response = await Client.PostAsJsonAsync("/accounts", new { code = $"wallet-{Guid.NewGuid():N}", currency });
        response.EnsureSuccessStatusCode();
        var account = (await response.Content.ReadFromJsonAsync<AccountDto>())!;

        if (balance > 0)
        {
            using var deposit = Post($"/accounts/{account.Id}/deposits", new { amount = balance, currency }, NewKey());
            var deposited = await Client.SendAsync(deposit);
            deposited.EnsureSuccessStatusCode();
            account = (await deposited.Content.ReadFromJsonAsync<AccountDto>())!;
        }

        return account;
    }

    public async Task<AccountDto> GetAccountAsync(Guid id) =>
        (await Client.GetFromJsonAsync<AccountDto>($"/accounts/{id}"))!;

    public Task<HttpResponseMessage> PayAsync(Guid payer, Guid payee, long amount, string? key, string currency = "TRY")
    {
        var request = Post("/payments", new { payerAccountId = payer, payeeAccountId = payee, amount, currency }, key);
        return Client.SendAsync(request);
    }

    public Task<HttpResponseMessage> RefundAsync(Guid paymentId, long? amount, string? key)
    {
        var request = Post($"/payments/{paymentId}/refunds", new { amount }, key);
        return Client.SendAsync(request);
    }

    public async Task<PaymentDto> CapturePaymentAsync(Guid payer, Guid payee, long amount)
    {
        var response = await PayAsync(payer, payee, amount, NewKey());
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PaymentDto>())!;
    }

    public Task<HttpResponseMessage> PayoutAsync(Guid account, long amount, string? key, string destination = OpenIban, string currency = "TRY")
    {
        var request = Post($"/accounts/{account}/payouts", new { amount, currency, destination }, key);
        return Client.SendAsync(request);
    }

    public async Task<PayoutDto> RequestPayoutAsync(Guid account, long amount, string destination = OpenIban)
    {
        var response = await PayoutAsync(account, amount, NewKey(), destination);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PayoutDto>())!;
    }

    /// <summary>Polls until the payout leaves the pending state. The bank call happens on a background consumer.</summary>
    public async Task<PayoutDto> WaitForPayoutAsync(Guid payoutId, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(15));
        while (true)
        {
            var payout = (await Client.GetFromJsonAsync<PayoutDto>($"/payouts/{payoutId}"))!;
            if (payout.Status != "pending")
            {
                return payout;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Payout {payoutId} is still pending.");
            }

            await Task.Delay(25);
        }
    }

    public async Task<long> SystemBalanceAsync(string code) =>
        await QueryAsync(db => db.Accounts.Where(a => a.Code == code).Select(a => a.Balance).SingleOrDefaultAsync());

    public const string OpenIban = "TR330006100519786457841326";
    public const string ClosedIban = "TR330006100519786457840000";

    public static string NewKey() => Guid.NewGuid().ToString();

    private static HttpRequestMessage Post(string uri, object body, string? idempotencyKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = JsonContent.Create(body) };
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return request;
    }

    private async Task<string> StartContainerAsync()
    {
        _container = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await _container.StartAsync();
        return _container.GetConnectionString();
    }

    private async Task ExecuteAdminAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_adminConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

public sealed record AccountDto(Guid Id, string Code, string Type, string Currency, long Balance);

public sealed record PaymentDto(
    Guid Id, Guid PayerAccountId, Guid PayeeAccountId, long Amount, string Currency, string Status, string? DeclineReason, long RefundedAmount);

public sealed record RefundDto(Guid Id, Guid PaymentId, long Amount, string Currency, string PaymentStatus, long PaymentRefundedAmount);

public sealed record PayoutDto(Guid Id, Guid AccountId, long Amount, string Currency, string Status, string? FailureReason, string? BankTransferId);

public sealed record ProblemDto(string Title, int Status, string Code);
