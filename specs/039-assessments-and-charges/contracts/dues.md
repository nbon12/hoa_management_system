# Contract: Dues and charges

Routes under `/api/v1/communities/{communityId}` need a signed-in user with the capability named. Responses are `no-store`. Errors use `{ code, message, errors? }`. Amounts are dollars with two decimals, and dates are the community's, `yyyy-MM-dd`.

| Refusal | Status |
|---|---|
| Not permitted, unknown community, or a home or entry that isn't in it: `FORBIDDEN` | 403 |
| Writing in an archived community: `COMMUNITY_ARCHIVED` | 409 |
| Charging a retired home: `HOME_RETIRED` | 409 |
| The same check number and amount is on the home's ledger: `CHECK_RECORDED` | 409 |
| An online payment, an undo, or an entry already undone: `CANT_UNDO` | 409 |
| The `id` was already used for a different entry, so an earlier try was added: `ENTRY_ID_USED` | 409 |
| A field is wrong: `VALIDATION_ERROR` with `errors[].field` and `.message` | 422 |
| Too many writes: `RATE_LIMITED` | 429 |

## Balances and ledgers: `ViewAssociationData`

| Route | Query | Answer |
|---|---|---|
| `GET /balances` | `search` (100 characters); `filter` = `owes` (default), `paid`, `credit`, `all`; `sort` = `balance` (default) or `home`; `dir` = `desc` (default) or `asc`; `limit` (default 25, at most 100); `offset` | `{ items: BalanceRow[], total, limit, offset, counts: { owes, paid, credit, all }, totalOwed }` |
| `GET /balances/{homeId}` | `limit` (default 25, at most 100); `offset` | `{ homeId, address, ownerName, retired, balance, nextDues, canWrite, items: Entry[], total, limit, offset }` |

- `BalanceRow`: `{ homeId, address, ownerName, retired, balance, lastPayment, oldestUnpaid }`. `lastPayment` is the date of the newest payment that wasn't undone, refunded in full or taken back by the bank. `oldestUnpaid` is the charge date of the oldest charge with something unpaid. Both can be null.
- `Entry`: `{ id, date, description, type, charge, payment, balance, source, enteredBy, reason, undoes, undoneBy, canUndo }`. `source` is `automatic`, `online` or `person`. `enteredBy` and `reason` are null unless it is `person`. `undoes` and `undoneBy` are entry ids.
- `nextDues`: `{ date, amount }` of the next month to be charged, or null.

## Entries: `ManageCharges`

| Route | Body | Answer |
|---|---|---|
| `POST /balances/{homeId}/charges` | `{ id, amount, description, reason }` | 201 `{ entryId, balance }` |
| `POST /balances/{homeId}/credits` | `{ id, amount, description, reason }` | the same |
| `POST /balances/{homeId}/checks` | `{ id, amount, checkNumber, receivedOn }` | the same |
| `POST /balances/{homeId}/entries/{entryId}/undo` | `{ id, reason }` | the same |

`id` is a GUID the app makes when the form opens. Sending the same entry again answers with the one recorded, and adds nothing.

## The rule: `ManageDues`

| Route | Body | Answer |
|---|---|---|
| `GET /dues` | | `DuesSettings` |
| `PUT /dues` | `{ enabled, amount, days }`. `amount` and `days` may be null when `enabled` is false | `DuesSettings` |

`DuesSettings`: `{ lateFee: { enabled, amount, days, appliesFrom, firstPossible }, homes, monthlyTotal, canWrite }`. `appliesFrom` is the first charge date it covers, and `firstPossible` the first day one can be charged from now on; both are null when it is off. `homes` is the number of current homes with dues.

## For residents

| Route | Change |
|---|---|
| `GET /api/v1/payments/options` | `nextAssessmentDueDate` is the due day of the next month that isn't charged yet |
| `GET /api/v1/dashboard` | `balanceDueDate` is the charge date of the oldest unpaid charge when the home owes money, and otherwise the next due day |
| `GET /api/v1/property` | `lateFeeAmount` and `lateFeeGraceDays` are the community's rule, and 0 when it is off |
| Autopay previews and notices of the full balance | Include dues charged up to the draft date |

The ledger and statement routes of spec 006 are unchanged. They never carry a reason or a name.

## The job

`POST /api/v1/payments/jobs/post-dues` with `X-Scheduler-Secret` (401 without it). Answers `{ charged, lateFees, errors }`, with 503 when `errors` isn't 0, so that the scheduler tries again. Safe to repeat.
