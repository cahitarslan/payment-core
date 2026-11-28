# 3. Row locks in a fixed order instead of optimistic concurrency

## Context

Two payments from the same wallet can run at the same moment. Both read a
balance of 100, both decide that 100 is enough, and the wallet ends at -100.

## Decision

A transfer loads the accounts it touches with `SELECT ... FOR UPDATE`, ordered
by account id. The second transaction waits for the first, then sees the
updated balance.

Locking in id order means two transfers between the same pair of wallets in
opposite directions always request locks in the same sequence, so they cannot
deadlock.

## Alternatives considered

- **Optimistic concurrency (row version, retry on conflict).** Better when
  conflicts are rare. A busy merchant wallet is credited by many payments at
  once, so conflicts are the normal case and retries would waste work.
- **Serializable isolation.** Correct, but turns contention into serialization
  failures that the application must retry, with the same drawback.
- **Single atomic `UPDATE ... WHERE balance >= amount`.** Fast for one account,
  but the ledger lines and the second account must still be written
  consistently in the same transaction.

## Consequences

- Throughput on one hot account is bounded by how quickly a transaction
  commits. That is acceptable here; sharding hot accounts is out of scope.
- A `CHECK` constraint on the table still rejects a negative wallet balance if
  application code ever skips the lock.
