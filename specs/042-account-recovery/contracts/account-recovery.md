# Contract: Account recovery

Answers are `no-store`. Errors use `{ code, message, errors? }`. Every route uses the `auth` limit: too many requests get 429.

| Route | Who | Body | Answer |
|---|---|---|---|
| `POST /api/v1/account/password-reset/request` | Anyone | `{ email }` | 202 `{ status: "if_eligible_a_link_was_sent" }`, always the same and after 3 seconds |
| `POST /api/v1/account/password-reset/check` | Anyone with a link | `{ token }` | 200 `{ email }`, the account's address, when the link works |
| `POST /api/v1/account/password-reset` | Anyone with a link | `{ token, newPassword }` | 204. Clears the refresh cookie |
| `POST /api/v1/account/password` | Signed in | `{ currentPassword, newPassword }` | 200 `AuthResponse`, and a new refresh cookie, as sign-in answers |

| Refusal | Status |
|---|---|
| The link was never issued, or the account signs in with another address now: `RESET_LINK_INVALID` | 404 |
| The link was used, or the password was changed after it was sent: `RESET_LINK_USED` | 410 |
| The link is more than 1 hour old: `RESET_LINK_EXPIRED` | 410 |
| A field is wrong: `VALIDATION_ERROR`, with `errors[].field` one of `email`, `token`, `currentPassword`, `newPassword` | 422 |
| Too many wrong current passwords: `TOO_MANY_ATTEMPTS` | 429 |
| Not signed in, or the session ended: `UNAUTHORIZED` | 401 |

- The link is `<app>/reset-password#t=<token>`.
- The routes are under `account`, not `auth`, because the app renews an expired session for every route except those under `auth`.
- **Access tokens** have a new claim, `sst`, which ties them to the password. A token without it, or with an old one, is refused with 401 `UNAUTHORIZED` on every route that needs a session.
- `POST /api/v1/property/owner/email/confirm` (spec 019) also takes `currentPassword`. A wrong one is refused as in `POST /api/v1/account/password`.
- `POST /api/v1/auth/logout` also works without a live access token: it then ends the session of the refresh cookie.
- **End-to-end tests** read the newest link with `GET /api/v1/e2e/auth-codes`, as `resetLink`.
