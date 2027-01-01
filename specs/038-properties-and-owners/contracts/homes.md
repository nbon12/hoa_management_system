# Contract: Homes

All routes start with `/api/v1/communities/{communityId}`. They need a signed-in user with `ManageHomes` in the community. Responses are `no-store`. Errors use `{ code, message, errors? }`.

| Refusal | Status |
|---|---|
| Not permitted, unknown community, or a home of another community: `FORBIDDEN` | 403 |
| Writing in an archived community: `COMMUNITY_ARCHIVED` | 409 |
| A field is wrong: `VALIDATION_ERROR` with `errors[].field` and `.message` | 422 |
| Too many writes: `RATE_LIMITED` | 429 |

## Home

`{ homeId, accountNumber, address, city, state, zip, ownerName, secondOwner, ownerEmail, monthlyDues, dueDay, retired, access }`. `access` is `HasAccess`, `Invited`, `InvitationExpired` or `NoResident`; the filter `noResident` includes `InvitationExpired`. `secondOwner` and `ownerEmail` are null when empty.

## Routes

| Route | Body and query | Answer |
|---|---|---|
| `GET /homes` | `search` (100 characters), `filter` = `current` (default), `noResident`, `invited`, `retired`; `sort` = `address` (default) or `owner`; `dir` = `asc` or `desc`; `limit` (default 25, at most 100), `offset` | `{ items: Home[], total, limit, offset, counts: { current, noResident, invited, retired }, canWrite }` |
| `GET /homes/{homeId}` | | `{ home: Home, canWrite, balance, autopay, openInvitations, sendsNow }`. `sendsNow` is false until the community is Active. `balance` is null unless the caller may see association financial data |
| `POST /homes` | `address`, `city`, `state`, `zip`, `ownerName`, `secondOwner?`, `ownerEmail?`, `monthlyDues`, `dueDay` | 201 `Home`. 409 `HOME_EXISTS` |
| `PATCH /homes/{homeId}` | any of the same fields; a field left out or null is unchanged, and `""` clears an optional one | 200 `Home`. 409 `HOME_EXISTS` |
| `POST /homes/{homeId}/retire` | | 200 `Home`. Repeating it changes nothing |
| `POST /homes/{homeId}/restore` | | 200 `Home`. Repeating it changes nothing |
| `POST /homes/import/check` | multipart, field `file` | 200 `ImportCheck` |
| `POST /homes/import` | the same | 201 `{ added }`. 422 `IMPORT_HAS_ERRORS` with `check: ImportCheck`, and nothing saved |
| `GET /homes/owner-invitations` | | `{ ready, noEmail, sendsNow }`: how many homes would be invited, how many have no resident and no owner email, and whether emails go out now |
| `POST /homes/owner-invitations` | `after?`: the `next` of the previous answer | `{ invited, leftOut: [{ homeId, address, reason }], next }`. Up to 50 homes a request; `next` is null at the end |

`ImportCheck`: `{ fileName, count, columns, preview: [{ row, values }], errors: [{ row, column, value, message }] }`. `row` is the number a spreadsheet shows. With any error, `count` is 0 and `preview` is empty. A file that can't be read at all is a 422 `VALIDATION_ERROR` on `file`.

Inviting one owner uses spec 030's `POST /residents/invitations`. It, saving a payment method and turning on autopay refuse a retired home with 409 `HOME_RETIRED`. `GET /payments/options` then has a `nextAssessment` of 0 and no `nextAssessmentDueDate`, and `GET /dashboard` has a null `balanceDueDate`.

## The file

The first row holds the column names, in any order and letter case: `Address`, `City`, `State`, `ZIP`, `Owner`, `Second owner`, `Owner email`, `Monthly dues`, `Due day`. `Second owner` and `Owner email` may be left out. Any other column is an error, so nothing is dropped silently. Blank rows are skipped but counted in row numbers. `Monthly dues` may have a dollar sign, and commas between thousands. `185,00` is an error, not 18,500. A ZIP code of 4 or 8 digits gets its first zero back, because spreadsheets drop it.
