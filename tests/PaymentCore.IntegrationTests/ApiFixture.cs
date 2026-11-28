using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PaymentCore.Infrastructure.Persistence;
using Testcontainers.PostgreSql;

namespace PaymentCore.IntegrationTests;

/// <summary>
/// Hosts the real API in memory against a real PostgreSQL database. Locking and
/// idempotency are database behaviours, so an in-memory fake would prove nothing.
///
/// By default a throwaway PostgreSQL container is started (Docker required).
/// Set PAYMENTCORE_TEST_POSTGRES to an admin connection string to use an
/// existing server instead; each fixture still gets its own database.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    private const string ServerVariable = "PAYMENTCORE_TEST_POSTGRES";

    private readonly string _databaseName = $"payment_core_test_{Guid.NewGuid():N}";
    private PostgreSqlContainer? _container;
    private string _adminConnectionString = null!;
    private WebApplicationFactory<Program> _factory = null!;

    public HttpClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        _adminConnectionString = Environment.GetEnvironmentVariable(ServerVariable) ?? await StartContainerAsync();

        await ExecuteAdminAsync($"CREATE DATABASE \"{_databaseName}\"");

        var connectionString = new NpgsqlConnectionStringBuilder(_adminConnectionString) { Database = _databaseName }.ConnectionString;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Postgres", connectionString)
            .UseSetting("Database:MigrateOnStartup", "true"));
        Client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        Client.Dispose();
        await _factory.DisposeAsync();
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

public sealed record PaymentDto(Guid Id, Guid PayerAccountId, Guid PayeeAccountId, long Amount, string Currency, string Status, string? DeclineReason);

public sealed record ProblemDto(string Title, int Status, string Code);
