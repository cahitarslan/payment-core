# Payment Core

**English** | [Türkçe](README.tr.md)

A small payment core that plays by real rules, built with .NET 10 and PostgreSQL. Its purpose is to solve, and prove, the three hardest problems of a system that holds money, in a codebase small enough to read in one sitting:

1. **Money must not appear or vanish.** Every movement is written to a double-entry ledger.
2. **A payment must not be charged twice.** If a request is retried after a network failure, the original response is returned.
3. **Concurrent requests must not overdraw a balance.** Row locks and database constraints guarantee it.

This is a simulation. It does not process real card data, does not connect to a real bank and is not in PCI DSS scope.

Background: [Where payment systems lose money: 9 failure modes, measured](https://cahitarslan.com/en/blog/where-payment-systems-lose-money/) shows, with numbers, what happens when these protections are missing. The experiments behind that post live in [payment-failure-lab](https://github.com/cahitarslan/payment-failure-lab); this repository puts the fixes together in one working system.

## Status

| Part | Status |
|---|---|
| Double-entry ledger, append-only records | Done |
| Open wallet, deposit, payment | Done |
| Idempotency (`Idempotency-Key`) | Done |
| Concurrency safety and tests | Done |
| Refunds (full and partial) | Planned |
| Outbox and RabbitMQ (MassTransit) | Planned |
| Bank simulator, retries, circuit breaker | Planned |
| End-of-day reconciliation | Planned |
| Observability with OpenTelemetry | Planned |

## How it works

### Ledger

There are two kinds of accounts. Wallets are **liability** accounts: they show money the platform owes to the wallet owner. The platform's own money at the bank sits in an **asset** account.

| Operation | Debit | Credit |
|---|---|---|
| Deposit | Platform bank account | Customer wallet |
| Payment | Payer wallet | Payee wallet |

In every entry, total debits equal total credits. Ledger rows are append-only. A database trigger rejects any update or delete. A correction is made by posting a reversing entry.

Amounts are stored as integers in minor units (`1050` = 10.50). Floating point is never used.

### Idempotency

`POST /payments` and deposits require an `Idempotency-Key` header. The key claim, the money movement and the stored response are written in **a single database transaction**:

- A retry with the same key receives the stored response, byte for byte, with an `Idempotent-Replayed: true` header.
- The same key with a different payload is rejected with `422 idempotency_key_reused`.
- Of two concurrent duplicates, the second waits for the first to finish and then receives its response.
- If the first request fails or the server crashes, the key is rolled back with everything else. The retry starts clean.

### Concurrency

A payment locks the accounts it touches with `SELECT ... FOR UPDATE`, always in account id order. Because the order is fixed, two opposite payments cannot deadlock. As a second line of defence, a `CHECK` constraint stops a wallet balance from going negative at the database level.

The reasoning behind each decision, with the alternatives considered: [docs/decisions](docs/decisions).

## Running

Requirements: .NET 10 SDK and Docker.

```bash
docker compose up -d
dotnet run --project src/PaymentCore.Api -- --Database:MigrateOnStartup=true
```

The API listens on `http://localhost:5253`.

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

A payment without sufficient funds is not an error. It is recorded with `status: "declined"`, so the attempt leaves a trace. All error codes: [docs/errors.md](docs/errors.md).

## Tests

```bash
dotnet test
```

Integration tests run against real PostgreSQL. Locking and idempotency are database behaviours, so an in-memory fake would prove nothing. By default the tests start a throwaway PostgreSQL in Docker. To use an existing server instead:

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

## Project layout

```
src/
  PaymentCore.Domain          Business rules. No EF Core or ASP.NET dependency.
  PaymentCore.Infrastructure  EF Core, migrations, idempotency.
  PaymentCore.Api             Minimal API endpoints and use cases.
tests/
  PaymentCore.UnitTests         Domain rules.
  PaymentCore.IntegrationTests  End-to-end and concurrency tests on real PostgreSQL.
docs/
  decisions/                  Architecture decision records.
```

## License

[MIT](LICENSE)
