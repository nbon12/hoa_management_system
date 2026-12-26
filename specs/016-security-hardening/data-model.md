# Data Model: Security Hardening Program (016)

**Date**: 2026-07-02 · Only slices A, B, C introduce schema changes. D/E/F have no application-schema impact. All changes are **strict EF Core migrations tested against PostgreSQL** (Testcontainers). All timestamps UTC.

## Sub-spec A — Identity & Access

### New: `EmailVerification`
Proves control of an email address before any registration/claim state is revealed (FR-A3) and reused for the verified email-change flow (Sub-spec C, FR-C6).

| Field | Type | Notes |
|-------|------|-------|
| `Id` | uuid (PK) | |
| `Email` | text | normalized/lowercased |
| `Purpose` | text/enum | `registration` \| `email_change` |
| `UserId` | text (nullable; Identity user id, no FK) | null for pre-registration; set for email-change |
| `PropertyId` | uuid (nullable, no FK) | set for email-change: the home the change was asked for (added by PR #102) |
| `CodeHash` | text | SHA-256 of the one-time code (never store raw) |
| `ExpiresAt` | timestamptz | short-lived (e.g., 30 min) for verification codes |
| `ConfirmedAt` | timestamptz (nullable) | set when the code is confirmed |
| `ProofHash` | text (nullable) | SHA-256 of the short-lived proof (`verificationToken`) returned by `/auth/verify-email/confirm` |
| `ProofExpiresAt` | timestamptz (nullable) | proof lifetime (15 min) |
| `ConsumedAt` | timestamptz (nullable) | proof spent by registration (single-use), or set when an email change is applied |
| `AttemptCount` | int | attempt-limited |
| `CreatedAt` | timestamptz | |

Indexes: `(Email, Purpose)`; `ProofHash` (proof lookup at registration). There is no cleanup job or `ExpiresAt` index yet.

### New: `PropertyClaimCode`
Authorizes binding a user to a property (FR-A1). Single-use, 90-day validity, delivered only to the owner's contact on file.

| Field | Type | Notes |
|-------|------|-------|
| `Id` | uuid (PK) | |
| `PropertyId` | uuid (FK → Properties) | **tenant boundary** |
| `CodeHash` | text | SHA-256 of the claim code |
| `DeliveredToContact` | text | masked record of the destination (audit) |
| `ExpiresAt` | timestamptz | issuance + 90 days |
| `RedeemedAt` | timestamptz (nullable) | single-use |
| `RedeemedByUserId` | text (nullable; Identity user id) | |
| `AttemptCount` | int | attempt-limited before regeneration |
| `CreatedAt` | timestamptz | |

Indexes: `PropertyId`; unique partial on `(PropertyId)` where `RedeemedAt IS NULL` to prevent multiple live codes per property (validate against seeding).

> **Tenancy (Constitution §3)**: `PropertyId` is the tenant-boundary equivalent — a Property belongs to a community/HOA, matching the existing `communityId`/`propertyId` scoping — and applies equally to `SettlementReviewQueue.PropertyId`. `EmailVerification` is **identity-scoped** (tied to an email/user, used pre-registration and for email-change), so it carries no HOA boundary by design. For an email change, `PropertyId` records the home it was asked for, and the change can be confirmed only for that home (PR #102).

### Changed: Identity lockout (no new table)
Uses existing `AspNetUsers` lockout columns (`LockoutEnabled`, `LockoutEnd`, `AccessFailedCount`). Config: `MaxFailedAccessAttempts=10`, `DefaultLockoutTimeSpan=30 min` (FluentValidation-validated options).

## Sub-spec B — Payments Integrity

### Changed: `LedgerEntries` — uniqueness backstop
Add a **partial unique index** on `(TransactionId, EntryType)` covering only `Payment` rows (FR-B2). *(Amended 2026-12-25 by PR #399: repeat partial refunds share the `Refund` type, so an unfiltered index would reject them.)* Leaves every compensating entry type unconstrained while preventing a second settlement `Payment` credit per transaction. Existing `(PropertyId, Sequence)` unique index retained.

### Changed: `PaymentTransactions` — per-tenant idempotency
Replace the global unique index on `IdempotencyKey` with composite unique `(PropertyId, IdempotencyKey)` (FR-B4). Unique-violation is caught and collapsed to a replay response.

### New: `SettlementReviewQueue`
Holds settlements blocked by an amount mismatch (FR-B5) for human resolution.

| Field | Type | Notes |
|-------|------|-------|
| `Id` | uuid (PK) | |
| `PropertyId` | uuid (FK) | **tenant boundary** |
| `TransactionId` | uuid (FK → PaymentTransactions) | |
| `ExpectedAmount` | numeric(10,2) | server-computed total |
| `ProviderAmount` | numeric(10,2) | provider-reported received amount |
| `Currency` | text | |
| `Status` | text/enum | stored as `Open` \| `Resolved` \| `Dismissed` (lower-case in the API) |
| `CreatedAt` | timestamptz | |
| `ResolvedAt` | timestamptz (nullable) | |
| `ResolvedByUserId` | uuid (nullable) | always null for now: the operator secret identifies no person (PR #399) |
| `ResolutionNote` | text (nullable) | |

Indexes: `Status` (open-queue queries); `TransactionId` (unique); `PropertyId`. The as-built details are in `specs/018-security-hardening-subspec-b/data-model.md`.

**No schema change**: the atomic-settlement fix (FR-B1) is a transaction-boundary change in `WebhookProcessor`/`LedgerService`, not a schema change. Forward-only (FR-B0): no duplicate credit is repaired. The migration does reclassify old won-dispute re-credits from `Payment` to `Credit`, so the new index can build (PR #399).

## Sub-spec C — Platform & Data Protection

- **No new tables.** The verified email-change flow reuses `EmailVerification` (Purpose=`email_change`) and adds one nullable column, `PropertyId` (migration `AddEmailVerificationPropertyId`, PR #102).
- Profile field constraints (MaximumLength, E.164 phone) are validation-layer, not schema (existing columns are `text`).
- Pagination clamping, header middleware, Serilog enricher registration, telemetry and global limiters, and error-shape change are code/config, no schema.

## Sub-specs D, E, F
No application-schema changes.
- **D**: refresh token already persisted (hashed) in the existing token store; the HttpOnly cookie only transports it — no new table. Access token becomes in-memory (client state).
- **E**: infrastructure (IAM/WIF, per-PR Neon roles) — no app schema.
- **F**: agent configuration files — no app schema.

## Migration ordering & safety
1. Additive-only migrations (new tables, new indexes) — safe on Cloud Run startup, no downtime.
2. The `PaymentTransactions` idempotency index change is a **drop-and-recreate** of a unique index: applying it can't fail on existing rows, because globally unique keys are also unique per property. Rolling back can, if two properties have since used the same key. The rollback note is in the migration (destructive-migration rule, Constitution §3).
3. The `LedgerEntries (TransactionId, EntryType)` partial unique index: verify no existing duplicate `Payment` entries would violate it (ties to B being forward-only — if historical duplicates exist, the index creation would fail, surfacing them; decide per-case, do not auto-delete).
