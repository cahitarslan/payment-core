using Microsoft.EntityFrameworkCore;
using PaymentCore.Domain.Accounts;
using PaymentCore.Infrastructure.Persistence;

namespace PaymentCore.Api.Common;

/// <summary>
/// Accounts the platform owns, one of each per currency. They are created on
/// first use; ON CONFLICT makes concurrent first uses safe.
/// </summary>
internal static class SystemAccounts
{
    /// <summary>The platform's money at the bank. An asset.</summary>
    public static Task<Guid> EnsureSettlementAsync(
        this PaymentCoreDbContext db, string currency, TimeProvider clock, CancellationToken cancellationToken) =>
        EnsureAsync(db, $"SYSTEM_SETTLEMENT_{currency}", AccountType.Asset, currency, clock, cancellationToken);

    /// <summary>
    /// Money taken out of wallets for payouts the bank has not confirmed yet.
    /// Still a liability: until the bank confirms, the platform owes it to someone.
    /// </summary>
    public static Task<Guid> EnsurePayoutClearingAsync(
        this PaymentCoreDbContext db, string currency, TimeProvider clock, CancellationToken cancellationToken) =>
        EnsureAsync(db, $"SYSTEM_PAYOUT_CLEARING_{currency}", AccountType.Liability, currency, clock, cancellationToken);

    private static async Task<Guid> EnsureAsync(
        PaymentCoreDbContext db,
        string code,
        AccountType type,
        string currency,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO accounts (id, code, type, currency, balance, created_at)
             VALUES ({Guid.CreateVersion7(now)}, {code}, {type.ToString()}, {currency}, 0, {now})
             ON CONFLICT (code) DO NOTHING
             """,
            cancellationToken);

        return await db.Accounts.Where(a => a.Code == code).Select(a => a.Id).SingleAsync(cancellationToken);
    }
}
