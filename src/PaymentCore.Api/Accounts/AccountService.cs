using Microsoft.EntityFrameworkCore;
using Npgsql;
using PaymentCore.Api.Common;
using PaymentCore.Domain;
using PaymentCore.Domain.Accounts;
using PaymentCore.Domain.Ledger;
using PaymentCore.Infrastructure.Idempotency;
using PaymentCore.Infrastructure.Persistence;

namespace PaymentCore.Api.Accounts;

internal sealed class AccountService(PaymentCoreDbContext db, IdempotentExecutor idempotency, TimeProvider clock)
{
    private const string DepositScope = "deposits";

    /// <summary>Opens a wallet: a liability account holding money the platform owes its owner.</summary>
    public async Task<AccountResponse> OpenWalletAsync(OpenAccountRequest request, CancellationToken cancellationToken)
    {
        var account = Account.Open(request.Code, AccountType.Liability, request.Currency, clock.GetUtcNow());
        db.Accounts.Add(account);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new DomainException(ErrorCodes.AccountCodeTaken, $"Account code '{account.Code}' is already in use.");
        }

        return AccountResponse.From(account);
    }

    public async Task<AccountResponse> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, cancellationToken)
            ?? throw new DomainException(ErrorCodes.AccountNotFound, $"Account {id} was not found.");
        return AccountResponse.From(account);
    }

    /// <summary>
    /// Records money arriving from outside (a bank transfer in a real system):
    /// debit the platform's settlement account, credit the wallet.
    /// </summary>
    public Task<IdempotentResponse> DepositAsync(
        Guid accountId,
        DepositRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var amount = Money.Positive(request.Amount, request.Currency);

        return idempotency.ExecuteAsync(
            DepositScope,
            idempotencyKey,
            new { accountId, request.Amount, amount.Currency },
            async ct =>
            {
                var settlementId = await db.EnsureSettlementAsync(amount.Currency, clock, ct);
                var accounts = await db.LockAccountsAsync([settlementId, accountId], ct);
                var wallet = accounts[accountId];

                var entry = JournalEntry.PostTransfer(
                    JournalEntryKind.Deposit,
                    referenceId: wallet.Id,
                    debit: accounts[settlementId],
                    credit: wallet,
                    amount,
                    clock.GetUtcNow());

                db.JournalEntries.Add(entry);
                await db.SaveChangesAsync(ct);
                return (StatusCodes.Status200OK, ApiJson.Serialize(AccountResponse.From(wallet)));
            },
            cancellationToken);
    }
}
