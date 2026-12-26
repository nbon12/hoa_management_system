# Contract: Config-gated debug behavior (US3)

Verified by `HOAManagementCompany.Tests/Unit/Configuration/DebugGatingTests.cs` — exercises the resolution logic directly (`DevToolsOptions.ApplyEnvironmentDefaults` and `ObservabilityOptions.FromConfiguration`) across environments and config overrides; deterministic, no host/DB needed.

## Exception detail (`GlobalExceptionHandler`)

Response shape: `{ code, message, correlationId, detail }` (`correlationId` added by PR #102, 019 FR-C5). Only `detail` population is gated.

> *Amended 2026-12-25 by PR #102 (specs/019-security-hardening-subspec-c FR-C5): deployed `Dev` no longer returns exception detail, only a generic message and a correlation ID. DG-1 used to be populated, and the invariant in DG-4 used to cover only Production.*

| # | Environment | `DevTools:ExposeExceptionDetail` | Expected `detail` | Maps to |
|---|-------------|----------------------------------|-------------------|---------|
| DG-1 | `Dev` (deployed) | unset (default) | `null` | 019 FR-C5 |
| DG-2 | `Development` (local) | unset (default) | populated (`exception.ToString()`) | US3 #1 |
| DG-3 | `Production` | unset | `null` | US3 #2; SC-007 |
| DG-4 | `Production`, and any other environment except `Development` | `true` (attempted override) | `null` (hard invariant wins) | US3 #2; FR-009/SC-007; 019 FR-C5 |
| DG-5 | `Dev` | `false` (explicit) | `null` | FR-008 (config wins, safe direction) |

## SQL-text capture (`ObservabilityOptions.CaptureSqlText`)

| # | Environment | `Observability:CaptureSqlText` | Expected | Maps to |
|---|-------------|-------------------------------|----------|---------|
| DG-6 | `Dev` (deployed) | unset (default) | `true` (was `false` before fix) | US3 #1; SC-006 |
| DG-7 | `Production` | unset | `false` | US3 #2; SC-007 |
| DG-8 | any | explicit value | honored (explicit wins) | FR-008 |

## Invariants

- No `detail` or SQL text in `Production` by default (FR-009, SC-007).
- Enabling in `Dev` never bypasses existing sensitive-data exclusion (`ScrubbedKeys`); secrets/PII stay redacted.
- Audit: `grep -rn "IsDevelopment()" HOAManagementCompany --include=*.cs` yields no remaining gate that *should* apply to deployed `Dev` (SC-006). Remaining hits, if any, are documented as genuinely Development-only.
