using System.Text.Json;
using System.Text.Json.Serialization;

namespace PaymentCore.BankSimulator;

/// <summary>
/// A stand-in for a bank's transfer API. An explicit entry point instead of
/// top-level statements, so this assembly does not export a second global
/// "Program" type next to the API's when both are referenced by the tests.
/// </summary>
public static class BankSimulatorApp
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<Bank>();
        builder.Services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower)));

        var app = builder.Build();

        app.MapPost("/transfers", (TransferRequest request, Bank bank) =>
        {
            if (request.Amount <= 0 || string.IsNullOrWhiteSpace(request.Destination) || request.Currency is not { Length: 3 })
            {
                return Results.Json(new { code = "invalid_request" }, statusCode: StatusCodes.Status400BadRequest);
            }

            var fault = bank.NextFault();
            if (fault == FaultMode.Unavailable)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            var (outcome, transfer) = bank.Book(request);
            if (fault == FaultMode.BookThenFail)
            {
                return Results.StatusCode(StatusCodes.Status500InternalServerError);
            }

            return outcome switch
            {
                TransferOutcome.Booked => Results.Json(transfer, statusCode: StatusCodes.Status201Created),
                TransferOutcome.AlreadyBooked => Results.Ok(transfer),
                TransferOutcome.ReferenceConflict => Results.Json(new { code = "reference_conflict" }, statusCode: StatusCodes.Status409Conflict),
                _ => Results.Json(new { code = "account_closed" }, statusCode: StatusCodes.Status422UnprocessableEntity),
            };
        });

        app.MapGet("/statement", (DateOnly date, Bank bank) => Results.Ok(new { date, transfers = bank.Statement(date) }));

        // Fault injection, for demos and tests. A real bank fails without being asked.
        app.MapPost("/admin/faults", (FaultRequest fault, Bank bank) =>
        {
            bank.SetFault(fault);
            return Results.NoContent();
        });

        app.MapGet("/health", () => Results.Ok());

        await app.RunAsync();
    }
}
