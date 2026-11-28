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
| `account_code_taken` | 409 | Another account already uses this code. |
| `invalid_amount` | 422 | Amount must be a positive integer in minor units. |
| `invalid_currency` | 422 | Currency must be a three-letter ISO 4217 code. |
| `invalid_account_code` | 422 | Account code is empty or longer than 64 characters. |
| `currency_mismatch` | 422 | Accounts and amount must share one currency. |
| `same_account` | 422 | Payer and payee must differ. |
| `idempotency_key_reused` | 422 | The key was already used with a different payload. |

A payment that fails for lack of funds is **not** an error response. It is
created with `status: "declined"` and `declineReason: "insufficient_funds"`,
so the attempt is on record.
