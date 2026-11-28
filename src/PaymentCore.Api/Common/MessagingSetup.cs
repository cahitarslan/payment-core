using MassTransit;
using PaymentCore.Api.Payouts;

namespace PaymentCore.Api.Common;

public sealed class MessagingOptions
{
    public const string Section = "Messaging";

    /// <summary>"RabbitMq", or "InMemory" to run without a broker (tests, quick local runs).</summary>
    public string Transport { get; set; } = "RabbitMq";

    public string Host { get; set; } = "localhost";
    public string VirtualHost { get; set; } = "/";
    public string Username { get; set; } = "guest";
    public string Password { get; set; } = "guest";

    /// <summary>
    /// Waits between redeliveries of a message whose consumer threw. After the
    /// last one the message moves to the queue's _error queue for a person to
    /// inspect and re-drive; processing is idempotent, so re-driving is safe.
    /// </summary>
    public TimeSpan[] RetryIntervals { get; set; } = [];

    internal static readonly TimeSpan[] DefaultRetryIntervals =
        [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15)];
}

internal static class MessagingSetup
{
    public static IServiceCollection AddMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(MessagingOptions.Section).Get<MessagingOptions>() ?? new MessagingOptions();
        
        // The default lives here and not on the property: the configuration
        // binder appends to a non-empty array instead of replacing it.
        var retryIntervals = options.RetryIntervals is { Length: > 0 } ? options.RetryIntervals : MessagingOptions.DefaultRetryIntervals;

        services.AddMassTransit(bus =>
        {
            bus.SetKebabCaseEndpointNameFormatter();
            bus.AddConsumer<PayoutRequestedConsumer>();

            if (string.Equals(options.Transport, "InMemory", StringComparison.OrdinalIgnoreCase))
            {
                bus.UsingInMemory((context, cfg) =>
                {
                    cfg.UseMessageRetry(retry => retry.Intervals(retryIntervals));
                    cfg.ConfigureEndpoints(context);
                });
            }
            else
            {
                bus.UsingRabbitMq((context, cfg) =>
                {
                    cfg.Host(options.Host, options.VirtualHost, host =>
                    {
                        host.Username(options.Username);
                        host.Password(options.Password);
                    });
                    cfg.UseMessageRetry(retry => retry.Intervals(retryIntervals));
                    cfg.ConfigureEndpoints(context);
                });
            }
        });

        return services;
    }
}
