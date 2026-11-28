namespace PaymentCore.Api.Reconciliation;

internal static class ReconciliationEndpoints
{
    public static IEndpointRouteBuilder MapReconciliationEndpoints(this IEndpointRouteBuilder app)
    {
        // A GET because it changes nothing. In production a scheduler would call
        // it after the bank publishes the day's statement and alert on clean=false.
        app.MapGet("/reconciliation", async (DateOnly? date, ReconciliationService service, TimeProvider clock, CancellationToken ct) =>
        {
            var day = date ?? DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            return Results.Ok(await service.RunAsync(day, ct));
        }).WithTags("Reconciliation");

        return app;
    }
}
