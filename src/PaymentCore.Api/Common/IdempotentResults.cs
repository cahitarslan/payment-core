using PaymentCore.Infrastructure.Idempotency;

namespace PaymentCore.Api.Common;

internal static class IdempotentResults
{
    public const string ReplayedHeader = "Idempotent-Replayed";

    /// <summary>
    /// Writes the stored JSON verbatim, so the first response and every replay
    /// are byte-for-byte identical.
    /// </summary>
    public static IResult ToHttpResult(this IdempotentResponse response, HttpContext context)
    {
        if (response.Replayed)
        {
            context.Response.Headers[ReplayedHeader] = "true";
        }

        return Results.Text(response.Body, "application/json", statusCode: response.StatusCode);
    }
}
