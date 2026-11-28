# Payment Core

**English** | [Türkçe](README.tr.md)

A small payment core that plays by real rules, built with .NET 10 and PostgreSQL. Its purpose is to solve, and prove, the four hardest problems of a system that holds money, in a codebase small enough to read in one sitting:

1. **Money must not appear or vanish.** Every movement is written to a double-entry ledger.
2. **A payment must not be charged twice.** If a request is retried after a network failure, the original response is returned.
3. **Concurrent requests must not overdraw a balance.** Row locks and database constraints guarantee it.
4. **A bank that fails must not lose or duplicate money.** Payouts reserve first, call the bank outside the transaction and are safe to retry.

This is a simulation. It does not process real card data, talks only to its own bank simulator and is not in PCI DSS scope.

Background: [Where payment systems lose money: 9 failure modes, measured](https://cahitarslan.com/en/blog/where-payment-systems-lose-money/) shows, with numbers, what happens when these protections are missing. The experiments behind that post live in [payment-failure-lab](https://github.com/cahitarslan/payment-failure-lab); this repository puts the fixes together in one working system.

## Live demo

![The demo page after sending the same payment 20 times: money moved once](docs/images/demo.png)

Run the API and open `http://localhost:5253/demo/`. The page sends 20 real requests at once to the API behind it, first with one idempotency key and then with 20 different ones, and shows how many times the money actually moved. Every number on it comes from the HTTP responses.

## Status

| Part | Status |
|---|---|
| Double-entry ledger, append-only records | Done |
| Open wallet, deposit, payment | Done |
| Idempotency (`Idempotency-Key`) | Done |
| Concurrency safety and tests | Done |
| Refunds (full and partial) | Done |
| Payouts through a bank simulator, retries, circuit breaker | Done |
| Outbox and RabbitMQ (MassTransit) | Done |
| End-of-day reconciliation | Done |
| Traces and metrics with OpenTelemetry | Done |
| Interactive demo page | Done |

## How it works

### Ledger

There are two kinds of accounts. Wallets are **liability** accounts: they show money the platform owes to the wallet owner. The platform's own money at the bank sits in an **asset** account.

| Operation | Debit | Credit |
|---|---|---|
| Deposit | Platform bank account | Customer wallet |
| Payment | Payer wallet | Payee wallet |
| Refund | Payee wallet | Payer wallet |
| Payout requested | Wallet | Payout clearing |
| Payout confirmed by the bank | Payout clearing | Platform bank account |
| Payout refused by the bank | Payout clearing | Wallet |

In every entry, total debits equal total credits. Ledger rows are append-only. A database trigger rejects any update or delete. A correction is made by posting a reversing entry, which is exactly what a refund is.

Amounts are stored as integers in minor units (`1050` = 10.50). Floating point is never used.

### Idempotency

Every request that moves money requires an `Idempotency-Key` header. The key claim, the money movement and the stored response are written in **a single database transaction**:

- A retry with the same key receives the stored response, byte for byte, with an `Idempotent-Replayed: true` header.
- The same key with a different payload is rejected with `422 idempotency_key_reused`.
- Of two concurrent duplicates, the second waits for the first to finish and then receives its response.
- If the first request fails or the server crashes, the key is rolled back with everything else. The retry starts clean.

### Concurrency

A payment locks the accounts it touches with `SELECT ... FOR UPDATE`, always in account id order. Because the order is fixed, two opposite payments cannot deadlock. As a second line of defence, a `CHECK` constraint stops a wallet balance from going negative at the database level.

### Refunds

`POST /payments/{id}/refunds` returns part or all of a captured payment. Omit `amount` to refund whatever is left. Refunds of one payment queue on the same account locks, and the payment row is read only after the locks are held, so concurrent refunds can never add up to more than was paid. A `CHECK` constraint enforces the same rule in the database.

### Payouts and the bank

A payout sends money to a bank account, and the bank is the one part of the system that can fail in ways the database cannot roll back. So a payout never calls the bank inside a transaction:

1. `POST /accounts/{id}/payouts` moves the money from the wallet to a clearing account, writes a message to the outbox in the same transaction, and returns `202 Accepted`.
2. A background dispatcher publishes the message to RabbitMQ. A consumer calls the bank with the payout id as the transfer reference.
3. The bank's answer is recorded in a second transaction: the money leaves the platform, or goes back to the wallet.

The bank call goes through a retry policy with exponential backoff and jitter, per-attempt and total timeouts, and a circuit breaker. Retrying a transfer is safe because the bank treats the reference as an idempotency key. The worst case, where the bank moves the money and then fails to answer, has its own test.

The bank is a small simulator in this repository (`src/PaymentCore.BankSimulator`). It can be told to fail:

```bash
# Book the next transfer, then answer 500
curl -X POST localhost:5254/admin/faults -H "Content-Type: application/json" \
  -d '{"mode":"book_then_fail","count":1}'
```

Destinations ending in `0000` are refused, like a closed account.

### Reconciliation

`GET /reconciliation?date=2026-11-28` checks that the ledger is consistent with itself (debits equal credits, every balance equals the sum of its lines) and that it agrees with the bank's statement for the day. Differences are reported by kind: `missing_in_ledger`, `missing_in_bank`, `amount_mismatch`, `not_completed_in_ledger`. The report never changes data.

### Observability

The service emits OpenTelemetry traces and metrics for HTTP, SQL, the bank client, messaging, and its own counters (`paymentcore.payments`, `paymentcore.refunds`, `paymentcore.payouts`, `paymentcore.idempotency.replays`, `paymentcore.outbox.published`, `paymentcore.reconciliation.discrepancies`). The trace context is stored with each outbox row, so one trace covers the HTTP request, the publish, the consumer and the bank call.

Nothing is exported unless `OTEL_EXPORTER_OTLP_ENDPOINT` is set. To look at traces locally:

```bash
docker compose --profile observability up -d
OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317 dotnet run --project src/PaymentCore.Api
# open http://localhost:18888
```

The reasoning behind each decision, with the alternatives considered: [docs/decisions](docs/decisions).

## Running

Requirements: .NET 10 SDK and Docker.

```bash
docker compose up -d                                  # PostgreSQL and RabbitMQ
dotnet run --project src/PaymentCore.BankSimulator    # the bank, on :5254
dotnet run --project src/PaymentCore.Api -- --Database:MigrateOnStartup=true
```

The API listens on `http://localhost:5253`. To run without RabbitMQ, add `--Messaging:Transport=InMemory`.

```bash
# Open two wallets
curl -X POST localhost:5253/accounts -H "Content-Type: application/json" \
  -d '{"code":"alice","currency":"TRY"}'
curl -X POST localhost:5253/accounts -H "Content-Type: application/json" \
  -d '{"code":"shop","currency":"TRY"}'

# Deposit 100.00 TRY into Alice's wallet
curl -X POST localhost:5253/accounts/{aliceId}/deposits \
  -H "Content-Type: application/json" -H "Idempotency-Key: deposit-1" \
  -d '{"amount":10000,"currency":"TRY"}'

# Pay 25.00 TRY. Running the same command again does not charge twice.
curl -i -X POST localhost:5253/payments \
  -H "Content-Type: application/json" -H "Idempotency-Key: order-42" \
  -d '{"payerAccountId":"{aliceId}","payeeAccountId":"{shopId}","amount":2500,"currency":"TRY","description":"order 42"}'
```

```bash
# Refund 10.00 TRY of that payment
curl -X POST localhost:5253/payments/{paymentId}/refunds \
  -H "Content-Type: application/json" -H "Idempotency-Key: refund-1" \
  -d '{"amount":1000,"reason":"damaged item"}'

# Pay 15.00 TRY out to a bank account, then watch it complete
curl -X POST localhost:5253/accounts/{shopId}/payouts \
  -H "Content-Type: application/json" -H "Idempotency-Key: payout-1" \
  -d '{"amount":1500,"currency":"TRY","destination":"TR330006100519786457841326"}'
curl localhost:5253/payouts/{payoutId}

# End-of-day check
curl "localhost:5253/reconciliation"
```

A payment without sufficient funds is not an error. It is recorded with `status: "declined"`, so the attempt leaves a trace. All error codes: [docs/errors.md](docs/errors.md).

## Tests

```bash
dotnet test
```

Integration tests run against real PostgreSQL. Locking and idempotency are database behaviours, so an in-memory fake would prove nothing. The bank simulator is hosted in memory and called through the real HTTP pipeline, retries and circuit breaker included. Messages travel over MassTransit's in-memory transport, so the tests need no broker. By default the tests start a throwaway PostgreSQL in Docker. To use an existing server instead:

```bash
PAYMENTCORE_TEST_POSTGRES="Host=localhost;Username=postgres;Password=postgres" dotnet test
```

Tests worth reading first:

| Test | What it proves |
|---|---|
| 20 concurrent requests with one key | Money moves exactly once and all 20 responses are identical |
| 30 concurrent payments of 100 against a balance of 1,000 | Exactly 10 are captured, 20 are declined, the balance ends at 0 |
| 40 opposite payments between two wallets | No deadlock, total money unchanged |
| 100 random concurrent payments across 5 wallets | Debits equal credits, and every balance matches the one recomputed from the ledger |
| Updating and deleting a ledger row | The database refuses |
| 10 concurrent refunds of 300 against a payment of 1,000 | Exactly 3 succeed, 900 is returned, never more |
| Bank books the transfer, then answers 500 | The retry gets the same transfer back; the bank holds exactly one |
| Bank down for two calls | The customer never notices; the payout completes |
| Bank down for good | The circuit opens, calls stop, the money stays reserved and accounted for |
| The same payout message delivered twice | The payout is settled once |
| A failed request | Leaves no outbox message; a replayed request leaves exactly one |
| A balance edited by hand in the database | Reconciliation names the account and both numbers |

## Project layout

```
src/
  PaymentCore.Domain          Business rules. No EF Core or ASP.NET dependency.
  PaymentCore.Infrastructure  EF Core, migrations, idempotency, outbox, telemetry.
  PaymentCore.Api             Minimal API endpoints, use cases, bank client, demo page.
  PaymentCore.BankSimulator   A stand-in bank with fault injection.
tests/
  PaymentCore.UnitTests         Domain rules.
  PaymentCore.IntegrationTests  End-to-end and concurrency tests on real PostgreSQL.
docs/
  decisions/                  Architecture decision records.
```

## License

[MIT](LICENSE)
