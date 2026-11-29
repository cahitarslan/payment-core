using Microsoft.EntityFrameworkCore;
using PaymentCore.Api.Accounts;
using PaymentCore.Api.Bank;
using PaymentCore.Api.Common;
using PaymentCore.Api.Demo;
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
var publicDemo = builder.Services.AddPublicDemo(builder.Configuration);

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<PaymentCoreDbContext>().Database.MigrateAsync();
}

if (publicDemo.Enabled)
{
    app.UseDemoSecurityHeaders();
}

// The interactive demo at /demo/ is a static page that calls the endpoints below.
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    // Revalidate on every load (a cheap 304 when nothing changed), so a new
    // deploy never mixes a cached page with newer scripts.
    OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = "no-cache",
});

if (publicDemo.Enabled)
{
    app.UseDemoRequestLimits(publicDemo);
}

app.MapHealthChecks("/health");

var api = app.MapGroup("");
if (publicDemo.Enabled)
{
    api.WithDemoAmountLimit(publicDemo);
}

api.MapAccountEndpoints();
api.MapPaymentEndpoints();

if (publicDemo.Enabled)
{
    // Anonymous visitors get only what the demo page uses. Payouts and
    // reconciliation need the bank simulator; run them locally.
    app.MapGet("/", () => Results.Redirect("/demo/")).ExcludeFromDescription();
}
else
{
    api.MapPayoutEndpoints();
    api.MapReconciliationEndpoints();
}

await app.RunAsync();

/// <summary>Exposed so the integration tests can host the API in memory.</summary>
public partial class Program;
