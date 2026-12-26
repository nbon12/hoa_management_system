# Data Model: Sub-Spec B — Payment & Ledger Integrity

**Date**: 2026-07-18 · Refines the umbrella data-model (`specs/016-security-hardening/data-model.md`) with exact entity/enum names. Migration baseline: `20260607165538_OutboxDedupKey`.

## New table: `SettlementReviewQueue`

Entity `SettlementReviewItem` (table `SettlementReviewQueue`). Holds settlements blocked by an amount mismatch (FR-B5) for operator resolution.

| Field | Type | Notes |
|-------|------|-------|
| `Id` | uuid (PK) | |
| `PropertyId` | uuid (FK → Properties) | **tenant boundary** (constitution §3) |
| `TransactionId` | uuid (FK → PaymentTransactions) | the blocked settlement |
| `ExpectedAmount` | numeric(10,2) | server-computed total (the value compared, decimal form) |
| `ProviderAmount` | numeric(10,2) | provider-reported received amount |
| `Currency` | text | ISO currency of the compared amounts |
| `Status` | text (enum) | stored as `Open` \| `Resolved` \| `Dismissed` (lower-case in the API) — default `Open` |
| `CreatedAt` | timestamptz | UTC |
| `ResolvedAt` | timestamptz? | set on resolve/dismiss |
| `ResolvedByUserId` | uuid? (no FK) | always null for now: the operator secret identifies no person, so the note names who acted (contracts/settlement-review.md, amended 2026-12-25) |
| `ResolutionNote` | text? | free-text resolution rationale, at most 2000 characters |

**Indexes**: `Status` (open-queue listing); `TransactionId` (**unique**: one review record per held settlement). `PropertyId` for tenant-scoped queries.
**Comparison note**: the actual match test is done in **integer minor units** (D-B4); `ExpectedAmount`/`ProviderAmount` persist the human-readable decimal form of the compared values for the operator.

## Changed: `LedgerEntries` — settlement uniqueness backstop (FR-B2)

- **Add** unique index `IX_LedgerEntries_TransactionId_EntryType` on `(TransactionId, EntryType)`, **partial on `Payment` rows** (`WHERE "TransactionId" IS NOT NULL AND "EntryType" = 'Payment'`). *(Refined 2026-12-25: repeat partial refunds share the `Refund` type, so an unfiltered index would reject them. See research, Implementation decisions.)*
  - Permits distinct compensating entries (Refund/Reversal/Chargeback each have a different `EntryType`) while preventing a **second `Payment` credit** per transaction.
  - `TransactionId` is nullable (manual/adjustment entries have none); Postgres treats NULLs as distinct, so null-`TransactionId` rows are unaffected — the filter's `"TransactionId" IS NOT NULL` clause makes this explicit.
- **Retain** existing unique `(PropertyId, Sequence)`.
- **Migration**: plain `CREATE UNIQUE INDEX` (with the partial filter above). **Fails loud at Cloud Run startup** if a historical duplicate settlement credit exists (FR-B0 — no auto-repair, no pre-flight pass). Runbook: `runbooks/ledger-dup-index-failure.md`.

## Changed: `PaymentTransactions` — per-tenant idempotency (FR-B4)

- **Drop** global unique `IX_PaymentTransactions_IdempotencyKey` (filtered `WHERE "IdempotencyKey" IS NOT NULL`).
- **Create** composite unique `IX_PaymentTransactions_PropertyId_IdempotencyKey` on `(PropertyId, IdempotencyKey)` (same `IS NOT NULL` filter).
- **Migration**: drop-and-recreate = **destructive** (§3). Up has no pre-check and can't fail on existing rows: keys that were globally unique are also unique per property (as built, 2026-12-25). Down restores the global index, and fails if two properties have since used the same key. Rollback note in the migration file.
- App: a create-path unique violation is caught and collapsed to the existing-transaction replay response (not a 500).

## Unchanged (no schema change)

- **Atomic settlement (FR-B1/B3)** is a transaction-boundary change in `WebhookProcessor.SettleSucceededAsync` — no schema change.
- **Amount cross-check (FR-B5)** compares the PaymentIntent's `AmountReceived` with the stored transaction `Total` — no new column beyond the `SettlementReviewQueue` capture.
- **LedgerEntry**, **PaymentTransaction**, **WebhookEventInbox** columns are otherwise unchanged.

## Migration ordering (applied idempotently at startup)

*(As built, 2026-12-25: one migration, `AddPaymentsIntegrity`, runs all of these steps.)*

1. `CreateSettlementReviewQueue`: additive new table (safe).
2. Reclassify historical won-dispute re-credits (`Description LIKE 'Dispute won%'`) from `Payment` to `Credit`, then add the ledger index. It may still fail loud on a real historical duplicate (runbook).
3. Drop and recreate the idempotency unique index as per-property. This can't fail on existing rows (research, Implementation decisions); the rollback note is in the migration.

## Tenancy (constitution §3)

`SettlementReviewQueue.PropertyId` is the tenant boundary. The review list is an operator-only query across all properties, gated by the operator secret; it returns `propertyId` on each item but doesn't filter by it (as built, PR #399). The idempotency change strengthens tenant isolation (a property's key space is now independent). No resident can reach a cross-HOA query.
