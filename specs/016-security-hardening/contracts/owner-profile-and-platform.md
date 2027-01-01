# Contract: Owner Profile & Platform Behaviors — Sub-spec C

## PATCH /property/owner (verified email change + input caps)
- **Auth**: authenticated; the owner is that of the caller's selected home (no id in the path), with the per-request resident check (030 FR-024g) preserved.
- **Request** (partial): `firstName?`, `lastName?`, `ownerName2?`, `email?`, `phone?`, `mailingToProperty?`, `mailingAddress?`, `paperlessStatements?`, `smsReminders?`
- **Validation** (FluentValidation): string lengths are capped (first and last name 100, second owner 200, email 254, mailing address 500); `phone` is accepted with common punctuation, or as a bare 10-digit North American number, and stored as E.164; `email` well-formed. Privileged fields (e.g., voting rights) remain **non-editable** (no over-posting) — preserved and tested.
- **Email change**: if `email` changes, the new value does **not** take effect immediately. The endpoint initiates an `EmailVerification` (purpose=`email_change`) to the new address; the change applies only after `POST /property/owner/email/confirm` (`{ email, code, currentPassword }`, same user who asked; the password since 042) succeeds, at which point the login/identity store is synced when the signed-in login was the owner's previous address. When the login would move, an address that another account signs in with is refused with `409 EMAIL_IN_USE`; when it stays put, a matching contact address is allowed. The PATCH response keeps the current `email` and reports the change as `pendingEmail`.
- **Errors**: consistent documented error shape.

## Pagination (collection endpoints — C FR-C2)
- Collections accept `limit`/`offset` (constitution §4/§5) with a documented default and max: `1 ≤ limit ≤ 100`, `offset ≥ 0`. `Page`/`PageSize` are retained as **deprecated aliases** (mapped to limit/offset) for the existing frontend and are clamped identically.
- As built (PR #102), this covers the resident announcements, violations, events and documents lists, with a default limit of 50. Other lists keep their own bounds: `GET /payments/ledger` keeps `page`/`pageSize` (max 200; out of range → `422`); `GET /payments/drafts`, `/payments/transactions` and `/payments/settlement-review` take `limit`/`offset` with a max of 200; lists that use the board `Paging` helper default to 25, with a max of 100.
- Out-of-range values are clamped or rejected with a validation error — never a server error, never a full-table scan.

## Error shape (deployed non-local — C FR-C5)
- Deployed non-local environments (incl. Dev) return `500 { code: "INTERNAL_ERROR", message: "An unexpected error occurred.", correlationId, detail: null }` with no type/stack/internals; `correlationId` is the trace ID (or the request identifier when tracing is off). Full detail only in local `Development` and server-side logs keyed by `correlationId`. Production unchanged.

## Security headers (C FR-C7)
- API responses carry the hardened baseline via repo-controlled app middleware: `X-Content-Type-Options: nosniff`, frame options, and `Strict-Transport-Security` where applicable. Asserted by test. (Frontend CSP is delivered separately via `neko-hoa/src/_headers`, copied to the build root by `angular.json` and stamped per deployment by `neko-hoa/scripts/stamp-headers.mjs`, enforcing — Sub-spec D, `specs/020-security-hardening-subspec-d/`.)

## Rate limiting (C FR-C3/FR-C4)
- Telemetry proxy limiter partitions by trusted-edge client identity (not the edge address). A request that isn't edge-verified is counted by its connection address. Behind the edge that is the proxy's address, so callers who aren't signed in can still share buckets until the edge secret is set (issue #269).
- A global default limiter (`RateLimiting:GlobalPermitsPerMinute`, default 600) applies to every endpoint without a named policy. It is keyed by signed-in user, else as the telemetry limiter is. Registration has the named `auth` policy (Sub-spec A). `/health`, unmatched routes, and the system paths that opt out (scheduler jobs, the Stripe and Twilio webhooks, OAuth discovery and tokens) aren't counted.

## Observability (C FR-C1)
- All log sinks pass through the registered `TelemetryScrubbingEnricher`; configured sensitive fields (email, name, token, card/account numbers) are redacted in every emitted event. Asserted by an integration test that fails if the enricher is unregistered.
