# 1. Double-entry ledger with a cached balance

## Context

The system moves money between accounts. The simplest design is one `balance`
column per account that is incremented and decremented. That design cannot
answer "why is this balance what it is?" and a single bug can create or destroy
money without leaving a trace.

## Decision

Every movement is recorded as a journal entry with two lines: a debit on one
account and a credit of the same amount on another. Lines are append-only; the
database rejects `UPDATE` and `DELETE` on ledger tables with a trigger.

Each account also stores its current balance. The balance is a cache of the
lines, updated in the same transaction that inserts them. Reads stay O(1) and
the overdraft check does not need to sum history.

## Consequences

- The sum of all debits equals the sum of all credits at all times. A test
  verifies this after concurrent load, and also recomputes every balance from
  the lines.
- Corrections are made by posting a reversing entry, never by editing history.
- The cache and the lines can only diverge through a bug or manual SQL. The
  append-only trigger and the `balance >= 0` check constraint narrow that risk;
  a periodic verification job is planned with the reconciliation work.
- Amounts are `bigint` minor units (kuruş, cent). Floating point is never used.
