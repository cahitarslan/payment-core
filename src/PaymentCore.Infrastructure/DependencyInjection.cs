using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PaymentCore.Infrastructure.Idempotency;
using PaymentCore.Infrastructure.Messaging;
using PaymentCore.Infrastructure.Persistence;

namespace PaymentCore.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddPaymentCoreInfrastructure(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<PaymentCoreDbContext>(options => options
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention());
        services.AddScoped<IdempotentExecutor>();
        services.AddOptions<OutboxOptions>().BindConfiguration(OutboxOptions.Section);
        services.AddHostedService<OutboxDispatcher>();
        services.TryAddSingleton(TimeProvider.System);
        return services;
    }
}
