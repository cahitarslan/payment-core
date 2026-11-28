using Microsoft.AspNetCore.Mvc;
using PaymentCore.Api.Common;
using PaymentCore.Infrastructure.Idempotency;

namespace PaymentCore.Api.Payments;

internal static class PaymentEndpoints
{
    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/payments").WithTags("Payments");

        group.MapPost("/", async (
            CreatePaymentRequest request,
            [FromHeader(Name = IdempotentExecutor.HeaderName)] string? idempotencyKey,
            PaymentService service,
            HttpContext context,
            CancellationToken ct) =>
        {
            var response = await service.CreateAsync(request, idempotencyKey, ct);
            return response.ToHttpResult(context);
        });

        group.MapGet("/{id:guid}", async (Guid id, PaymentService service, CancellationToken ct) =>
            Results.Ok(await service.GetAsync(id, ct)));

        group.MapPost("/{id:guid}/refunds", async (
            Guid id,
            RefundRequest? request,
            [FromHeader(Name = IdempotentExecutor.HeaderName)] string? idempotencyKey,
            PaymentService service,
            HttpContext context,
            CancellationToken ct) =>
        {
            var response = await service.RefundAsync(id, request ?? new RefundRequest(null, null), idempotencyKey, ct);
            return response.ToHttpResult(context);
        });

        return app;
    }
}
