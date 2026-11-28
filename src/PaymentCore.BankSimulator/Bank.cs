using System.Collections.Concurrent;

namespace PaymentCore.BankSimulator;

public sealed record TransferRequest(Guid Reference, long Amount, string Currency, string Destination);

public sealed record Transfer(string Id, Guid Reference, long Amount, string Currency, string Destination, DateTimeOffset BookedAt)
{
    public DateOnly BookingDate => DateOnly.FromDateTime(BookedAt.UtcDateTime);
}

public enum FaultMode
{
    None,

    /// <summary>The bank answers 503 without doing anything.</summary>
    Unavailable,

    /// <summary>
    /// The bank books the transfer and then fails to answer. The most dangerous
    /// failure for a payment system: the caller cannot tell it from "nothing happened".
    /// </summary>
    BookThenFail,
}

/// <param name="Count">How many calls the fault applies to; null means until it is cleared.</param>
public sealed record FaultRequest(FaultMode Mode, int? Count);

public enum TransferOutcome
{
    Booked,
    AlreadyBooked,
    ReferenceConflict,
    AccountClosed,
}

/// <summary>
/// An in-memory bank. It is deliberately small, but it behaves like a real one
/// where it matters: transfers are idempotent on the caller's reference, some
/// accounts refuse money, and it can be told to fail in specific ways.
/// </summary>
public sealed class Bank(TimeProvider clock)
{
    /// <summary>Destinations ending in this suffix are refused, like a closed account.</summary>
    public const string ClosedAccountSuffix = "0000";

    private readonly ConcurrentDictionary<Guid, Transfer> _transfers = new();
    private readonly Lock _faultLock = new();
    private FaultMode _faultMode;
    private int? _faultsLeft;
    private int _transferCalls;

    /// <summary>How many transfer requests reached the bank, failed ones included.</summary>
    public int TransferCalls => Volatile.Read(ref _transferCalls);

    public (TransferOutcome Outcome, Transfer? Transfer) Book(TransferRequest request)
    {
        if (request.Destination.EndsWith(ClosedAccountSuffix, StringComparison.Ordinal))
        {
            return (TransferOutcome.AccountClosed, null);
        }

        var candidate = new Transfer(
            $"BNK-{Guid.NewGuid():N}", request.Reference, request.Amount, request.Currency, request.Destination, clock.GetUtcNow());

        // GetOrAdd makes concurrent requests with one reference agree on a single transfer.
        var stored = _transfers.GetOrAdd(request.Reference, candidate);
        if (ReferenceEquals(stored, candidate))
        {
            return (TransferOutcome.Booked, stored);
        }

        var samePayload = stored.Amount == request.Amount
            && stored.Currency == request.Currency
            && stored.Destination == request.Destination;
        return samePayload ? (TransferOutcome.AlreadyBooked, stored) : (TransferOutcome.ReferenceConflict, null);
    }

    public IReadOnlyList<Transfer> Statement(DateOnly date) =>
        [.. _transfers.Values.Where(t => t.BookingDate == date).OrderBy(t => t.BookedAt)];

    public void SetFault(FaultRequest fault)
    {
        lock (_faultLock)
        {
            _faultMode = fault.Mode;
            _faultsLeft = fault.Count;
        }
    }

    /// <summary>Returns the fault to apply to the current call and counts it down.</summary>
    public FaultMode NextFault()
    {
        Interlocked.Increment(ref _transferCalls);

        lock (_faultLock)
        {
            if (_faultMode == FaultMode.None)
            {
                return FaultMode.None;
            }

            var mode = _faultMode;
            if (_faultsLeft is { } left)
            {
                _faultsLeft = left - 1;
                if (left <= 1)
                {
                    _faultMode = FaultMode.None;
                    _faultsLeft = null;
                }
            }

            return mode;
        }
    }

    /// <summary>
    /// Test hook: puts a transfer on the statement that the platform never asked
    /// for, or with a different amount than it asked for.
    /// </summary>
    public Transfer Inject(Guid reference, long amount, string currency)
    {
        var transfer = new Transfer($"BNK-{Guid.NewGuid():N}", reference, amount, currency, "INJECTED", clock.GetUtcNow());
        _transfers[reference] = transfer;
        return transfer;
    }

    /// <summary>Test hook: makes the bank forget a transfer it booked.</summary>
    public bool Forget(Guid reference) => _transfers.TryRemove(reference, out _);
}
