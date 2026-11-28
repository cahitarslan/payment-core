using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PaymentCore.Domain;
using PaymentCore.Infrastructure.Observability;
using PaymentCore.Infrastructure.Persistence;

namespace PaymentCore.Infrastructure.Idempotency;

/// <summary>The stored outcome of an idempotent operation.</summary>
public sealed record IdempotentResponse(int StatusCode, string Body, bool Replayed);

/// <summary>
/// Runs an operation at most once per (scope, key).
///
/// The key claim, the business change and the stored response are committed in
/// a single database transaction. That gives three guarantees:
///   1. A retry after success replays the stored response and changes nothing.
///   2. A concurrent duplicate blocks on the unique key until the first request
///      finishes, then replays its response.
///   3. If the first request fails or the process crashes, the claim is rolled
///      back with everything else, so a retry runs the operation from scratch.
/// </summary>
public sealed partial class IdempotentExecutor(
    PaymentCoreDbContext db,
    TimeProvider clock,
    ILogger<IdempotentExecutor> logger)
{
    public const string HeaderName = "Idempotency-Key";
    public const int MaxKeyLength = 128;

    private static readonly JsonSerializerOptions HashOptions = new(JsonSerializerDefaults.Web);

    public async Task<IdempotentResponse> ExecuteAsync<TRequest>(
        string scope,
        string? key,
        TRequest request,
        Func<CancellationToken, Task<(int StatusCode, string Body)>> operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var validKey = ValidateKey(key);
        var requestHash = Hash(request);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // ON CONFLICT DO NOTHING waits for a concurrent transaction holding the
        // same key to commit or roll back before deciding, which is exactly the
        // serialization point we need.
        var claimed = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO idempotency_records (scope, key, request_hash, created_at)
             VALUES ({scope}, {validKey}, {requestHash}, {clock.GetUtcNow()})
             ON CONFLICT (scope, key) DO NOTHING
             """,
            cancellationToken);

        if (claimed == 0)
        {
            var existing = await db.IdempotencyRecords
                .AsNoTracking()
                .SingleAsync(r => r.Scope == scope && r.Key == validKey, cancellationToken);

            if (existing.RequestHash != requestHash)
            {
                throw new DomainException(
                    ErrorCodes.IdempotencyKeyReused,
                    "This Idempotency-Key was already used with a different request.");
            }

            LogReplay(logger, scope);
            Telemetry.IdempotentReplays.Add(1, Telemetry.Tag("scope", scope));
            return new IdempotentResponse(existing.StatusCode!.Value, existing.ResponseBody!, Replayed: true);
        }

        var (statusCode, body) = await operation(cancellationToken);

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             UPDATE idempotency_records
             SET status_code = {statusCode}, response_body = {body}
             WHERE scope = {scope} AND key = {validKey}
             """,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new IdempotentResponse(statusCode, body, Replayed: false);
    }

    private static string ValidateKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new DomainException(
                ErrorCodes.IdempotencyKeyMissing,
                $"The {HeaderName} header is required for this operation.");
        }

        if (key.Length > MaxKeyLength || key.Any(c => c is < '!' or > '~'))
        {
            throw new DomainException(
                ErrorCodes.IdempotencyKeyInvalid,
                $"{HeaderName} must be 1-{MaxKeyLength} printable ASCII characters without spaces.");
        }

        return key;
    }

    private static string Hash<TRequest>(TRequest request)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(request, HashOptions);
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Replayed stored response for idempotent {Scope} request")]
    private static partial void LogReplay(ILogger logger, string scope);
}
