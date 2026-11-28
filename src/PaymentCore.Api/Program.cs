using Microsoft.EntityFrameworkCore;
using PaymentCore.Api.Accounts;
using PaymentCore.Api.Common;
using PaymentCore.Api.Payments;
using PaymentCore.Infrastructure;
using PaymentCore.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("Connection string 'Postgres' is not configured.");

builder.Services.AddPaymentCoreInfrastructure(connectionString);
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<PaymentService>();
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

app.MapHealthChecks("/health");
app.MapAccountEndpoints();
app.MapPaymentEndpoints();

await app.RunAsync();

/// <summary>Exposed so the integration tests can host the API in memory.</summary>
public partial class Program;
