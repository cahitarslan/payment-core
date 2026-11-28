namespace PaymentCore.Infrastructure.Idempotency;

/// <summary>
/// Remembers the outcome of a request so that a retry with the same key
/// returns the original response instead of executing the operation again.
/// </summary>
public sealed class IdempotencyRecord
{
    public string Scope { get; private set; } = null!;
    public string Key { get; private set; } = null!;

    /// <summary>SHA-256 of the request payload, to detect a key reused for a different request.</summary>
    public string RequestHash { get; private set; } = null!;

    public int? StatusCode { get; private set; }
    public string? ResponseBody { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private IdempotencyRecord()
    {
    }
}
