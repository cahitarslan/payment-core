using System.Net;
using System.Net.Http.Json;
using PaymentCore.Domain;
using PaymentCore.Domain.Reconciliation;

namespace PaymentCore.Api.Bank;

/// <summary>The bank's definite answer to a transfer. "No answer" is an exception, not a result.</summary>
internal sealed record BankTransferResult(bool Accepted, string? TransferId, DateOnly? BookingDate, string? DeclineCode);

/// <summary>
/// Talks to the bank over HTTP. Retries, timeouts and the circuit breaker are
/// configured on the HttpClient (see BankSetup), not written here.
///
/// A transfer carries the payout id as its reference and the bank treats the
/// reference as an idempotency key. That is what makes retrying a POST safe:
/// if an attempt timed out after the bank had already moved the money, the
/// next attempt gets the original transfer back instead of sending it twice.
/// </summary>
internal sealed class BankClient(HttpClient http)
{
    public async Task<BankTransferResult> TransferAsync(
        Guid reference,
        Money amount,
        string destination,
        CancellationToken cancellationToken)
    {
        using var response = await http.PostAsJsonAsync(
            "/transfers",
            new { reference, amount = amount.MinorUnits, currency = amount.Currency, destination },
            cancellationToken);

        if (response.StatusCode == HttpStatusCode.UnprocessableEntity)
        {
            var problem = await response.Content.ReadFromJsonAsync<BankProblem>(cancellationToken);
            return new BankTransferResult(false, null, null, problem?.Code ?? "declined");
        }

        // Anything else that is not a success (5xx after retries, 409 reference
        // conflict) is "we do not know": throw, change nothing, try again later.
        response.EnsureSuccessStatusCode();

        var transfer = await response.Content.ReadFromJsonAsync<BankTransfer>(cancellationToken)
            ?? throw new HttpRequestException("The bank returned an empty transfer.");
        return new BankTransferResult(true, transfer.Id, transfer.BookingDate, null);
    }

    public async Task<IReadOnlyList<BankStatementLine>> GetStatementAsync(DateOnly date, CancellationToken cancellationToken)
    {
        var statement = await http.GetFromJsonAsync<BankStatement>($"/statement?date={date:yyyy-MM-dd}", cancellationToken)
            ?? throw new HttpRequestException("The bank returned an empty statement.");
        return [.. statement.Transfers.Select(t => new BankStatementLine(t.Id, t.Reference, t.Amount, t.Currency))];
    }

    private sealed record BankProblem(string? Code);

    private sealed record BankTransfer(string Id, Guid Reference, long Amount, string Currency, DateOnly BookingDate);

    private sealed record BankStatement(IReadOnlyList<BankTransfer> Transfers);
}
