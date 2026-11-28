# 2. Idempotency key stored in the same transaction as the payment

## Context

Networks fail after the server has done the work but before the client sees the
response. The client retries, and without protection the customer is charged
twice.

## Decision

Mutating endpoints require an `Idempotency-Key` header. The key claim, the
business change and the stored response are written in **one** PostgreSQL
transaction:

1. `INSERT ... ON CONFLICT DO NOTHING` into `idempotency_records`.
2. If a row was inserted, run the operation and store the response on that row.
3. If not, the key already exists: return the stored response, or reject the
   request when its payload hash differs from the original.

A concurrent duplicate blocks on the unique index at step 1 until the first
transaction finishes, then takes the replay path.

## Alternatives considered

- **Key in Redis or a separate transaction.** Faster, but there is a window
  where the payment commits and the key does not (or the reverse). Closing that
  window is exactly the problem idempotency exists to solve.
- **Unique constraint on a client-supplied payment id.** Prevents the double
  charge but cannot replay the original response or detect a changed payload.

## Consequences

- A failed or crashed request rolls back its claim, so the retry starts clean.
  Validation errors therefore do not consume the key.
- Responses are stored as text, not `jsonb`, so a replay is byte-for-byte
  identical to the original.
- Records are kept forever for now. A retention job (for example 24-72 hours,
  as most payment APIs document) is future work.
