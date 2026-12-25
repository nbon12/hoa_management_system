# Contract: Settlement Review Queue — Sub-Spec B (FR-B5)

Backend-only operator surface for settlements blocked by an amount mismatch (D-B4/D-B5). **No frontend** in this slice. All responses use the existing `{ code, message }` error shape and are `Cache-Control: no-store` (authenticated financial data). Amounts are echoed as decimals; the block decision itself is exact-minor-unit equality.

**Authorization (D-B6)**: gated by the operator shared secret `X-Scheduler-Secret` (`Jobs:SchedulerSharedSecret`, validated options — same mechanism as `POST /payments/jobs/reconcile`). Not resident-accessible; no role claim exists in the system today. Missing/wrong secret → `401`, checked before the body is validated. A missing or over-long `resolutionNote` from an authorized caller → `422`. Two concurrent closes of one item: one `200`, the rest `409`. The item close and the payment change commit in one transaction.

## GET /api/v1/payments/settlement-review
- **Auth**: operator secret.
- **Query**: `limit` (default 50, max 200), `offset` (default 0), optional `status` (default `open`).
- **Response 200**: `{ items: [{ id, propertyId, transactionId, expectedAmount, providerAmount, currency, status, createdAt }], total, limit, offset }` — paginated per constitution §4.
- **Errors**: `401` (secret).

## POST /api/v1/payments/settlement-review/{id}/resolve
- **Auth**: operator secret.
- **Request**: `{ resolutionNote: string }` (note required; name who acted in the note). *(Amended 2026-12-25: `resolvedByUserId` is no longer accepted, because the shared secret identifies no person, so a supplied id was an unverified claim. The column stays and is null until operators authenticate as users.)*
- **Effect**: sets `Status=resolved`, `ResolvedAt=now`, records `ResolutionNote`. A still-`Pending` held payment closes as `Failed` (`FailureCode=settlement_review_resolved`) with **no** ledger credit; one that already moved on (refunded, failed) keeps its status: the discrepancy was handled outside the ledger, for example refunded at Stripe. *(Amended 2026-12-25: a held payment always reaches an end state.)*
- **Response 200**: the updated item. **404** if not found; **409** if already resolved/dismissed; **401** (secret).

## POST /api/v1/payments/settlement-review/{id}/dismiss
- **Auth**: operator secret.
- **Request**: `{ resolutionNote: string }`.
- **Effect**: sets `Status=dismissed`, `ResolvedAt=now` (mismatch judged benign/expected). The payment must still be `Pending`, or the call returns **409 `PAYMENT_NOT_PENDING`** naming its status and records nothing (resolve it instead). The held payment then **settles normally**: status `Succeeded`, one ledger credit for the server gross amount, and a receipt, exactly once (the same atomic path as a matching settlement).
- **Response 200**: the updated item. **404** / **409** / **401** as above.

## Non-goals
- No automatic credit while an item is open (FR-B5: block, don't guess). Only an operator's dismiss credits it.
- No Angular UI, no resident visibility.
- Resolve never writes to the ledger; dismiss writes only the payment's own settlement credit.
