# Screen inventory and navigation

Where each MVP screen lives and who sees it. The machine-readable version, with artboards and states, is [`design-map.json`](./design-map.json). When a chunk adds or moves a screen, it updates both.

**The server decides access.** The roles here say who is meant to see a screen. Hiding or locking a menu entry is only for clarity.

## Navigation by role

**New** entries are in bold, with the chunk that adds them. The board menu's data is in `neko-hoa/src/app/core/services/board-navigation.service.ts`, and the resident and company menus are in `neko-hoa/src/app/shell/`.

### Resident

| Group | Entries |
|---|---|
| – | Dashboard |
| Payments | Statement · One-time · Recurring |
| Property | Info · Owner · Directory · Architectural requests |
| Community | Announcements · Calendar (**answers to events**, M06) · Violations (**a violation opens on its own page**, M07) · Documents · Ask your documents · Connect your AI |

### Board mode

| Group | Entry | Community Manager | Board Member | Accountant |
|---|---|---|---|---|
| – | Add community | yes | locked | locked |
| – | My Communities, for people who serve in two or more | yes | yes | yes |
| – | **Community Home** (M10) | yes | yes | yes |
| Community management | Architectural Applications | yes | yes | locked |
| Community management | **Announcements and events** (M06, replaces the "Announcements" placeholder) | yes | yes | locked |
| Community management | **Violations** (M07) | yes | looks only | locked |
| Community management | Documents | yes | yes | locked |
| Community management | Ask your documents | yes | yes | yes |
| Community management | Community settings | yes | locked | locked |
| Finance | **Balances** (M04) | yes | looks only | looks only |
| – | Connect your AI | yes | yes | yes |

"Board Approvals", "AP Ledger", "Vendor Aging", "Vendor Management" and "Reports" come after the MVP. They keep their "soon" label, and the artboards leave them out.

### Community settings (side list, for Community Managers and Company Administrators)

Profile · Managers and memberships · **Homes** (M03) · **Residents** (M11, moved out of Managers and memberships) · **Dues and late fees** (M04) · Architectural review. The order is in `neko-hoa/src/app/features/community-settings/settings-registry.ts`.

### Company area (Company Administrators)

Portfolio · Add community · Company defaults · Company administrators · Connect your AI. Nothing is added. Homes and dues are inside each community's settings.

### Account menu (everyone who is signed in)

The initials in the top bar become a menu button: **Notification settings** (M09) · **Password** (M08) · Sign out. It replaces the "🔔 3" button, which signs people out today, and the separate "Sign out". **M08 builds the menu.** If M09 lands first, it builds the menu and M08 adds its entry.

The shell picks its side menu from the address, so each of these pages also has an address under `/app/company/`, as "Connect your AI" does. The account menu links to that one while the person is in the company area.

### Signed out

"Forgot password" on both sign-in pages opens **Forgot your password** (M08).

## Screens

| Chunk | Screen | Address | Flow | Artboard |
|---|---|---|---|---|
| M03 | Homes and owners | `…/settings/homes` | [Add homes](./flows.md#add-homes) | [homes](../../038-properties-and-owners/design/artboards/homes.html) |
| M03 | Add or edit a home | `…/settings/homes/new`, `…/settings/homes/:homeId` | [Add homes](./flows.md#add-homes) | [home-form](../../038-properties-and-owners/design/artboards/home-form.html) |
| M03 | Import homes | `…/settings/homes/import` | [Add homes](./flows.md#add-homes) | [homes-import](../../038-properties-and-owners/design/artboards/homes-import.html) |
| M04 | Balances | `/app/board/balances` | [Charge dues](./flows.md#charge-dues) | [balances](../../039-assessments-and-charges/design/artboards/balances.html) |
| M04 | A home's ledger | `/app/board/balances/:homeId` | [Charge dues](./flows.md#charge-dues) | [home-ledger](../../039-assessments-and-charges/design/artboards/home-ledger.html) |
| M04 | Dues and late fees | `…/settings/dues` | [Charge dues](./flows.md#charge-dues) | [dues-settings](../../039-assessments-and-charges/design/artboards/dues-settings.html) |
| M06 | Announcements and events | `/app/board/posts` | [Post news and events](./flows.md#post-news-and-events) | [posts](../../040-community-publishing/design/artboards/posts.html) |
| M06 | Write an announcement | `/app/board/posts/announcements/new` | [Post news and events](./flows.md#post-news-and-events) | [announcement-form](../../040-community-publishing/design/artboards/announcement-form.html) |
| M06 | Add an event | `/app/board/posts/events/new` | [Post news and events](./flows.md#post-news-and-events) | [event-form](../../040-community-publishing/design/artboards/event-form.html) |
| M06 | Calendar | `/app/community/calendar` | [Post news and events](./flows.md#post-news-and-events) | [resident-calendar](../../040-community-publishing/design/artboards/resident-calendar.html) |
| M07 | Violations | `/app/board/violations` | [Handle a violation](./flows.md#handle-a-violation) | [violations](../../041-violations-management/design/artboards/violations.html) |
| M07 | Record a violation | `/app/board/violations/new` | [Handle a violation](./flows.md#handle-a-violation) | [violation-form](../../041-violations-management/design/artboards/violation-form.html) |
| M07 | A violation | `/app/board/violations/:id` | [Handle a violation](./flows.md#handle-a-violation) | [violation-detail](../../041-violations-management/design/artboards/violation-detail.html) |
| M07 | Violations at my home | `/app/community/violations` | [Handle a violation](./flows.md#handle-a-violation) | [my-violations](../../041-violations-management/design/artboards/my-violations.html) |
| M07 | A violation, as the home's owner | `/app/community/violations/:id` | [Handle a violation](./flows.md#handle-a-violation) | [my-violation](../../041-violations-management/design/artboards/my-violation.html) |
| M08 | Forgot your password | `/forgot-password` | [Recover an account](./flows.md#recover-an-account) | [forgot-password](../../042-account-recovery/design/artboards/forgot-password.html) |
| M08 | Choose a new password | `/reset-password` | [Recover an account](./flows.md#recover-an-account) | [reset-password](../../042-account-recovery/design/artboards/reset-password.html) |
| M08 | Change your password | `/app/account/password`, `/app/company/account/password` | [Recover an account](./flows.md#recover-an-account) | [change-password](../../042-account-recovery/design/artboards/change-password.html) |
| M09 | Notification settings | `/app/account/notifications`, `/app/company/account/notifications` | [Post news and events](./flows.md#post-news-and-events) | [notification-settings](../../043-notification-settings/design/artboards/notification-settings.html) |
| M09 | Turn off these emails | `/unsubscribe` | [Post news and events](./flows.md#post-news-and-events) | [unsubscribe](../../043-notification-settings/design/artboards/unsubscribe.html) |
| M10 | Community home | `/app/board/home` | [Charge dues](./flows.md#charge-dues) | [board-home](../../044-board-overview/design/artboards/board-home.html) |
| M10 | My communities | `/app/board/communities` | [Set up a community](./flows.md#set-up-a-community) | [my-communities](../../044-board-overview/design/artboards/my-communities.html) |
| M11 | Portfolio | `/app/company/portfolio` | [Set up a community](./flows.md#set-up-a-community) | [portfolio](../../030-company-administration/design/artboards/portfolio.html) |
| M11 | Add community | `/app/company/communities/new`, `/app/board/communities/new` | [Set up a community](./flows.md#set-up-a-community) | [add-community](../../030-company-administration/design/artboards/add-community.html) |
| M11 | A community being set up | `…/settings/profile` | [Set up a community](./flows.md#set-up-a-community) | [community-setup](../../030-company-administration/design/artboards/community-setup.html) |
| M11 | Community settings: Profile | `…/settings/profile` | [Set up a community](./flows.md#set-up-a-community) | [community-profile](../../030-company-administration/design/artboards/community-profile.html) |
| M11 | Managers and memberships | `…/settings/managers-and-memberships` | [Set up a community](./flows.md#set-up-a-community) | [managers-and-memberships](../../030-company-administration/design/artboards/managers-and-memberships.html) |
| M11 | Residents | `…/settings/residents` | [Set up a community](./flows.md#set-up-a-community) | [residents](../../030-company-administration/design/artboards/residents.html) |
| M11 | Architectural review settings | `…/settings/architectural-review` | [Set up a community](./flows.md#set-up-a-community) | [architectural-review](../../030-company-administration/design/artboards/architectural-review.html) |
| M11 | Company defaults | `/app/company/defaults`, `/app/board/company-defaults` | [Set up a community](./flows.md#set-up-a-community) | [company-defaults](../../030-company-administration/design/artboards/company-defaults.html) |
| M11 | Company administrators | `/app/company/administrators` | [Set up a community](./flows.md#set-up-a-community) | [company-administrators](../../030-company-administration/design/artboards/company-administrators.html) |
| M11 | An invitation | `/invite` | [Set up a community](./flows.md#set-up-a-community) | [invitation](../../030-company-administration/design/artboards/invitation.html) |
| M11 | Company sign-in | `/company/sign-in` | [Set up a community](./flows.md#set-up-a-community) | [company-sign-in](../../030-company-administration/design/artboards/company-sign-in.html) |
| M11 | Signed in without a home | `/app/no-home`, `/app/not-live` | [Set up a community](./flows.md#set-up-a-community) | [no-home](../../030-company-administration/design/artboards/no-home.html) |

"…" stands for both `/app/board` (the active community) and `/app/company/communities/:communityId`.

M05 (payments), M12, M13 and M14 add no screen. The map says why.
