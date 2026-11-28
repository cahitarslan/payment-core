# 7. Reconciliation reports differences, it does not fix them

## Context

The ledger and the bank are two records of the same money, kept by two systems.
Every design decision so far tries to keep them equal. Reconciliation is the
check that finds out when they are not, whatever the reason: a bug, a manual
change in the database, a bank-side error, a message stuck in an error queue.

## Decision

`GET /reconciliation?date=YYYY-MM-DD` answers two independent questions.

**Is the ledger consistent with itself?**

- Total debits equal total credits, per currency.
- Every account's cached balance equals the sum of its ledger lines.

**Does the ledger agree with the bank's statement for that day?**

| Kind | Meaning |
|---|---|
| `missing_in_ledger` | The bank moved money for a reference the ledger does not know. |
| `missing_in_bank` | The ledger completed a payout the statement does not contain. |
| `amount_mismatch` | Both have the transfer, with different amounts or currencies. |
| `not_completed_in_ledger` | The bank moved the money, the payout is still pending or was reversed. |

Payouts are matched to a day by the bank's booking date, stored when the bank
confirms. Matching on the ledger's own timestamp would report false differences
for transfers booked a second before midnight and recorded a second after.

The comparison is a pure function in the domain project
(`Reconciler.Compare`), so each rule has a unit test without a database or HTTP.

The report never changes data.

## Consequences

- A difference needs a person. That is intended: automatic "fixes" to a ledger
  hide the bug that caused the difference.
- The report is computed on request and not stored. A production system would
  run it on a schedule after the bank publishes its statement, keep each run,
  and alert when `clean` is false.
- The ledger checks scan all ledger lines. At real volume they would run
  against a period, from the last verified checkpoint.
