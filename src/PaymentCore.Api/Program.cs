using Microsoft.EntityFrameworkCore;
using PaymentCore.Api.Accounts;
using PaymentCore.Api.Bank;
using PaymentCore.Api.Common;
using PaymentCore.Api.Payments;
using PaymentCore.Api.Payouts;
using PaymentCore.Api.Reconciliation;
using PaymentCore.Infrastructure;
using PaymentCore.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("Connection string 'Postgres' is not configured.");

builder.Services.AddPaymentCoreInfrastructure(connectionString);
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<PaymentService>();
builder.Services.AddScoped<PayoutService>();
builder.Services.AddScoped<PayoutProcessor>();
builder.Services.AddScoped<ReconciliationService>();
builder.Services.AddBankClient(builder.Configuration);
builder.Services.AddMessaging(builder.Configuration);
builder.Services.AddObservability(builder.Configuration);
builder.Services.ConfigureHttpJsonOptions(options => ApiJson.Configure(options.SerializerOptions));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DomainExceptionHandler>();
builder.Services.AddHealthChecks().AddDbContextCheck<PaymentCoreDbContext>();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<PaymentCoreDbContext>().Database.MigrateAsync();
}

// The interactive demo at /demo/ is a static page that calls the endpoints below.
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapHealthChecks("/health");
app.MapAccountEndpoints();
app.MapPaymentEndpoints();
app.MapPayoutEndpoints();
app.MapReconciliationEndpoints();

await app.RunAsync();

/// <summary>Exposed so the integration tests can host the API in memory.</summary>
public partial class Program;
