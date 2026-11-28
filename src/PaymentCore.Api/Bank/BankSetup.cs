using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace PaymentCore.Api.Bank;

internal static class BankSetup
{
    /// <summary>
    /// Registers the bank client with the standard resilience pipeline:
    /// total timeout, retry, circuit breaker, per-attempt timeout.
    ///
    /// Retry handles a bank that hiccups. The circuit breaker handles a bank
    /// that is down: after enough failures it stops calling for a while, so
    /// worker threads are not all stuck waiting on timeouts and the bank is not
    /// hammered while it tries to recover.
    /// </summary>
    public static IServiceCollection AddBankClient(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(BankOptions.Section).Get<BankOptions>() ?? new BankOptions();

        services.AddHttpClient<BankClient>(client => client.BaseAddress = options.BaseAddress)
            .AddStandardResilienceHandler(resilience =>
            {
                resilience.TotalRequestTimeout.Timeout = options.TotalTimeout;
                resilience.AttemptTimeout.Timeout = options.AttemptTimeout;

                // The standard handler retries every HTTP method, POST included.
                // That is correct here only because transfers are idempotent on
                // their reference; see BankClient.
                resilience.Retry.MaxRetryAttempts = options.MaxRetries;
                resilience.Retry.Delay = options.RetryBaseDelay;
                resilience.Retry.BackoffType = DelayBackoffType.Exponential;
                resilience.Retry.UseJitter = true;

                resilience.CircuitBreaker.MinimumThroughput = options.CircuitMinimumThroughput;
                resilience.CircuitBreaker.FailureRatio = options.CircuitFailureRatio;
                resilience.CircuitBreaker.SamplingDuration = options.CircuitSamplingDuration;
                resilience.CircuitBreaker.BreakDuration = options.CircuitBreakDuration;
            });

        return services;
    }
}
