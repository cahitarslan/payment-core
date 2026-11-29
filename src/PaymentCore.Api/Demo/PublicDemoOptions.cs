namespace PaymentCore.Api.Demo;

/// <summary>
/// Settings for running the API as a public, anonymous demo. Off by default:
/// a real deployment sits behind authentication and needs none of this.
/// </summary>
public sealed class PublicDemoOptions
{
    public const string Section = "PublicDemo";

    public bool Enabled { get; set; }

    /// <summary>
    /// Header that carries the visitor's address when a reverse proxy sits in
    /// front (X-Forwarded-For behind Traefik, CF-Connecting-IP behind Cloudflare).
    /// Empty means the TCP peer address. Trust it only if the API cannot be
    /// reached without the proxy, because anyone can send this header.
    /// </summary>
    public string ClientIpHeader { get; set; } = "";

    /// <summary>Requests one visitor may make in a burst. One demo run is up to 55.</summary>
    public int PerClientBurst { get; set; } = 160;

    /// <summary>Sustained requests per minute for one visitor once the burst is spent.</summary>
    public int PerClientPerMinute { get; set; } = 120;

    /// <summary>Wallets one visitor may open per hour. Each demo run opens two.</summary>
    public int WalletsPerClientPerHour { get; set; } = 80;

    /// <summary>Requests served at the same time across all visitors; the rest wait in a short queue.</summary>
    public int MaxConcurrentRequests { get; set; } = 48;

    public int ConcurrentQueueLimit { get; set; } = 256;

    /// <summary>Largest deposit or payment in minor units (1,000,000 = 10,000.00).</summary>
    public long MaxAmount { get; set; } = 1_000_000;

    /// <summary>Largest request body in bytes. Every demo request is well under 1 KB.</summary>
    public long MaxRequestBodySize { get; set; } = 16 * 1024;

    /// <summary>When all demo data is wiped every day, in UTC. 01:00 UTC is 04:00 in Istanbul.</summary>
    public TimeOnly ResetAtUtc { get; set; } = new(1, 0);

    /// <summary>Wipe early when the ledger grows past this many journal entries.</summary>
    public int MaxJournalEntries { get; set; } = 200_000;

    /// <summary>How often the size of the ledger is checked against <see cref="MaxJournalEntries"/>.</summary>
    public TimeSpan SizeCheckInterval { get; set; } = TimeSpan.FromMinutes(5);
}
