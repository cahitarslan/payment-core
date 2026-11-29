using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PaymentCore.Api.Accounts;
using PaymentCore.Api.Payments;

namespace PaymentCore.Api.Demo;

/// <summary>
/// What changes when the API is open to anonymous visitors: requests are rate
/// limited per visitor and in total, amounts and bodies are capped, the data
/// is wiped daily, and only the endpoints the demo page uses are mapped.
/// </summary>
internal static class PublicDemoSetup
{
    public const string RateLimitedCode = "rate_limited";
    public const string AmountLimitCode = "demo_amount_limit";

    public static PublicDemoOptions AddPublicDemo(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(PublicDemoOptions.Section).Get<PublicDemoOptions>() ?? new PublicDemoOptions();
        services.AddOptions<PublicDemoOptions>().BindConfiguration(PublicDemoOptions.Section);

        if (!options.Enabled)
        {
            return options;
        }

        services.AddHostedService<DemoReset>();
        services.AddRateLimiter(limiter =>
        {
            limiter.GlobalLimiter = PartitionedRateLimiter.CreateChained(
                PerVisitor(options),
                WalletsPerVisitor(options),
                ServerWide(options));
            limiter.OnRejected = (context, cancellationToken) => WriteRejectionAsync(context, cancellationToken);
        });

        return options;
    }

    /// <summary>Response headers for the demo page: no framing, no third-party scripts beyond the pinned CDN.</summary>
    public static IApplicationBuilder UseDemoSecurityHeaders(this IApplicationBuilder app) => app.Use((context, next) =>
    {
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy =
            "default-src 'self'; script-src 'self' https://cdn.jsdelivr.net; " +
            "style-src 'self' https://fonts.googleapis.com; font-src https://fonts.gstatic.com; " +
            "img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
        return next(context);
    });

    /// <summary>Rate limits and the body size cap. Placed after static files, so page assets are not counted.</summary>
    public static IApplicationBuilder UseDemoRequestLimits(this IApplicationBuilder app, PublicDemoOptions options)
    {
        app.Use((context, next) =>
        {
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodySize)
            {
                bodySize.MaxRequestBodySize = options.MaxRequestBodySize;
            }

            return next(context);
        });
        return app.UseRateLimiter();
    }

    /// <summary>Rejects deposits and payments above <see cref="PublicDemoOptions.MaxAmount"/> before they reach the ledger.</summary>
    public static TBuilder WithDemoAmountLimit<TBuilder>(this TBuilder builder, PublicDemoOptions options)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var amounts = context.Arguments.OfType<DepositRequest>().Select(request => request.Amount)
                .Concat(context.Arguments.OfType<CreatePaymentRequest>().Select(request => request.Amount));

            if (amounts.All(amount => amount <= options.MaxAmount))
            {
                return await next(context);
            }

            var max = (options.MaxAmount / 100m).ToString("N2", CultureInfo.InvariantCulture);
            return Problem(StatusCodes.Status422UnprocessableEntity, $"The public demo accepts amounts up to {max}.", AmountLimitCode);
        });

    private static bool IsExempt(HttpContext context) => context.Request.Path.StartsWithSegments("/health");

    private static PartitionedRateLimiter<HttpContext> PerVisitor(PublicDemoOptions options) =>
        PartitionedRateLimiter.Create<HttpContext, string>(context => IsExempt(context)
            ? RateLimitPartition.GetNoLimiter("exempt")
            : RateLimitPartition.GetTokenBucketLimiter(ClientAddress.KeyOf(context, options.ClientIpHeader), _ => new TokenBucketRateLimiterOptions
            {
                TokenLimit = options.PerClientBurst,
                // Refilled every 10 seconds, so the per-minute rate arrives evenly.
                TokensPerPeriod = Math.Max(1, options.PerClientPerMinute / 6),
                ReplenishmentPeriod = TimeSpan.FromSeconds(10),
                QueueLimit = 0,
                AutoReplenishment = true,
            }));

    private static PartitionedRateLimiter<HttpContext> WalletsPerVisitor(PublicDemoOptions options) =>
        PartitionedRateLimiter.Create<HttpContext, string>(context =>
            HttpMethods.IsPost(context.Request.Method) && context.Request.Path.Equals("/accounts", StringComparison.OrdinalIgnoreCase)
                ? RateLimitPartition.GetFixedWindowLimiter(ClientAddress.KeyOf(context, options.ClientIpHeader), _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = options.WalletsPerClientPerHour,
                    Window = TimeSpan.FromHours(1),
                    QueueLimit = 0,
                })
                : RateLimitPartition.GetNoLimiter("other"));

    /// <summary>A cap across all visitors, so many of them at once cannot exhaust the database connection pool.</summary>
    private static PartitionedRateLimiter<HttpContext> ServerWide(PublicDemoOptions options) =>
        PartitionedRateLimiter.Create<HttpContext, string>(context => IsExempt(context)
            ? RateLimitPartition.GetNoLimiter("exempt")
            : RateLimitPartition.GetConcurrencyLimiter("server", _ => new ConcurrencyLimiterOptions
            {
                PermitLimit = options.MaxConcurrentRequests,
                QueueLimit = options.ConcurrentQueueLimit,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            }));

    private static async ValueTask WriteRejectionAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait)
            ? Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds))
            : 10;
        var response = context.HttpContext.Response;
        response.StatusCode = StatusCodes.Status429TooManyRequests;
        response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);
        await response.WriteAsJsonAsync(
            ProblemBody(StatusCodes.Status429TooManyRequests, "Too many requests for the public demo. Try again shortly.", RateLimitedCode),
            options: null,
            contentType: "application/problem+json",
            cancellationToken);
    }

    private static IResult Problem(int status, string title, string code) =>
        Results.Problem(ProblemBody(status, title, code));

    private static ProblemDetails ProblemBody(int status, string title, string code) => new()
    {
        Status = status,
        Title = title,
        Type = $"urn:payment-core:error:{code}",
        Extensions = { ["code"] = code },
    };
}
