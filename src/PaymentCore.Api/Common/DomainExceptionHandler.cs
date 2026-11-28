using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using PaymentCore.Domain;
using Polly;

namespace PaymentCore.Api.Common;

/// <summary>
/// Translates business rule violations and malformed requests into RFC 9457
/// problem responses. Anything else falls through to the default 500 handler,
/// which hides exception details from the caller.
/// </summary>
internal sealed class DomainExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is BadHttpRequestException badRequest)
        {
            // Unreadable body, wrong content type, malformed JSON.
            return await WriteAsync(httpContext, exception, badRequest.StatusCode, "The request could not be read.", "malformed_request");
        }

        if (exception is HttpRequestException or ExecutionRejectedException)
        {
            // The only outbound call made while serving a request is to the bank
            // (reconciliation). Unreachable, timed out or circuit open: say so,
            // instead of a bare 500.
            return await WriteAsync(
                httpContext, exception, StatusCodes.Status503ServiceUnavailable, "The bank could not be reached.", "bank_unavailable");
        }

        if (exception is not DomainException domainException)
        {
            return false;
        }

        var status = domainException.Code switch
        {
            ErrorCodes.AccountNotFound or ErrorCodes.PaymentNotFound or ErrorCodes.PayoutNotFound => StatusCodes.Status404NotFound,
            ErrorCodes.AccountCodeTaken => StatusCodes.Status409Conflict,
            ErrorCodes.IdempotencyKeyMissing or ErrorCodes.IdempotencyKeyInvalid => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status422UnprocessableEntity,
        };

        return await WriteAsync(httpContext, exception, status, domainException.Message, domainException.Code);
    }

    private async ValueTask<bool> WriteAsync(HttpContext httpContext, Exception exception, int status, string title, string code)
    {
        httpContext.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = status,
                Title = title,
                Type = $"urn:payment-core:error:{code}",
                Extensions = { ["code"] = code },
            },
        });
    }
}
