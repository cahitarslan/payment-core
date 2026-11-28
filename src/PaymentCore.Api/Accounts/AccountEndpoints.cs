using Microsoft.AspNetCore.Mvc;
using PaymentCore.Api.Common;
using PaymentCore.Infrastructure.Idempotency;

namespace PaymentCore.Api.Accounts;

internal static class AccountEndpoints
{
    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/accounts").WithTags("Accounts");

        group.MapPost("/", async (OpenAccountRequest request, AccountService service, CancellationToken ct) =>
        {
            var account = await service.OpenWalletAsync(request, ct);
            return Results.Created($"/accounts/{account.Id}", account);
        });

        group.MapGet("/{id:guid}", async (Guid id, AccountService service, CancellationToken ct) =>
            Results.Ok(await service.GetAsync(id, ct)));

        group.MapPost("/{id:guid}/deposits", async (
            Guid id,
            DepositRequest request,
            [FromHeader(Name = IdempotentExecutor.HeaderName)] string? idempotencyKey,
            AccountService service,
            HttpContext context,
            CancellationToken ct) =>
        {
            var response = await service.DepositAsync(id, request, idempotencyKey, ct);
            return response.ToHttpResult(context);
        });

        return app;
    }
}
