using Microsoft.AspNetCore.Mvc;
using PaymentCore.Api.Common;
using PaymentCore.Infrastructure.Idempotency;

namespace PaymentCore.Api.Payouts;

internal static class PayoutEndpoints
{
    public static IEndpointRouteBuilder MapPayoutEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/accounts/{id:guid}/payouts", async (
            Guid id,
            CreatePayoutRequest request,
            [FromHeader(Name = IdempotentExecutor.HeaderName)] string? idempotencyKey,
            PayoutService service,
            HttpContext context,
            CancellationToken ct) =>
        {
            var response = await service.RequestAsync(id, request, idempotencyKey, ct);
            return response.ToHttpResult(context);
        }).WithTags("Payouts");

        app.MapGet("/payouts/{id:guid}", async (Guid id, PayoutService service, CancellationToken ct) =>
            Results.Ok(await service.GetAsync(id, ct))).WithTags("Payouts");

        return app;
    }
}
