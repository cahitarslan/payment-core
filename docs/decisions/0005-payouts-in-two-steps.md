# 5. Payouts reserve first, call the bank afterwards

## Context

A payout sends money from a wallet to a bank account through the bank's HTTP
API. Two obvious designs are both wrong:

- **Call the bank inside the database transaction.** Row locks are held for as
  long as the bank takes to answer. If the process dies after the bank moved
  the money but before the commit, the ledger never learns about it.
- **Commit first, then call the bank in the same request.** If the process dies
  between the two, the wallet is debited and no one ever calls the bank.

## Decision

A payout is a small state machine backed by ledger entries:

| Step | Debit | Credit | Payout status |
|---|---|---|---|
| Request | Wallet | Payout clearing | `pending` |
| Bank confirms | Payout clearing | Settlement (bank) account | `completed` |
| Bank refuses | Payout clearing | Wallet | `failed` |

The request commits the reservation and an outbox message in one transaction
and returns `202 Accepted`. A consumer picks the message up, calls the bank
with no transaction open, then records the answer in a second transaction.

Three properties make every failure in between safe:

1. The bank is given the payout id as the transfer reference and deduplicates
   on it. A retry after a lost response returns the original transfer.
2. The result is recorded only if the payout is still `pending`, checked under
   a row lock. A message delivered twice settles the payout once.
3. If the bank's answer is unknown (timeout, 5xx, circuit open), nothing is
   recorded. The money stays in the clearing account, where the wallet owner
   cannot spend it and the ledger still accounts for it.

## Consequences

- The caller gets `202` and must poll `GET /payouts/{id}` or consume an event.
  That is how bank transfers work in practice.
- The clearing and settlement accounts are touched by every payout, so their
  row locks serialize the short "record the answer" transactions. Fine at this
  scale. A high-volume system would shard them or post to them in batches.
- A payout whose message exhausted its retries stays `pending` until someone
  moves the message back from the error queue. Reprocessing is safe because of
  properties 1 and 2. The reconciliation report lists pending payouts.
