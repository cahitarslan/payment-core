# Error codes

Errors are returned as RFC 9457 problem details. The `code` field is stable and
safe to branch on; `title` is for humans.

| Code | HTTP | Meaning |
|---|---|---|
| `malformed_request` | 400 | Body could not be read as JSON. |
| `idempotency_key_missing` | 400 | The `Idempotency-Key` header is required. |
| `idempotency_key_invalid` | 400 | Key is longer than 128 characters or contains spaces or non-ASCII characters. |
| `account_not_found` | 404 | An account id in the request does not exist. |
| `payment_not_found` | 404 | No payment with this id. |
| `payout_not_found` | 404 | No payout with this id. |
| `account_code_taken` | 409 | Another account already uses this code. |
| `invalid_amount` | 422 | Amount must be a positive integer in minor units. |
| `invalid_currency` | 422 | Currency must be a three-letter ISO 4217 code. |
| `invalid_account_code` | 422 | Account code is empty or longer than 64 characters. |
| `invalid_destination` | 422 | Payout destination must be an IBAN of 15-34 letters and digits. |
| `currency_mismatch` | 422 | Accounts and amount must share one currency. |
| `same_account` | 422 | Payer and payee must differ. |
| `insufficient_funds` | 422 | A payout exceeds the wallet balance, or a refund exceeds what the payee still holds. |
| `payment_not_refundable` | 422 | The payment was declined or is already fully refunded. |
| `refund_exceeds_payment` | 422 | The refund is larger than what is left of the payment. |
| `idempotency_key_reused` | 422 | The key was already used with a different payload. |
| `bank_unavailable` | 503 | Reconciliation could not fetch the bank statement. |

A payment that fails for lack of funds is **not** an error response. It is
created with `status: "declined"` and `declineReason: "insufficient_funds"`,
so the attempt is on record.

A payout the bank refuses is not an error response either. The request was
accepted with `202`; the payout later moves to `status: "failed"` with a
`failureReason`, and the money returns to the wallet.
