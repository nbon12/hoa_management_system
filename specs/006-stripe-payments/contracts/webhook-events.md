# Stripe Webhook Event Contracts

**Feature**: 006-stripe-payments | **Date**: 2026-06-06

This document describes how each Stripe event type is handled by `POST /payments/webhooks/stripe`.

---

## Event Handling Matrix

| Stripe Event Type | HOA Action | Alert Triggered? |
|------------------|-----------|-----------------|
| `payment_intent.succeeded` | → `Succeeded`; if was `Pending` (ACH), write deferred `LedgerEntry`, or hold the payment for review if the amount received differs (018 FR-B5); capture settlement refs (balance txn, processor fee, payout) (FR-037); issue receipt (FR-007f) | No |
| `payment_intent.payment_failed` | → `Failed`; store `FailureCode`/`FailureMessage` | Yes, if `IsRecurring` AND opted in |
| `charge.refunded` | Set `CumulativeRefundedAmount` from `charge.amount_refunded`; write compensating `Refund` ledger entry for the principal part of the delta (FR-004d); status `PartiallyRefunded` (< total) or `Refunded` (== total) (FR-014a/b) | No |
| `charge.dispute.created` | → `Disputed`; write compensating `Chargeback` reversal (FR-014a) | No |
| `charge.dispute.closed` | won → re-reverse, back to `Succeeded`; lost → `DisputeLost` (reversal stands) + optional NSF fee (FR-014d/e) | No |
| ACH return after settlement *(see §ACH-return)* | → `Returned` (store `ReturnCode`); compensating `Reversal` entry; optional NSF fee (FR-014c/e) | Yes, if `IsRecurring` AND opted in |
| *(all other types)* | Log at `Information`: `"Unhandled Stripe event {type} {id}"` | No |

> All money movements above use **compensating, append-only** ledger entries (FR-007d/e) — the
> original ledger row is never mutated; the running balance recomputes by `Sequence`.

---

## Durable Intake & Idempotency Contract  *(updated — FR-032/FR-030/FR-017)*

Processing order on every webhook POST:

1. **Verify signature** via `EventUtility.ConstructEvent` with timestamp tolerance (rejects
   replayed/stale events, FR-030). On failure → `400`, **no data mutation**.
2. **Durable capture**: upsert `WebhookEventInbox` by `StripeEventId` (unique). If it already
   exists and is `Processed` → ack `200` immediately (duplicate); a `Received` row is processed again. Otherwise insert with status `Received` and the
   payload cut down to the fields processing reads (FR-032a); the signature is checked against the raw body. **Ack `200` after capture** — before heavy processing — so no verified
   event is lost if the instance is reaped (Cloud Run scale-to-zero).
3. **Process** (after ack, or in the same handler then mark): route by `event.Type`; apply the
   **terminal-state guard** — skip status transitions on transactions already terminal
   (`Succeeded`/`Failed`/`Refunded`/`DisputeLost`/`Returned`) except the legal follow-ons
   (partial→full refund, dispute open→closed). Mark inbox `Processed`.
4. **On processing failure**: increment `Attempts`, leave `Received` for retry by the reconcile
   job; after the threshold → `DeadLettered` (FR-032). Alerts/receipts are written as
   `OutboxMessage` rows in the same DB transaction (FR-034).

This makes duplicate, out-of-order, missed, and crash-interrupted deliveries all safe.

---

## Event Detail: payment_intent.succeeded

**Stripe object**: `PaymentIntent`

**Backend steps**:
1. Resolve `PaymentTransaction` by `StripePaymentIntentId`.
2. If no matching transaction and the metadata names an auto-pay schedule (`recurringId`, `period`): the event stays `Received`, because the draft job is usually still saving that charge. The reconcile sweep retries it after 10 minutes and settles the transaction, or records the charge if the job never got Stripe's answer. Otherwise, if no matching transaction: log warning `"Webhook payment_intent.succeeded for unknown PaymentIntent {id}"`; persist event ID; return `200`.
3. If found and status is not terminal: set `Status = Succeeded`, `UpdatedAt = now`.
4. If `IsRecurring = false` AND previous status was `Pending` (ACH one-time): write `LedgerEntry` with `PaymentAmount = Transaction.Amount`, `RunningBalance = previous + Payment` (debits reduce balance).
5. If `IsRecurring = true` AND previous status was `Pending` (ACH recurring): write `LedgerEntry` same way.
6. For an auto-pay draft, set the linked `DraftEntry` to `Paid` in the same transaction.
7. Mark the `WebhookEventInbox` row `Processed`.

*(Amended 2026-12-25 by PR #399, 018 FR-B1 to FR-B5.)* For a `Pending` ACH payment:
- The status change, the ledger entry and the receipt commit in one transaction. A redelivery or a
  concurrent reconcile sweep never writes a second `Payment` entry.
- If `amount_received` differs from `Transaction.Total` in cents, nothing is credited. The payment stays
  `Pending`, and one `SettlementReviewQueue` row is written for an operator.
- A refund or dispute on a held payment that was never credited changes its status but writes no ledger entry.

**OTel**: `payment.processed{status="succeeded"}` when a Pending ACH transaction settles (no metric is recorded for a card success, which settles at confirm), plus `webhook.processed{type, outcome}`. No custom span; the ASP.NET Core request span covers the webhook.

---

## Event Detail: payment_intent.payment_failed

**Stripe object**: `PaymentIntent` with `last_payment_error`

**Backend steps**:
1. Resolve `PaymentTransaction` by `StripePaymentIntentId`.
2. If it is a one-time payment of ours (our metadata, no `recurringId`) and either no transaction exists yet or the recorded card payment carries another charge: write a separate `Failed` transaction for this attempt, with the amounts from the metadata, the decline code and the masked card, and stop. It is keyed `declined:{chargeId}`, so a redelivery adds nothing. Other unknown intents: log warning; persist event ID; return `200`.
3. If found and `Pending`: set `Status = Failed`, `FailureCode = last_payment_error.code`, `FailureMessage = last_payment_error.message` (PII-scrubbed — strip cardholder name if present), `UpdatedAt = now`.
4. If `IsRecurring = true`: call `AlertService.EnqueueFailureAlertAsync(txn, failureCode)`, which writes one `OutboxMessage` per opted-in channel in the same transaction; `OutboxDispatcher` sends them right after the webhook is processed.
   - `AlertService` checks `Owner.AlertSmsOptIn` and `Owner.AlertEmailOptIn`.
   - Sends on opted-in channels only.
   - If send fails: record `alert.sent` metric `success=false`, mark span errored; do not rethrow.
   - A transaction that is already `Failed` (a declined draft, which the draft job alerted on) is not alerted again.
5. For an auto-pay draft, set the linked `DraftEntry` to `Failed`. The reconcile sweep takes the same path when this webhook was missed.
6. Mark the `WebhookEventInbox` row `Processed`.

**OTel**: `payment.processed{status="failed"}` (or `"returned"`), plus `webhook.processed{type, outcome}`; `alert.sent{channel, success}` is recorded per outbox send.

---

## Event Detail: charge.refunded  *(partial-refund aware; fires for every full or partial refund with the cumulative `amount_refunded`)*

*Amended 2026-10-31: `charge.refund.updated` is not handled. Its payload is a Refund object, not a Charge, and `charge.refunded` already carries every refund's cumulative amount. It falls through to the logged default (FR-016).*

**Stripe object**: `Charge` (use `amount_refunded` as the cumulative source of truth)

**Backend steps**:
1. Resolve `PaymentTransaction` by `StripeChargeId`. If none, and the charge's metadata names an auto-pay schedule, the event waits for the sweep, as for `payment_intent.succeeded`. Otherwise, if none: log warning; mark inbox; `200`.
2. Compute delta = `amount_refunded` − `CumulativeRefundedAmount`. If delta ≤ 0 (duplicate), skip.
3. Set `CumulativeRefundedAmount = amount_refunded`; status `Refunded` if it equals `Total`,
   else `PartiallyRefunded`.
4. Write a compensating `Refund` `LedgerEntry` for the **principal** part of the delta (FR-014a/b): the cumulative refund capped at `GrossAmount`, because a refunded card fee was never credited to the owner's ledger (FR-004d; amended 2026-10-31). The convenience
   fee is retained unless this is a full HOA/processing-error refund (FR-004d).
5. Mark inbox `Processed`.

---

## Event Detail: charge.dispute.created

**Stripe object**: `Dispute` (resolve transaction by `dispute.charge`; if none exists and the PaymentIntent is an auto-pay charge, the event waits for the sweep, as for `charge.refunded`)

**Steps**: set `Status = Disputed`; write a compensating `Chargeback` reversal `LedgerEntry`
restoring the balance (funds held by Stripe) (FR-014a). Mark inbox `Processed`.

---

## Event Detail: charge.dispute.closed  *(resolution — FR-014d)*

**Steps**: read `dispute.status`.
- **won**: re-reverse — write a `Credit` entry that undoes the chargeback (it was a second `Payment` entry before 018, PR #399); set `Status = Succeeded`. A held payment that was never credited gets no entry: it goes back to `Pending` while its review item is open, else to `Failed`.
- **lost**: set `Status = DisputeLost` (the earlier reversal stands); if `NsfFeeEnabled`, assess
  the returned-payment fee as a `ReturnedPaymentFee` charge (FR-014e). A held payment that was never
  credited gets no fee (018 FR-B5, PR #399).

---

## Event Detail: ACH return after settlement  *(FR-014c)*

A previously `Succeeded` `us_bank_account` charge that later returns (R01 insufficient funds,
R02 closed account, …). **Implemented trigger:** `payment_intent.payment_failed` for a transaction that is already `Succeeded` with method `Ach`; `ReturnCode` is taken from `last_payment_error.code`. `charge.failed` is not handled. The reconciliation sweep only resolves `Pending` ACH, so it does **not** catch a missed return; Stripe's webhook retries are the only recovery path.

**Steps**: set `Status = Returned`, store `ReturnCode`; write a compensating `Reversal`
`LedgerEntry`; if `IsRecurring` AND opted in → enqueue failure alert; if `NsfFeeEnabled` →
assess `ReturnedPaymentFee` charge (FR-014e). Mark inbox `Processed`.

---

## Failure Alert Content

### SMS (Twilio)

```
NekoHOA: your automatic payment of $[total] on [date] could not be completed ([reason]). Update your payment method at [link]. Reply STOP to opt out.
```

- `[total]` — `PaymentTransaction.Total` formatted as currency
- `[date]` — `PaymentTransaction.CreatedAt` in the community's time zone, formatted as `MMM d, yyyy`
- `[link]` — deep link to auto-pay page (`App:BaseUrl` + `/app/payments/recurring`)
- No PII (no card details, no names, no email)

### Email (Amazon SES — replaced SendGrid per specs/026-ses-email-provider)

**Subject**: `NekoHOA: payment could not be completed`

**Body summary**:
- Failed amount and date
- Brief reason (such as "insufficient funds"; "the payment was declined" when Stripe gives no known code)
- Link to update payment method at the auto-pay page
- No card/bank details in body

---

## Receipt Email  *(FR-007f)*

One `receipt_email` outbox row per successful payment, written in the same transaction as the
`Receipt`: at confirm for a one-time card payment, in the draft job for a paid draft, and at
settlement for ACH. `DedupKey` is `receipt:{transactionId}`. It is transactional mail, so it ignores
the alert opt-in. It goes to the resident who paid (`PaymentTransaction.PaidByUserId`; for auto-pay,
whoever enrolled the schedule), or to the owner on file when that isn't known. With no address at all,
only the portal receipt exists. Dates are in the community's time zone, here and in failure alerts.

**Subject**: `NekoHOA: receipt for your $[total] payment`

**Body**: confirmation number, date, masked method, amount, processing fee, total charged, and a link
to the statement page.

---

## OTel Telemetry Summary

| Metric | Tags | When |
|--------|------|------|
| `payment.processed` | `status` (`succeeded`/`failed`/`returned`/`partially_refunded`/`refunded`/`disputed`/`dispute_won`/`dispute_lost`/`held_for_review`/`review_resolved`) | A webhook (or the reconcile sweep settling a Pending ACH) moves a transaction to that status. The last two are 018's: a payment is held for review, or its review item is resolved. Dismissing one records `succeeded` |
| `alert.sent` | `channel` (`sms`/`email`), `success` (`true`/`false`) | After each outbox send attempt |
| `webhook.processed` | `type`, `outcome` (`processed`/`duplicate`/`failed`/`invalid_signature`) | Every webhook invocation |

Meter: `HOAManagementCompany.Payments`.

All spans must be free of PII. Payment amounts are permitted.
