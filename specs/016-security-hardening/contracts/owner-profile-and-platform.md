# Contract: Owner Profile & Platform Behaviors — Sub-spec C

## PATCH /property/owner (verified email change + input caps)
- **Auth**: authenticated; the owner is that of the caller's selected home (no id in the path), with the per-request resident check (030 FR-024g) preserved.
- **Request** (partial): `firstName?`, `lastName?`, `mailingAddress?`, `phone?`, `email?`
- **Validation** (FluentValidation): all string fields `MaximumLength` bounded; `phone` E.164; `email` well-formed. Privileged fields (e.g., voting rights) remain **non-editable** (no over-posting) — preserved and tested.
- **Email change**: if `email` changes, the new value does **not** take effect immediately. The endpoint initiates an `EmailVerification` (purpose=`email_change`) to the new address; the change applies only after `POST /property/owner/email/confirm` (`{ email, code }`, same user who asked) succeeds, at which point the login/identity store is synced when the signed-in login was the owner's previous address. A verified address that another account signs in with is refused with `409 EMAIL_IN_USE`. The PATCH response keeps the current `email` and reports the change as `pendingEmail`.
- **Errors**: consistent documented error shape.

## Pagination (all collection endpoints — C FR-C2)
- Collections accept `limit`/`offset` (constitution §4/§5) with a documented default and max: `1 ≤ limit ≤ 100`, `offset ≥ 0`. `Page`/`PageSize` are retained as **deprecated aliases** (mapped to limit/offset) for the existing frontend and are clamped identically.
- Out-of-range values are clamped or rejected with a validation error — never a server error, never a full-table scan.

## Error shape (deployed non-local — C FR-C5)
- Deployed non-local environments (incl. Dev) return `500 { code: "INTERNAL_ERROR", message: "An unexpected error occurred.", correlationId, detail: null }` with no type/stack/internals; `correlationId` is the trace ID (or the request identifier when tracing is off). Full detail only in local `Development` and server-side logs keyed by `correlationId`. Production unchanged.

## Security headers (C FR-C7)
- API responses carry the hardened baseline via repo-controlled app middleware: `X-Content-Type-Options: nosniff`, frame options, and `Strict-Transport-Security` where applicable. Asserted by test. (Frontend CSP is delivered separately via `neko-hoa/src/_headers`, copied to the build root by `angular.json` and stamped per deployment by `neko-hoa/scripts/stamp-headers.mjs`, enforcing — Sub-spec D, `specs/020-security-hardening-subspec-d/`.)

## Rate limiting (C FR-C3/FR-C4)
- Telemetry proxy limiter partitions by trusted-edge client identity (not the edge address). A global default limiter applies to endpoints without a specific policy, including anonymous registration.

## Observability (C FR-C1)
- All log sinks pass through the registered `TelemetryScrubbingEnricher`; configured sensitive fields (email, name, token, card/account numbers) are redacted in every emitted event. Asserted by an integration test that fails if the enricher is unregistered.
