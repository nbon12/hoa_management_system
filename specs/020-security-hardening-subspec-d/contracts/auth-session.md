# Contract: Auth Session (cookie-based refresh) — Sub-Spec D

Supersedes `specs/016-security-hardening/contracts/auth-session.md` (SameSite and Path corrected against verified environment origins — see research.md D-R1). Access token remains a bearer held in memory by the SPA. **Breaking change** vs. today: `refreshToken` leaves the response bodies; refresh input moves from body to cookie. Frontend and backend ship atomically in one PR. These responses are **never** edge-cached (`Cache-Control: no-store`).

## POST /api/v1/auth/login
- **Auth**: anonymous; rate-limited (`auth` policy); per-account lockout applies (017-A FR-A4).
- **Request**: `{ email, password }`
- **Response 200**: `{ token, expiresAt, user }` **+** `Set-Cookie: neko_refresh=<token>; HttpOnly; Secure; SameSite=<config>; Path=/api/v1/auth; Max-Age=2592000`
- **Errors**: generic `INVALID_CREDENTIALS` (no enumeration; lockout not distinguishable).

## POST /api/v1/auth/refresh
- **Auth**: anonymous; refresh token read **only** from the `neko_refresh` cookie; request body empty. Requires `withCredentials` on the client.
- **CSRF**: when the request carries an `Origin` header (or, failing that, a `Referer`), it MUST match the resolved CORS allowlist/suffixes, including the local-Development localhost fallback; mismatch → `401` (generic). A request with neither header is treated as a non-browser client (tests, tooling) and allowed, since it cannot ride a victim's cookie jar.
- **Response 200**: `{ token, expiresAt, user }` + rotated `Set-Cookie` (strict one-time-use rotation preserved).
- **Errors**: `401 INVALID_REFRESH_TOKEN` **with cookie cleared** (`Max-Age=0`) on invalid/expired/rotated-away token or Origin mismatch.

## POST /api/v1/auth/logout
- **Auth**: anonymous; uses the bearer token when it is live (*changed by 042, PR #492*; it was bearer only).
- **Effect**: with a live access token, revoke the user's refresh tokens server-side **and** clear the cookie. Without one, revoke only the session of the `neko_refresh` cookie and clear the cookie, when the request passes the same Origin check as refresh. If it doesn't pass, nothing changes.
- **Response 204** in every case.

## Cookie / environment matrix
| Environment | Frontend origin | API origin | SameSite |
|---|---|---|---|
| Production | `nekohoa.com` | `api.nekohoa.com` | `Strict` (same registrable domain) |
| Dev | `dev.nekohoa.com` **and** `*.nekohoa-dev.pages.dev` preview origins (the pre-promotion smoke logs in from previews) | `api-dev.nekohoa.com` | `None` (preview origins are cross-site to the API) |
| Per-PR env | `pr-N.nekohoa-dev.pages.dev` | `nekohoa-api-pr-N-*.run.app` | `None` (cross-site) |
| Local Development | `localhost:4200` | `localhost:5212` | `Lax` |

`SameSite` is sourced from validated configuration (`Auth:RefreshCookie:SameSite`) per environment; `None` requires the Origin check above (always on) as CSRF defense.

## Client obligations
- Send `withCredentials: true` only on calls that set, read or clear the refresh cookie: the `/api/v1/auth/*` session calls and, since spec 030, `POST /api/v1/invitations/register`, which sets the cookie (`specs/030-company-administration/contracts/invitations-and-auth.md`).
- Attach the bearer token only to requests targeting `environment.apiBaseUrl` (FR-D4).
- Maintain the non-credential `neko_has_session` hint; only call refresh at startup when present (research D-R2).
