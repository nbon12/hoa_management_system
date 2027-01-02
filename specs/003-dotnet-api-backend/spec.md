# Feature Specification: Implement .NET Backend for NekoHOA API

**Feature Branch**: `003-dotnet-api-backend`  
**Created**: 2026-05-24  
**Status**: Implemented  
**Input**: User description: "implement a .NET backend that fulfils this openapi.yaml contract. Also add test data seeder that seeds the local dev environment with test users, with test usernames and passwords, test violations, test payment history, etc."

## Clarifications

### Session 2026-05-24

- Q: How should the new API be delivered relative to the existing project structure? → A: Replace the existing `HOAManagementCompany` Blazor project entirely with a fresh `dotnet new webapi` scaffold under the same project name and solution, discarding the Blazor/Razor layer.
- Q: What JWT logout invalidation strategy should be used? → A: Short-lived access tokens (15-minute expiry) paired with a refresh token stored server-side in PostgreSQL; logout invalidates the refresh token so it cannot be exchanged for a new access token. The access token expires naturally within 15 minutes.
- Q: A user can own multiple properties — how does the API resolve which property to scope a request to? → A: `propertyId` is embedded as a claim in the JWT at login time (defaulting to the user's first property). *(Amended by 030 FR-036a and research R11, PR #217: the default is the oldest-linked home in an Active community, then one in an Archived community, and never one in an Onboarding community. A user with no usable home signs in with no `propertyId` or `communityId` claim, and every resident endpoint refuses them.)* A `POST /auth/switch-property` endpoint accepts a target `propertyId` and re-issues a new access token + refresh token scoped to that property. All scoped queries derive property context exclusively from the JWT claim — no per-request parameter or header is needed.
- Q: How should the test data seeder be invoked? → A: As a CLI flag on the API host project — `dotnet run -- --seed` runs the seeder then exits without starting the API server. Normal startup (`dotnet run`) does not seed. *(Amended by PR #14 (005) and PR #35 (009-dev-auto-deploy): in local `Development` and the deployed `Dev` environment, a normal startup now applies migrations and seeds idempotently. This is controlled by `Startup:ApplyMigrations` / `Startup:SeedData`, which are on by default only in those two environments. `--seed` is also accepted in `Dev`.)*
- Q: Should MinIO be a required service in docker-compose or use stub URLs for local dev? → A: MinIO is a required service in `docker-compose.yaml`. The document download endpoint generates real pre-signed URLs against the local MinIO instance. No stub URL code path is needed.
- Q: Should the seeder upload actual files to MinIO or only create PostgreSQL document metadata? → A: The seeder uploads small placeholder files (e.g., lightweight PDFs or text files) to MinIO for each seeded document record, so pre-signed download URLs resolve end-to-end without any manual file setup.
- Q: How does a self-registered user get linked to a property? → A: `POST /auth/register` accepts an `accountNumber` field alongside email and password. The server looks up the matching property, creates the `UserProperty` link, and returns HTTP 422 with `ACCOUNT_NOT_FOUND` if the account number is unknown, or `ACCOUNT_ALREADY_CLAIMED` if it is already linked to another user.
  - *Superseded by 017-security-hardening-subspec-a (FR-A1, FR-A3, FR-A5; PR #100, 2026-07-11) and 030 (FR-022a, FR-012a):* registration no longer takes `email` or `accountNumber`. The caller first proves control of the email: `POST /auth/verify-email/request`, then `POST /auth/verify-email/confirm`, which returns a `verificationToken`. The caller then calls `POST /auth/register` with `verificationToken`, `password`, `firstName`, `lastName` and a single-use `claimCode`. A failed proof, an unknown, expired or redeemed code, a taken email and an already-claimed property all get the same HTTP 422 `REGISTRATION_FAILED`. A valid code for a home in an Onboarding or Archived community is refused with 409 `COMMUNITY_NOT_ACTIVE` / `COMMUNITY_ARCHIVED`, and the code stays unused. 030 also lets an invited person create an account from the invitation link without a claim code.
- Q: Does `POST /auth/register` return a full token pair or only a user profile? → A: Registration returns the same token pair as login — access token, refresh token, expiry timestamp, and user profile — so the client is immediately authenticated without a separate login call. *(Amended by 020-security-hardening-subspec-d FR-D1, PR #103: the refresh token is set in the HttpOnly `neko_refresh` cookie and never appears in a response body; the body carries `token`, `expiresAt` and `user`.)*

---

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Resident Authentication (Priority: P1)

A resident visits the NekoHOA portal for the first time and creates an account using their email address and a password. On subsequent visits, they sign in with those credentials and receive a secure session token that grants them access to all protected areas. When done, they can sign out to invalidate the token. Existing authenticated clients can also retrieve their own profile at any time.

**Why this priority**: Authentication is the foundation of every other feature. No other API functionality can be accessed without a valid token. Without this, nothing else works.

**Independent Test**: Can be fully tested by submitting a registration request, then a login request, then calling `/auth/me`, then logging out — verifying a JWT is issued, the correct user profile is returned, and the token is invalidated on logout.

**Acceptance Scenarios**:

1. **Given** a valid email-verification token, a password (8+ chars), a first and last name, and an unredeemed claim code for an unclaimed property, **When** `POST /auth/register` is called, **Then** the system returns HTTP 201 with an access token, expiry timestamp, and the new user's profile (id, firstName, lastName, email, initials), and sets the refresh token in the HttpOnly `neko_refresh` cookie. *(Amended: request shape per 017 FR-A1/FR-A3; refresh-token transport per 020 FR-D1.)*
2. **Given** an email that is already registered, an unknown, expired or already-redeemed claim code, or a claim code for a property already linked to a user, **When** `POST /auth/register` is called, **Then** the system returns HTTP 422 with the generic error code `REGISTRATION_FAILED`, and no response tells these cases apart. *(Supersedes `EMAIL_TAKEN`, `ACCOUNT_NOT_FOUND` and `ACCOUNT_ALREADY_CLAIMED`: 017 FR-A3, FR-A5.)*
3. **Given** a registered user's correct credentials, **When** `POST /auth/login` is called, **Then** the system returns HTTP 200 with a fresh access token, expiry timestamp, and user profile, and sets a fresh refresh token in the HttpOnly `neko_refresh` cookie (020 FR-D1).
4. **Given** an incorrect password, **When** `POST /auth/login` is called, **Then** the system returns HTTP 401 with error code `INVALID_CREDENTIALS`.
5. **Given** a valid JWT in the Authorization header, **When** `GET /auth/me` is called, **Then** the system returns the authenticated user's profile.
6. **Given** a valid JWT, **When** `POST /auth/logout` is called, **Then** the system returns HTTP 204, and a later `POST /auth/refresh` with the revoked refresh token is rejected with HTTP 401. The access token itself stays valid until it expires, per FR-005.
7. **Given** a request with a missing or malformed JWT, **When** any protected endpoint is called, **Then** the system returns HTTP 401 with error code `UNAUTHORIZED`.

---

### User Story 2 - Resident Dashboard (Priority: P2)

A signed-in resident opens the home screen of the portal and sees a consolidated summary of their account and community: their current balance and due date, any open violations, the count and newest documents, a pinned announcement, upcoming calendar events for the week, recent ledger activity, and a breakdown of community expenses by category.

**Why this priority**: The dashboard is the resident's primary landing page and aggregates data from multiple domains. It unblocks front-end development across all major sections simultaneously.

**Independent Test**: Can be fully tested by seeding representative data for a resident and calling `GET /dashboard`, verifying all required fields are present and accurate.

**Acceptance Scenarios**:

1. **Given** an authenticated resident with a seeded account, **When** `GET /dashboard` is called, **Then** the response contains `currentBalance`, `balanceDueDate` (since when the balance is owed, or the next due day when nothing is, 039 US1; null for a retired home, 038 FR-010), `openViolations`, `documentCount`, `newDocumentsThisMonth`, `thisWeekEvents`, `recentActivity` (up to 5 entries), and `communityExpenses`.
2. **Given** a pinned announcement exists in the community, **When** `GET /dashboard` is called, **Then** `pinnedAnnouncement` is populated with the announcement details.
3. **Given** no upcoming event exists this week, **When** `GET /dashboard` is called, **Then** `nextEvent` is `null` and `thisWeekEvents` is an empty array.
4. **Given** an unauthenticated request, **When** `GET /dashboard` is called, **Then** the system returns HTTP 401.

---

### User Story 3 - Payment Management (Priority: P2)

A resident views their account ledger to review charges and payments, optionally filtering by date range, entry type, or a search term. They can submit a one-time payment using either ACH bank transfer or a credit/debit card. They can also set up, modify, or cancel a recurring monthly draft so their assessment is paid automatically each month.

**Why this priority**: Payments represent the most financially sensitive and frequently used resident workflow. Residents need accurate ledger visibility and the ability to pay without contacting management.

**Independent Test**: Can be fully tested independently for each sub-flow: ledger retrieval with filters, one-time payment via Stripe Payment Element (card and ACH), recurring payment setup via Stripe SetupIntent, and recurring payment cancellation.

**Acceptance Scenarios**:

1. **Given** an authenticated resident, **When** `GET /payments/ledger` is called without filters, **Then** the response returns paginated ledger entries with `items`, `totalCount`, `page`, `pageSize`, and `totalPages`; each entry carries a `runningBalance` field reflecting the ledger balance through that entry.
2. **Given** a `startDate` and `endDate` query parameter, **When** `GET /payments/ledger` is called, **Then** only entries within that date range are returned.
3. **Given** a `type` query parameter of `Payment`, **When** `GET /payments/ledger` is called, **Then** only payment-type entries are returned.
4. **Given** a resident with an outstanding balance, **When** `POST /payments/intent` is called with a gross amount and method (`card` or `ach`), **Then** the system creates a Stripe PaymentIntent with server-authoritative gross/fee split in metadata and returns a `paymentIntentId`, `clientSecret`, `amount`, `fee`, and `total` for the Stripe Payment Element.
5. **Given** a PaymentIntent confirmed by the Stripe Payment Element, **When** `POST /payments/one-time/confirm` is called with the `paymentIntentId`, **Then** the system records an immutable `PaymentTransaction`; for card it writes the ledger entry and issues a receipt immediately (Succeeded); for ACH the transaction is Pending and the ledger entry is deferred until the settlement webhook.
6. **Given** an invalid body (e.g. missing amount or unsupported method), **When** `POST /payments/intent` is called, **Then** the system returns HTTP 422 with field-level validation errors.
7. **Given** a valid upsert body including a confirmed `setupIntentId` and `mandateAccepted: true`, **When** `PUT /payments/recurring` is called, **Then** the system returns HTTP 200 with the updated recurring payment configuration and masked vaulted method.
8. **Given** an active recurring payment, **When** `DELETE /payments/recurring` is called, **Then** the system returns HTTP 204 and the recurring payment status becomes `inactive` (record is retained).
9. **Given** an authenticated resident, **When** `GET /payments/drafts` is called, **Then** up to 12 months of draft history (paid, scheduled, failed) is returned using limit/offset pagination.

---

### User Story 4 - Property and Owner Information (Priority: P3)

A resident views the details of their property (address, lot, assessment amounts, status) and their own contact information. They can update mutable contact fields such as name, email, phone, and notification preferences (paperless statements, SMS reminders, mailing address flag). They can also view their mailing address history and control which personal fields are visible to other community members in the directory.

**Why this priority**: Property and owner information is reference data that changes infrequently. It is important for completeness but is lower priority than authentication and payments.

**Independent Test**: Can be fully tested by retrieving property info, retrieving owner info, patching owner fields, checking address history, and toggling a directory field visibility flag.

**Acceptance Scenarios**:

1. **Given** an authenticated resident, **When** `GET /property` is called, **Then** the response contains all required property fields including `accountNumber`, `communityId`, `address`, `monthlyAssessment`, `annualAssessment`, `assessmentDueDay`, `lateFeeAmount` (the community's rule, 0 when there is none, 039 FR-016), and `financeChargeRate`.
2. **Given** an authenticated resident, **When** `GET /property/owner` is called, **Then** the owner record is returned with contact and notification preference fields.
3. **Given** a valid partial update body, **When** `PATCH /property/owner` is called, **Then** only the supplied fields are updated and the full updated owner record is returned. *(Superseded in part by 019 FR-C6, PR #102: a new `email` isn't applied yet. It is returned as `pendingEmail` until its code is confirmed.)*
4. **Given** an invalid email format in the patch body, **When** `PATCH /property/owner` is called, **Then** the system returns HTTP 422 with a field-level error on `email`.
5. **Given** an authenticated resident, **When** `GET /property/address-history` is called, **Then** a list of address change events in reverse chronological order is returned.
6. **Given** an authenticated resident, **When** `GET /property/directory-fields` is called, **Then** all directory fields with their `shared` visibility status are returned.
7. **Given** a valid `{ "shared": true }` body and a known field key (e.g., `phone`), **When** `PATCH /property/directory-fields/{key}` is called, **Then** the updated `DirectoryField` is returned.
8. **Given** an unknown field key, **When** `PATCH /property/directory-fields/{key}` is called, **Then** the system returns HTTP 404.

---

### User Story 5 - Community Features (Priority: P3)

A resident browses community content: they read announcements filtered by category, view a single announcement in detail, vote on the active community poll, review violations logged against their property, browse the event calendar with optional date and category filters, RSVP to an event, list HOA documents by category or search term, and retrieve a short-lived download URL for a specific document.

**Why this priority**: Community content enriches the resident experience but is largely read-only and does not gate any financial or administrative flow.

**Independent Test**: Each sub-domain (announcements, polls, violations, events, documents) can be tested independently with its own seed data and endpoint calls.

**Acceptance Scenarios**:

1. **Given** an authenticated resident, **When** `GET /community/announcements` is called, **Then** published announcements are returned with pagination metadata, pinned ones first and then newest first *(pinned first, and published only, since [040](../040-community-publishing/spec.md))*.
2. **Given** a `category=Board` query parameter, **When** `GET /community/announcements` is called, **Then** only Board-category announcements are returned.
3. **Given** a `pinned=true` query parameter, **When** `GET /community/announcements` is called, **Then** only pinned announcements are returned.
4. **Given** a valid announcement id, **When** `GET /community/announcements/{id}` is called, **Then** the full announcement object is returned.
5. **Given** an invalid announcement id, **When** `GET /community/announcements/{id}` is called, **Then** HTTP 404 is returned.
6. **Given** an active poll exists, **When** `GET /community/poll` is called, **Then** the poll with options, vote percentages, and total votes is returned.
7. **Given** no active poll exists, **When** `GET /community/poll` is called, **Then** HTTP 204 is returned.
8. **Given** a valid `optionIndex`, **When** `POST /community/poll/{id}/vote` is called, **Then** the updated poll with recalculated percentages is returned.
9. **Given** a resident who has already voted, **When** `POST /community/poll/{id}/vote` is called again, **Then** HTTP 409 is returned.
10. **Given** an authenticated resident, **When** `GET /community/violations` is called, **Then** violations for that property are returned, open ones first and then newest first *(open first since [041](../041-violations-management/spec.md), PR #479)*.
11. **Given** `status=open` and `category=Landscape` query parameters, **When** `GET /community/violations` is called, **Then** only matching violations are returned.
12. **Given** an authenticated resident, **When** `GET /community/events` is called, **Then** events sorted by date ascending are returned.
13. **Given** `startDate` and `endDate` query parameters, **When** `GET /community/events` is called, **Then** only events within that range are returned.
14. **Given** a valid event id for an RSVP-enabled event, **When** `POST /community/events/{id}/rsvp` is called with `{ "attending": true }`, **Then** HTTP 204 is returned. *(Since 040, PR #471, the event must not have started yet; see FR-035.)*
15. **Given** an authenticated resident, **When** `GET /community/documents` is called, **Then** documents are returned pinned-first then by effective date descending. *(Amended 2026-12-23, 033 FR-010: only documents with Owner visibility are returned.)*
16. **Given** a valid document id, **When** `GET /community/documents/{id}/download` is called, **Then** a pre-signed URL valid for 5 minutes and an `expiresAt` timestamp are returned.
17. **Given** an invalid document id, **When** `GET /community/documents/{id}/download` is called, **Then** HTTP 404 is returned. *(Amended 2026-12-23, 033 US3-S7: a document that isn't open to owners is answered the same way.)*

---

### User Story 6 - Local Development Seed Data (Priority: P1)

A developer clones the repository, starts the local environment, and runs a single seed command (`dotnet run --project HOAManagementCompany -- --seed`, FR-052) that inserts test data into the database. The `db` and `minio` services from `docker-compose.yaml` must be running. The Seeder code should be based in .NET code so it's able to be aware of the data models.  The database is immediately populated with a realistic set of test residents (with known email addresses and passwords), a fully populated property and owner record, a multi-year ledger history, active and cancelled violations, a recurring payment setup, draft history, announcements across all categories, an active poll, upcoming and past calendar events, and a library of HOA documents. Every endpoint in the API can be exercised against this data without any manual database setup.

**Why this priority**: Without seed data, every developer working on this backend or the Angular frontend must manually construct test data before they can test anything. Seed data is essential for a usable local dev environment and is required before the frontend can be wired to the real API.

**Independent Test**: Can be fully tested by running the seed command against a fresh database, then calling a representative endpoint from each domain group (auth, dashboard, payments, property, community) and verifying that meaningful, non-empty responses are returned for each known test account.

**Acceptance Scenarios**:

1. **Given** a fresh (empty) local database, **When** the seed command is run, **Then** it completes without error and all test accounts are created with known credentials.
2. **Given** seeded test account `resident@nekohoa.dev` / `Password1!`, **When** `POST /auth/login` is called with those credentials, **Then** a valid JWT is returned.
3. **Given** the seeded primary resident is authenticated, **When** `GET /dashboard` is called, **Then** the response contains a non-zero balance, at least one open violation, at least one upcoming event, a pinned announcement, and at least one community expense entry.
4. **Given** the seeded primary resident is authenticated, **When** `GET /payments/ledger` is called, **Then** at least 12 ledger entries covering the past 12 months are returned, including both assessment charges and payments.
5. **Given** the seeded primary resident is authenticated, **When** `GET /payments/drafts` is called, **Then** entries spanning paid, scheduled, and failed statuses are present.
6. **Given** the seeded community data, **When** `GET /community/violations` is called for the primary resident, **Then** at least one open violation and one closed violation are returned across multiple categories.
7. **Given** the seeded community data, **When** `GET /community/announcements` is called, **Then** announcements from at least three different categories (Board, Maintenance, Events) are returned, including at least one pinned announcement.
8. **Given** the seeded community data, **When** `GET /community/poll` is called, **Then** an active poll with at least two options and non-zero vote totals is returned.
9. **Given** the seeded community data, **When** `GET /community/documents` is called, **Then** at least five documents across multiple categories are returned, with at least one pinned.
10. **Given** the seed command is run a second time on an already-seeded database, **Then** it completes without error and does not create duplicate records (idempotent behavior).
11. **Given** a production or staging environment configuration, **When** the seed command is invoked, **Then** the seeder refuses to run and returns an error indicating it is restricted to the development environment.

---

### Edge Cases

- What happens when a JWT is structurally valid but expired? The system must return HTTP 401 with `UNAUTHORIZED`.
- What happens when `amount` is 0 or negative in `POST /payments/intent`? The system must return HTTP 422.
- What happens when `method` is missing or invalid in `POST /payments/intent`? The system must return HTTP 422 with a field-level validation error.
- What happens when `paymentIntentId` is missing in `POST /payments/one-time/confirm`? The system must return HTTP 422.
- What happens when `setupIntentId` is missing or `mandateAccepted` is false in a recurring payment upsert? The system must return HTTP 422.
- What happens when `fixedAmount` is null but `amountType: fixed` is set in a recurring payment upsert? The system must return HTTP 422.
- What happens when `draftDay` exceeds 28 in a recurring payment upsert? The system must return HTTP 422.
- What happens when `page` is 0 or negative in the ledger? The system must return HTTP 422. The announcements, violations, events and documents lists clamp it to 1 instead *(superseded by 019 FR-C2, PR #102)*.
- What happens when `pageSize` exceeds 200 in the ledger? The system must return HTTP 422. The four community lists clamp it to 100 instead *(superseded by 019 FR-C2, PR #102)*.
- What happens when the ledger `search` parameter matches no entries? An empty `items` array with `totalCount: 0` is returned.
- What happens when a resident attempts to access another resident's property data? The system must deny access and return HTTP 403.
- What happens when `POST /auth/register` is called with an unknown, expired or redeemed claim code, or with a code for a property already linked to a user? The system must return HTTP 422 with the generic `REGISTRATION_FAILED` (017 FR-A3; this replaces `ACCOUNT_NOT_FOUND` / `ACCOUNT_ALREADY_CLAIMED`).

## Requirements *(mandatory)*

### Functional Requirements

**Authentication**
- **FR-001**: The system MUST register a new resident from `verificationToken` (proof of email control from `POST /auth/verify-email/request` + `/confirm`), `password`, `firstName`, `lastName` and a single-use `claimCode`. It MUST create the `UserProperty` link for the code's property, return a signed access token, expiry timestamp and the new user's profile, and set the refresh token in the HttpOnly cookie. A failed proof, an unknown, expired or redeemed code, a taken email or an already-claimed property MUST all return the same HTTP 422 `REGISTRATION_FAILED`. *(Supersedes the `email` + `accountNumber` flow and `ACCOUNT_NOT_FOUND` / `ACCOUNT_ALREADY_CLAIMED`: 017 FR-A1, FR-A3, FR-A5, PR #100; cookie per 020 FR-D1.)*
- **FR-002**: The system MUST reject registration if the email is already in use, with the generic HTTP 422 `REGISTRATION_FAILED`, so the response doesn't reveal that the email is registered. *(Supersedes `EMAIL_TAKEN`: 017 FR-A5, PR #100.)*
- **FR-003**: The system MUST accept email and password to authenticate an existing resident. It MUST return a signed access token, an expiry timestamp and the user profile, and set the refresh token in the HttpOnly `neko_refresh` cookie (020 FR-D1). The access token carries the `propertyId` claim of the user's first usable property, or no property claim for a user with no usable home (030 R11, FR-036a).
- **FR-004**: The system MUST reject login with incorrect credentials using error code `INVALID_CREDENTIALS`.
- **FR-005**: On logout the system MUST revoke the calling resident's refresh tokens server-side, setting `revokedAt` on every active refresh-token record of the user (revoked records are kept, not deleted), and clear the refresh cookie (020 FR-D1). The short-lived access token (15-minute expiry) expires naturally. A `POST /auth/refresh` endpoint MUST accept a valid refresh token from the `neko_refresh` cookie (the request body is empty; 020 FR-D1), return a new access token, and rotate the refresh cookie. *(Amended 2027-01-01 by PR #492, 042: logout covers the sessions made under the caller's password. A sign-out without a live access token ends only the session of its refresh cookie. Changing or resetting the password ends every other session at its next request, access tokens included.)*
- **FR-006**: The system MUST return the authenticated resident's profile (id, firstName, lastName, email, initials) and the list of their linked properties (id, accountNumber, address, communityId, communityName, communityStatus; homes in Onboarding communities are left out, 030 FR-012a) via `GET /auth/me`. Specs 025 and 030 add `lastActiveMode`, `memberships`, `isCompanyAdministrator` and `landing`.
- **FR-006a**: The system MUST re-issue a new access token + refresh token scoped to a requested `propertyId` via `POST /auth/switch-property`. The endpoint MUST return HTTP 403 if the authenticated user is not linked to the requested property.
- **FR-007**: The system MUST reject all protected requests that lack a valid, non-expired JWT with HTTP 401. *(Amended 2027-01-01 by PR #492, 042 FR-009: so are requests whose JWT was made under a password that has since changed.)*

**Dashboard**
- **FR-008**: The system MUST return a single aggregated dashboard payload containing: current balance, balance due date, open violation count, next calendar event, document count, new documents this month, pinned announcement (nullable), this-week events array, recent ledger activity (up to 5 entries), and community expense breakdown. *(Amended 2026-12-23 by PR #390: both document counts include Owner documents only.)*

**Payments — Ledger**
- **FR-009**: The system MUST return paginated ledger entries (charges and payments) sorted by date descending.
- **FR-010**: The system MUST support optional filtering of ledger entries by `startDate`, `endDate`, `type`, and full-text `search` across description and document number.
- **FR-011**: Each ledger entry in the response MUST include a `runningBalance` field reflecting the cumulative balance through that entry; the balance as of the most recent entry is therefore available as the `runningBalance` of the first item in a date-descending page.
- **FR-012**: The ledger response MUST support pagination via `page` (min 1) and `pageSize` (min 1, max 200, default 50).

**Payments — One-Time**
- **FR-013**: The system MUST expose `GET /payments/options` returning payment amount presets (current balance, next assessment, balance + next, credit balance) and the configurable card-fee policy (type, value, scope, surcharging enabled) for the payment screen.
- **FR-014**: The system MUST expose `POST /payments/intent`: given a gross `amount` and `method` (`card` or `ach`), compute server-authoritative fees, create a Stripe PaymentIntent with the gross/fee split stored in PaymentIntent metadata, and return the `paymentIntentId`, `clientSecret`, `amount`, `fee`, and `total`. No raw card or bank data is accepted at this or any endpoint.
- **FR-015**: The system MUST expose `POST /payments/one-time/confirm`: given a confirmed `paymentIntentId`, retrieve the intent from Stripe, record an immutable `PaymentTransaction`, and — for card — write the ledger payment entry and issue a receipt immediately (Succeeded); ACH is recorded as Pending and its ledger entry is deferred until the settlement webhook arrives.
- **FR-016**: Successful one-time payment confirmation MUST return `transactionId`, `status`, `grossAmount`, `feeAmount`, `total`, `maskedMethod`, and (for settled card) a `confirmationNumber` and `receiptId`.
- **FR-016a**: The system MUST expose `GET /payments/transactions` (paginated, limit/offset) returning the resident's payment history with masked methods and transaction status. The system MUST expose `GET /payments/receipts/{id}` returning a durable receipt for a given transaction.

**Payments — Recurring**
- **FR-017**: The system MUST return the current recurring payment configuration (including masked vaulted method and next draft date/amount) via `GET /payments/recurring`.
- **FR-018**: The system MUST create or fully replace the recurring payment configuration via `PUT /payments/recurring`, accepting `amountType` (`assessment`, `balance`, or `fixed`), `draftDay` (1–28), a confirmed `setupIntentId` (Stripe SetupIntent returned by `POST /payments/recurring/setup-intent`), and `mandateAccepted: true`. No raw bank or card data is accepted; vaulted method details are resolved from Stripe.
- **FR-018a**: The system MUST expose `POST /payments/recurring/setup-intent` to create (or reuse) the resident's Stripe customer and return a SetupIntent `clientSecret` and `publishableKey` for the hosted Stripe Elements vault flow.
- **FR-019**: When `amountType` is `fixed`, the system MUST require a non-null, positive `fixedAmount`.
- **FR-020**: The system MUST cancel the recurring payment (set status to `inactive`) via `DELETE /payments/recurring` while retaining the record for audit history.
- **FR-021**: The system MUST return draft history (paid, scheduled, failed) via `GET /payments/drafts` using limit/offset pagination; the default window covers up to 12 months.

**Property**
- **FR-022**: The system MUST return the full property record associated with the authenticated resident's account via `GET /property`.
- **FR-023**: The system MUST return the owner's contact information and notification preferences via `GET /property/owner`.
- **FR-024**: The system MUST support partial updates to the owner record (firstName, lastName, ownerName2, email, phone, mailingToProperty, mailingAddress, paperlessStatements, smsReminders) via `PATCH /property/owner`. *(Superseded in part by 019 FR-C6, PR #102: a new `email` applies only after `POST /property/owner/email/confirm` with the code sent to that address and, since 042 FR-015 (PR #492), the account's current password. Text fields are length-capped and the phone is stored as E.164; see `specs/016-security-hardening/contracts/owner-profile-and-platform.md`.)*
- **FR-025**: The system MUST return mailing address change history in reverse chronological order via `GET /property/address-history`.
- **FR-026**: The system MUST return all directory visibility fields for the resident's account via `GET /property/directory-fields`.
- **FR-027**: The system MUST allow toggling the `shared` flag on individual directory fields by key via `PATCH /property/directory-fields/{key}`.
- **FR-028**: The system MUST return HTTP 404 when an unknown directory field key is patched.

**Community — Announcements**
- **FR-029**: The system MUST return published announcements with pagination, pinned ones first and then in reverse chronological order *(amended by 040)*, supporting optional filters for `category` and `pinned`.
- **FR-030**: The system MUST return a single announcement by id, returning HTTP 404 for unknown ids.

**Community — Polls**
- **FR-031**: The system MUST return the active community poll with options, percentages, total votes, and a closing label, or HTTP 204 if no active poll exists.
- **FR-032**: The system MUST record a resident's vote by option index (zero-based), update and return recalculated percentages, and return HTTP 409 if the resident has already voted.

**Community — Violations**
- **FR-033**: The system MUST return violations for the authenticated resident's property, open ones first and then newest first *(amended by 041, PR #479)*, with optional filters for `status` and `category`, and pagination support.

**Community — Events**
- **FR-034**: The system MUST return published community calendar events *(040)* sorted by date ascending, with optional filters for `category` (repeatable), `startDate`, and `endDate`.
- **FR-035**: The system MUST record an RSVP (attending true/false) for an event via `POST /community/events/{id}/rsvp`, returning HTTP 204 on success and HTTP 404 for unknown event ids. *(Amended 2027-01-01 by PR #471, 040 US4: an event that doesn't ask for answers, or has started, returns HTTP 409 `RSVP_CLOSED`.)*

**Community — Documents**
- **FR-036**: The system MUST return HOA documents pinned-first then by effective date descending, with optional filters for `category`, `pinned`, and full-text `search` across document name, and pagination support. *(Amended 2026-12-23, 033 FR-010: Owner documents only. Text inside documents is searched through `POST /documents/search`, spec 033.)*
- **FR-037**: The system MUST return a pre-signed download URL (valid for 5 minutes) and `expiresAt` timestamp for a document by id, returning HTTP 404 for unknown ids and, since 033 (FR-010), for documents that aren't open to owners.

**Test Data Seeder**
- **FR-038**: The system MUST provide a seed command that can be run in the local development environment to populate the database with representative test data covering every domain (auth, payments, property, community).
- **FR-039**: The seeder MUST create at least two test resident accounts with documented, human-readable email addresses and passwords so developers can log in immediately without looking up credentials.
- **FR-040**: The seeder MUST create a complete property record and owner record for the primary test resident, including all required fields from the API contract.
- **FR-041**: The seeder MUST create at least 12 months of ledger history for the primary test resident, including Regular Assessment charges, Payment entries, at least one Late Fee, and at least one Finance Charge.
- **FR-042**: The seeder MUST create a recurring payment configuration with ACH details for the primary test resident.
- **FR-043**: The seeder MUST create draft history entries covering all three statuses: paid, scheduled, and failed.
- **FR-044**: The seeder MUST create at least three violations for the primary test resident's property, spanning multiple categories (e.g., Landscape, Parking, Maintenance) and including both open and closed statuses.
- **FR-045**: The seeder MUST create at least five announcements for the community, covering all four categories (Board, Maintenance, Events, Emergencies), with at least one pinned announcement.
- **FR-046**: The seeder MUST create one active community poll with at least two options and a non-zero total vote count.
- **FR-047**: The seeder MUST create at least six calendar events spanning past, current week, and future dates, covering multiple event categories (Board, Amenity, Social, Maintenance), with at least one RSVP-enabled event.
- **FR-048**: The seeder MUST create at least five HOA documents across multiple categories (Forms, Rules, Governing, Budgets, Minutes), with at least one pinned document. For each document record the seeder MUST upload a corresponding small placeholder file (e.g., a minimal PDF or `.txt` file) to the MinIO bucket so that pre-signed download URLs resolve successfully end-to-end.
- **FR-049**: The seeder MUST create community expense breakdown entries covering at least four expense categories for the dashboard chart.
- **FR-050**: The seeder MUST be idempotent — running it multiple times against the same database must not create duplicate records.
- **FR-051**: The seeder MUST be restricted to the local `Development` and deployed `Dev` environments and MUST refuse to run in staging or production, returning a clear error message if invoked anywhere else. *(Amended by PR #35, 009 FR-004a: `Dev` added.)*
- **FR-052**: The seeder MUST be executable via `dotnet run -- --seed` from the API project directory. When this flag is present the process seeds the database and exits without starting the HTTP server. Normal `dotnet run` starts the API. In `Development` and `Dev` it also applies migrations and seeds idempotently before serving (`Startup` config section, `StartupOptions`; PR #14, PR #35). By default it never seeds in Test, Staging or Production.

### Key Entities

- **User / Resident**: Represents an authenticated portal user. Identified by UUID (ASP.NET Core Identity `ApplicationUser` extending `IdentityUser` with `firstName`, `lastName`). A user may be linked to **one or more** properties via a `UserProperty` join table. The currently active property is encoded as a `propertyId` claim in the JWT. `initials` is derived server-side.
- **UserProperty**: Join table linking a `User` to a `Property`. Fields: `userId` (FK → ApplicationUser), `propertyId` (FK → Property), `linkedAt` (timestamp). Enables multi-property ownership.
- **RefreshToken**: Server-side record of an issued refresh token. Fields: `id`, `userId` (FK → ApplicationUser), `token` (opaque string, hashed at rest), `expiresAt`, `createdAt`, `revokedAt` (nullable), `sessionStamp` (nullable, 042). Revoked (`revokedAt` set) on logout, property switch, mode switch, and password change or reset (042); deleted and replaced on each refresh exchange.
- **Property**: Represents a single HOA-managed parcel. Contains account number, community association, physical address, lot/section details, assessment schedule, and financial rate configuration.
- **Owner**: Contact and preference record linked to a property. Includes name(s), email, phone, mailing preference, notification preference flags, voting rights, Stripe customer id (`stripeCustomerId`), SMS/email alert opt-in flags (`alertSmsOptIn`, `alertEmailOptIn`, both default OFF), and an E.164 alert phone number (`alertPhone`) used for SMS alert delivery.
- **AddressHistory**: Immutable log of mailing address changes for a property. Each entry records the event type (created, change), address string, and date.
- **DirectoryField**: A named field (e.g., phone, email) with a resident-controlled visibility flag (`shared`) determining whether it appears in the community directory.
- **LedgerEntry**: An append-only accounting record with a date, document number, description, charge/payment amounts, running balance, entry type (RegularAssessment, Payment, LateFee, FinanceCharge, Refund, Reversal, Chargeback, ReturnedPaymentFee, Credit, Adjustment), a monotonic per-property `Sequence` as the authoritative balance-recompute order key, a UTC `CreatedAt` timestamp, an optional GL `FundCode`, and an optional FK to the `PaymentTransaction` that produced it. Entries are never mutated or deleted; corrections use compensating entries.
- **RecurringPayment**: Configuration for a monthly auto-draft. Tracks amount type (assessment/balance/fixed), fixed amount when applicable, method, draft day, active/inactive status, processing fee, and vaulted payment-method references (Stripe `pm_…` id, display brand, last 4, card funding type). Also carries a FK to the active `PaymentAuthorization` (mandate) record. No raw or self-masked card/bank numbers are stored.
- **PaymentTransaction**: Immutable audit record for every payment attempt. Carries Stripe PaymentIntent and charge ids, gross amount and fee amount as two distinct fields, total, cumulative refunded amount, currency, status (Pending/Succeeded/Failed/PartiallyRefunded/Refunded/Disputed/DisputeLost/Returned), payment method type, card funding type, failure/return codes, recurring flag, idempotency key, settlement references (Stripe balance-transaction id, processor fee, payout id), and timestamps. Referenced by the ledger entries it produces.
- **WebhookEventInbox**: Durable record of each verified Stripe webhook event (event id, type, PII-scrubbed payload, processing status: Received/Processed/DeadLettered). Used for idempotent deduplication, retry on downstream failure, and dead-letter on exhausted retries.
- **OutboxMessage**: Transactional outbox record for alert and receipt dispatch (fire-after-commit, exactly-once delivery). Tracks kind (sms_alert, email_alert, receipt_email, variable_notice), owner id, transaction id, dedup key, payload JSON, status (Pending/Sent/Failed), attempt count, and last error.
- **PaymentAuthorization**: Immutable mandate record capturing the exact recurring-ACH authorization text and version, acceptance timestamp (UTC), resident IP address, user-agent, and agreed amount/draft-day terms. Retained at least two years after the schedule terminates (NACHA WEB-debit requirement). Includes a Stripe mandate id reference.
- **AlertConsent**: TCPA proof-of-consent record for SMS/email alert opt-in. Captures channel, action (opt_in/opt_out), consent text/version, source IP, and timestamp. Each opt-in or opt-out appends a new immutable row.
- **Receipt**: Durable payment receipt linked to a `PaymentTransaction`. Stores masked payment method (brand + last 4), confirmation number, gross amount, fee, total, issue timestamp, and a render model (JSON for PDF/HTML generation). Retrievable in the portal.
- **DraftEntry**: A historical or scheduled recurring draft event with date, source label, amount, and status (paid, scheduled, failed).
- **Announcement**: A community communication with a title, body, date, category, pinned flag, like/comment counts, author info, and optional image.
- **Poll**: A time-limited community question with options, per-option vote percentages, total vote count, and a closing label. Tracks which residents have voted.
- **Violation**: A compliance issue logged against a property, categorized (Maintenance, Landscape, Architectural, Parking, Noise, Other) with a status (open, closed).
- **CalendarEvent**: A community event with title, date, location, category, and RSVP-enabled flag. Tracks resident RSVPs.
- **HoaDocument** (formerly `HOADocument`): A community document record with name, category, effective date, file size label, pinned flag, and a reference to file storage. Spec 033 adds visibility, review, conversion and citation fields. Download URLs are short-lived. The C# entity class is named `HoaDocument` per PascalCase convention.
- **CommunityExpense**: A budget breakdown item with a label, display color, and dollar amount, used for the dashboard chart.

### Constitution Requirements *(mandatory when applicable)*

- **Tenant boundary**: All resident-facing data (property, ledger, violations, recurring payment, draft history, owner info, directory fields) is scoped to the authenticated resident's linked account and community. A resident may never read or write data belonging to a different account or community. *(Amended 2026-12-23: document search, connected AI apps and the document chat read across all of a person's communities, plus an Active parent's Owner documents and accepted rows open to owners; see 025 FR-012.)* The `communityId` field on the Property entity serves as the HOA tenant boundary for community-scoped content (announcements, events, documents, polls).
- **Authorization**: All endpoints except `POST /auth/login`, `POST /auth/register` and `POST /auth/refresh` (which authenticates with the refresh-token cookie; see contracts/README.md) require a valid Bearer JWT. *(Amended 2026-10-31: later specs add endpoints that authenticate another way: email verification (017), password reset by an emailed link (042), sign-out by the refresh-token cookie (042), the Stripe and Twilio webhooks by signature and the scheduler jobs and the settlement review endpoints by a shared secret (006, 018, 027, 033, 039, 040), the OAuth discovery, registration and token endpoints (034), invitation links (030), the browser telemetry proxy (005), and the e2e test-support endpoints, which are gated by a flag and a shared secret and blocked in Staging and Production (017 FR-A6, 020 FR-D11).)* Authorization is enforced server-side on every request. Frontend session checks are for UX only and not a security boundary.
- **Ownership and moderation**: Announcement content is authored by the HOA board or management; residents cannot create or edit announcements. Residents own their poll votes (one vote per poll per resident). RSVP records are owned by the resident. Owner contact updates are audited (address history is append-only).
- **API contract**: All responses follow the schema defined in `openapi.yaml`. Error responses use `{ code, message }`. Validation errors use `{ code, message, errors: [{ field, message }] }`. Pagination uses `page`/`pageSize` (not `limit`/`offset`) for the endpoints from `openapi.yaml`. *(Superseded in part by 019 FR-C2, PR #102: the announcements, violations, events and documents lists now take `limit`/`offset`, with `page`/`pageSize` as deprecated aliases. A 500 body also carries `correlationId`, 019 FR-C5.)* The payment-history lists added for 006 (`GET /payments/drafts`, `GET /payments/transactions`) use `limit`/`offset` (FR-016a, FR-021). All date fields use ISO 8601 date (`YYYY-MM-DD`) or date-time (`YYYY-MM-DDTHH:mm:ssZ`) formats. IDs are strings (format varies per entity per spec). No breaking changes to response shapes without a version increment.
- **API implementation and docs**: Endpoints are implemented as described in `openapi.yaml` with base path `/api/v1`. *(Amended 2026-10-31: `neko-hoa/api/openapi.yaml` was last updated in PR #10. For the payment, registration and refresh shapes changed by 006, 017 and 020, follow those specs' contracts.)* Swagger/OpenAPI UI is available only in the development environment and is disabled in staging and production. All endpoint operations must be documented with operationId matching the spec.
- **Database/runtime**: Database schema migrations are versioned and idempotent. Connection pooling is used to respect PostgreSQL connection limits. DbContext instances are short-lived (per-request). Startup migrations run automatically in the correct environment.
- **File storage**: HOA document files are stored in an object store (Cloudflare R2 in production, MinIO locally). Document metadata (name, category, effective date, pinned flag, file size label) is persisted in PostgreSQL. Pre-signed download URLs are generated on demand with a 5-minute expiry and are never stored.
- **Security and abuse controls**: Payment endpoints require rate limiting to prevent abuse. Sensitive payment input (card numbers, routing numbers, CVV) must never be logged in plain text. All authentication events (login, registration, logout, failed attempts) are recorded via **Serilog structured log output** (not a separate database audit table). Input validation is enforced on all request bodies.
- **Observability**: Errors are tracked via Sentry. Request traces include environment and release tags. Personally identifiable information and payment credentials are excluded from error payloads and trace data. Structured logging captures request outcomes and timing.
- **Accessibility**: This feature is a backend API; accessibility requirements apply to the consuming Angular frontend (WCAG 2.1 AA). The API must return clear, human-readable validation messages suitable for display to residents.
- **Quality gates**: New endpoint handlers require unit tests covering happy path, validation failure, and authorization failure. Integration tests using Testcontainers must verify database interactions. Test data must be isolated per test to allow safe parallel execution. Serilog is used for structured logging. PRs must be focused on a single vertical slice or have a documented rationale for cross-cutting scope.
- **Frontend testing**: Not in scope for this backend feature. The Angular frontend test suite (Jasmine/Karma, Angular Testing Library, Playwright) will be updated separately when the frontend is wired to these live endpoints.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: All backend API endpoints respond correctly for happy-path scenarios as verified by an integration test suite — no manual testing required to confirm contract compliance. This includes the original auth/dashboard/property/community endpoints and the additional Stripe payment endpoints (intent, confirm, setup-intent, recurring CRUD, webhooks, alert-preferences, transactions, receipts, statements) introduced by spec 006-stripe-payments.
- **SC-002**: Authentication round-trip (register → login → /me → logout) completes in under 500ms under normal load conditions.
- **SC-003**: The dashboard endpoint returns a complete, correctly structured response in under 300ms for a resident with up to 24 months of ledger history.
- **SC-004**: One-time payment submissions return a confirmation within 2 seconds under normal conditions.
- **SC-005**: All protected endpoints consistently return HTTP 401 for missing, expired, or tampered tokens — verified across all endpoint groups (auth, dashboard, payments, property, community).
- **SC-006**: All validation rules (required fields, enum values, numeric ranges, format patterns) are enforced server-side and return HTTP 422 with field-level error detail — no required-field bypass is possible. *(Paging on the four community lists is clamped instead, 019 FR-C2.)*
- **SC-007**: Paginated endpoints correctly apply `page`, `pageSize`, and filter parameters — no data leaks across pages or filter boundaries.
- **SC-008**: The backend can be run locally by any team member in under 5 minutes using a single command (e.g., `docker compose up` or equivalent), with seed data available for all endpoints.
- **SC-009**: A new developer can run the seed command on a fresh database and immediately authenticate as a test resident, view a populated dashboard, browse a ledger with at least 12 entries, and explore community content — all without any manual database manipulation.
- **SC-010**: The seed command completes in under 30 seconds on a standard developer machine and produces no errors on first run or on subsequent re-runs against an already-seeded database.

## Assumptions

- The Angular frontend (`neko-hoa`) was updated alongside this backend to use real API services (replacing the earlier `MockDataService` stubs). The frontend's service layer calls the API at the configured base URL (e.g., `http://localhost:5212/api/v1` locally — `neko-hoa/src/environments/environment.development.ts`).
- PostgreSQL is the primary data store, consistent with the existing project setup using Entity Framework Core 9 and Npgsql.
- A user may be linked to multiple properties (via a `UserProperty` join table). The JWT access token carries the active `propertyId` claim. The login response defaults to the user's first usable property (030 R11), or carries no property for a user with no usable home (030 FR-036a). Switching properties requires calling `POST /auth/switch-property` to obtain a new token pair.
- A single HOA community (Sakura Heights) is the initial target tenant. Multi-HOA isolation is designed into the data model but not required to be UI-accessible in this phase.
- Payment processing uses Stripe as the payment processor (see spec 006-stripe-payments for the full Stripe specification). The one-time payment flow uses a two-step Stripe PaymentIntent approach: `POST /payments/intent` creates the intent with server-authoritative fee metadata; the browser confirms it through the hosted Stripe Payment Element; `POST /payments/one-time/confirm` records the result. The recurring flow uses `POST /payments/recurring/setup-intent` to create a SetupIntent for vaulting the payment method, then `PUT /payments/recurring` to save the schedule. Card fees use a configurable model (flat convenience fee or percentage surcharge, scoped to credit-only or all cards, with per-jurisdiction enable/disable); ACH payments carry no processing fee. All fee parameters are configuration-driven per HOA, not hard-coded.
- Document file storage (pre-signed URLs) uses MinIO locally and Cloudflare R2 in production. MinIO is a required service in `docker-compose.yaml`; the download endpoint always generates real pre-signed URLs against the configured object store. No stub URL fallback exists.
- ASP.NET Core Identity is used for user account management and password hashing, consistent with existing tooling decisions.
- JWT access tokens have a default expiry of 15 minutes. A refresh token (opaque, stored in PostgreSQL with an expiry of 30 days) is issued alongside each access token. Clients exchange the refresh token, which the browser sends automatically as the HttpOnly `neko_refresh` cookie, for a new access token via `POST /auth/refresh` (020 FR-D1). Logout revokes the user's refresh tokens server-side (see FR-005 for what 042 changed); the short-lived access token expires naturally.
- The `initials` field on `CurrentUser` is derived server-side from the first character of `firstName` and `lastName` (e.g., "NB" for Nicholas Bonilla).
- The poll system supports one active poll per community at a time.
- Address history is append-only; the system creates a new entry whenever the owner's mailing address changes.
- The `fileSizeLabel` on HOADocument is a pre-formatted human-readable string (e.g., "2.4 MB") stored alongside the document metadata, not computed on every request.
- The test data seeder is a development-only utility and does not ship to staging or production builds. Its presence in the codebase is gated by an environment check, not by build configuration alone.
- Seeded test accounts use well-known, documented credentials (e.g., `resident@nekohoa.dev` / `Password1!`) that are committed to the repository's README or developer setup guide, since the seeder is strictly development-only.
- The seeder targets the "Sakura Heights" community (a `Communities` row named `Sakura Heights HOA`; since 025 its `communityId` is that row's GUID, and `SAKURA` survives only in account numbers such as `SAKURA-001`) and creates data consistent with the examples shown in `openapi.yaml`.
- A second test account (e.g., `resident2@nekohoa.dev`) may be seeded to enable testing of tenant isolation (i.e., that resident 1 cannot access resident 2's data).
