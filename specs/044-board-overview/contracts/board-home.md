# Contract: Board home

Both answers are `no-store`. Both need `ViewAssociationData`: an effective Community Manager, Board Member or Accountant.

| Refusal | Status |
|---|---|
| Not permitted, or no such community: `FORBIDDEN` | 403 |
| Archived: `COMMUNITY_ARCHIVED` | 409 |

## `GET /api/v1/communities/{communityId}/overview`

`{ id, communityName, legalName, county, formationDate, managementStartDate, description, status, homes, retiredHomes }`

- `homes` is how many current homes there are. An empty profile field is null. Dates are `yyyy-MM-dd`.
- `status` is `Onboarding` or `Active`.

## `GET /api/v1/board/metrics?communityId=&surface=`

From spec 025. `surface` is `CommunityHomeHero`, `WorkProcessed` or `CommunityMetrics`; `limit` and `offset` as everywhere.

`{ items: [{ id, label, definitionText, value, detail, status, emphasis, link }], total, limit, offset }`

- `link` is new: `{ label, path }`, an address inside the app, or null.
- `status` is `Ok`, `Watch` (not used yet) or `Unavailable`. When it is `Unavailable`, `value` is "Not available" and `detail` says why.
- Numbers the caller may not see are left out, and `total` doesn't count them.
- Amounts are in dollars with cents. Shares are whole percentages, and "Under 1%" or "Over 99%" when rounding would say none or all.

## The numbers

V is `ViewViolations` and A is `ViewArchitecturalApplications` (both: Community Managers and Board Members). The others need nothing more.

### Needs attention (`CommunityHomeHero`)

| Id | Label | Counts | Detail | Link | Role |
|---|---|---|---|---|---|
| `violations-overdue` | Overdue violations | Open violations whose fix-by date is before today | | `/app/board/violations` | V |
| `violations-says-fixed` | Reported fixed by the owner | Open violations whose owner last answered that it is fixed | | `/app/board/violations` | V |
| `applications-open` | Open applications | Architectural applications that aren't closed, also those with a decision to record | The earliest due date | `/app/board/architectural` | A |
| `homes-owing` | Homes that owe money | Homes with a balance above zero, also retired ones | The total | `/app/board/balances` | |

### Done in the last 30 days (`WorkProcessed`)

| Id | Label | Counts | Role |
|---|---|---|---|
| `payments-received` | Payments received | Payments on the ledgers, dated in the last 30 days, that weren't returned, disputed, refunded in full or undone | |
| `late-fees-charged` | Late fees charged | Late fees dated in the last 30 days that weren't undone | |
| `violations-recorded` | Violations recorded | Violations recorded in the last 30 days, open or closed | V |
| `violations-closed` | Violations closed | Violations closed in the last 30 days that are still closed | V |
| `applications-decided` | Applications decided | Applications approved or denied in the last 30 days, by vote or by the community's rule for late reviews | A |
| `announcements-published` | Announcements published | Announcements residents could start to read in the last 30 days, without the removed ones | |

### Community numbers (`CommunityMetrics`)

`late-30` and `late-60` link to `/app/board/balances`, and `violations-open` to `/app/board/violations`.

| Id | Label | Value | Detail | Not available when | Role |
|---|---|---|---|---|---|
| `dues-this-month` | Dues collected this month | The paid share of the dues charged for this month | "January: $555.00 of $740.00" | No dues were charged for this month | |
| `dues-last-month` | Dues collected last month | The same for last month | The same | No dues were charged for last month | |
| `late-30` | Homes more than 30 days late | The share of current homes with a charge dated more than 30 days ago that isn't paid in full | "3 of 142 homes · $555.00" (what is left of those charges) | There are no current homes | |
| `late-60` | Homes more than 60 days late | The same for 60 days | The same | The same | |
| `autopay` | Homes on autopay | The share of current homes with active autopay | "40 of 142 homes" | The same | |
| `resident-accounts` | Homes with a resident account | The share of current homes that at least one account is linked to | The same | The same | |
| `violations-open` | Open violations | How many are open | | – | V |
