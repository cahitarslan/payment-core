using Microsoft.EntityFrameworkCore;
using PaymentCore.Domain;
using PaymentCore.Domain.Accounts;
using PaymentCore.Infrastructure.Persistence;

namespace PaymentCore.Api.Common;

internal static class LedgerLocks
{
    /// <summary>
    /// Loads the given accounts with row locks (SELECT ... FOR UPDATE) held until
    /// the surrounding transaction ends. Rows are always locked in id order, so
    /// two transfers touching the same pair of accounts in opposite directions
    /// cannot deadlock each other.
    /// </summary>
    public static async Task<IReadOnlyDictionary<Guid, Account>> LockAccountsAsync(
        this PaymentCoreDbContext db,
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken)
    {
        var ids = accountIds.Distinct().ToArray();
        var accounts = await db.Accounts
            .FromSql($"SELECT * FROM accounts WHERE id = ANY({ids}) ORDER BY id FOR UPDATE")
            .ToListAsync(cancellationToken);

        if (accounts.Count != ids.Length)
        {
            var missing = ids.Except(accounts.Select(a => a.Id)).First();
            throw new DomainException(ErrorCodes.AccountNotFound, $"Account {missing} was not found.");
        }

        return accounts.ToDictionary(a => a.Id);
    }
}
