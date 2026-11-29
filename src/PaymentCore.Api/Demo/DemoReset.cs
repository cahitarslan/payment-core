using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PaymentCore.Infrastructure.Persistence;

namespace PaymentCore.Api.Demo;

/// <summary>
/// Wipes the public demo's data once a day, and earlier if the ledger grows
/// past a size cap, so strangers' test payments never pile up.
/// </summary>
internal sealed partial class DemoReset(
    IServiceScopeFactory scopes,
    IOptions<PublicDemoOptions> options,
    TimeProvider clock,
    ILogger<DemoReset> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        var nextReset = NextReset(clock.GetUtcNow(), settings.ResetAtUtc);
        using var timer = new PeriodicTimer(settings.SizeCheckInterval, clock);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<PaymentCoreDbContext>();
                var now = clock.GetUtcNow();

                if (now >= nextReset)
                {
                    await WipeAsync(db, stoppingToken);
                    LogWiped(logger, "scheduled");
                    nextReset = NextReset(now, settings.ResetAtUtc);
                }
                else if (await db.JournalEntries.CountAsync(stoppingToken) > settings.MaxJournalEntries)
                {
                    await WipeAsync(db, stoppingToken);
                    LogWiped(logger, "size cap");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The next tick tries again; a failed wipe must not stop the API.
                LogFailed(logger, ex);
            }
        }
    }

    /// <summary>
    /// Empties every table except the migration history in one statement, so
    /// a visitor sees either the old data or none, never half of it. TRUNCATE
    /// does not fire the ledger's row-level append-only triggers: throwing the
    /// whole demo ledger away is a different act from editing an entry in it.
    /// System accounts are recreated on first use.
    /// </summary>
    public static Task WipeAsync(PaymentCoreDbContext db, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync(
            """
            DO $$
            DECLARE tables text;
            BEGIN
                SELECT string_agg(format('%I.%I', schemaname, tablename), ', ')
                  INTO tables
                  FROM pg_tables
                 WHERE schemaname = current_schema() AND tablename <> '__EFMigrationsHistory';
                IF tables IS NOT NULL THEN
                    EXECUTE 'TRUNCATE ' || tables || ' CASCADE';
                END IF;
            END $$;
            """,
            cancellationToken);

    /// <summary>The first moment at <paramref name="at"/> (UTC) strictly after <paramref name="now"/>.</summary>
    public static DateTimeOffset NextReset(DateTimeOffset now, TimeOnly at)
    {
        var today = new DateTimeOffset(DateOnly.FromDateTime(now.UtcDateTime).ToDateTime(at), TimeSpan.Zero);
        return today > now ? today : today.AddDays(1);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Public demo data wiped ({Reason})")]
    private static partial void LogWiped(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Public demo data could not be wiped")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
