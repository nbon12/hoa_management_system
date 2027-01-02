# Patch notes

What changed on `main`, written for the next agent or developer. **Newest first.** Each entry says what a merge changed in behavior, contracts, data or shared UI pieces, which older assumptions it overturns, and what it left open. For the full story, follow the spec link.

**Adding an entry:** when you merge a feature or a behavior-changing fix, add an entry at the top in the same PR. Keep it to what someone working nearby needs to know. Use the date of the merge and link the PR.

---

## 2027-01-02 · Production environment, part 4: promotion (046) · [#526](https://github.com/nbon12/hoa_management_system/pull/526)

Spec: [046](../specs/046-production-environment/spec.md). Finishes [#444](https://github.com/nbon12/hoa_management_system/issues/444). Production is ready to be created, and switched off.

**Behavior and contract changes**

- `prod-promote.yml` runs each day and stops at once, without an error, unless `PROD_OPS_AUTOMATED` is `on`. Then it promotes the newest commit that ran for a day without a failure after it. How it works, and what it reads, is in `infra/README.md`.
- **Only `prod-promote.yml` and `prod-backup.yml` may reach Production.** `.github/scripts/assert-prod-guarded.py` fails a pull request that adds another way.
- **A migration must leave the version before it working.** A version that is rolled back runs on the new tables.
- The promotion takes its 24 hours from Staging, which doesn't exist. nbon12 can name Dev with `PROD_SOAK_ENVIRONMENT`.
- The promotion reads the names of the jobs "Deploy to Dev" and "Apply (dev)", and the artifact `image-digest` of the CI run on `main`, so change them there too. An image from before this merge has no digest and isn't promoted.

**Open follow-ups**

- A card payment in Production can only be tried once its Stripe keys are there. The end-to-end journey pays by test card on Dev with the same image.

---

## 2027-01-02 · Production environment, part 3: backup and restore (046) · [#525](https://github.com/nbon12/hoa_management_system/pull/525)

Spec: [046](../specs/046-production-environment/spec.md), US4. Part of [#444](https://github.com/nbon12/hoa_management_system/issues/444).

**Behavior and contract changes**

- `prod-backup.yml` backs up Production each day, and stores a backup only after it was restored and compared. It is off until the repository variable `PROD_BACKUPS` is `on`.
- A pull request that changes migrations, entities or the seed gets the check **Restore rehearsal**: seeded data is backed up and restored, every row is compared, and the API starts as Production on the copy.

**Shared pieces to reuse**

- `scripts/ops-log.sh` comments on the ops log, and says the same thing twice in a row only once.
- `scripts/db-backup.sh` and `scripts/db-restore.sh` work on any database of the application.

**Open follow-ups**

- Uploaded documents in Cloudflare R2 have no backup.

---

## 2027-01-02 · Production environment, part 2: its infrastructure (046) · [#524](https://github.com/nbon12/hoa_management_system/pull/524)

Spec: [046](../specs/046-production-environment/spec.md). Part of [#444](https://github.com/nbon12/hoa_management_system/issues/444). Nothing applies `infra/environments/prod` yet.

**Behavior and contract changes**

- `infra/environments/prod` defines Production. Its cloud account accepts GitHub Actions only from a job on `main` in the GitHub Environment `prod`. Dev's still accepts every job of the repository.
- **The edge rule is no longer in OpenTofu.** `scripts/edge-rule.sh` sets each environment's own rule after an apply, so Dev and Production can share a Cloudflare zone. `enable_edge_auth_rule` and `scripts/edge-rule-permission.sh` are gone. The token still needs the two permissions of [#269](https://github.com/nbon12/hoa_management_system/issues/269).

**Shared pieces to reuse**

- The module can set up email: `ses_from_email`, with `ses-access-key-id` and `ses-secret-access-key` in `operator_secrets`. Only Production uses it. Dev's tests write to made-up addresses, so turning it on there would harm the sender's reputation ([#463](https://github.com/nbon12/hoa_management_system/issues/463)).
- A new plain setting of the API goes at the end of `local.plain_env` in `cloud_run.tf`. The setup job gets it too.

---

## 2027-01-02 · Production environment, part 1: the app in Production (046) · [#523](https://github.com/nbon12/hoa_management_system/pull/523)

Spec: [046](../specs/046-production-environment/spec.md). Part of [#444](https://github.com/nbon12/hoa_management_system/issues/444). Production still doesn't exist.

**Behavior and contract changes**

- As `Production`, the API applies migrations when it starts and holds only the management company and its defaults. Seed data and the test tools stay off there whatever the settings say.
- **The API refuses to start with a live Stripe key outside Production**, or with a live and a test key together. No environment has live keys today.
- In every environment, settings are checked before migrations and seed data run. A bad setting used to stop the API only after them.
- `npm run build:production` builds the web app for Production. It takes the Stripe publishable key from `STRIPE_PUBLISHABLE_KEY` and fails without it. `npm run build` is unchanged.

**Shared pieces to reuse**

- `DevToolsOptions.KeepsEmailedCodes` decides whether emailed codes are kept for the end-to-end tests. `ProductionStartTests` starts the API as Production on an empty database.

---

## 2027-01-02 · Production safety, part 4: error reports from the browser (005) · [#521](https://github.com/nbon12/hoa_management_system/pull/521)

Spec: [005](../specs/005-otel-aspire-observability/spec.md), FR-032. Part of [#442](https://github.com/nbon12/hoa_management_system/issues/442), finishes [#226](https://github.com/nbon12/hoa_management_system/issues/226).

**Behavior and contract changes**

- Errors in the app go to Sentry, without personal data. **It is off until the repository variable `SENTRY_WEB_DSN` is set**, which takes a Sentry project: see [#226](https://github.com/nbon12/hoa_management_system/issues/226).
- The browser's trace now reaches the API in every deployed environment. The `traceparent` header was never sent there, because OpenTelemetry compared the API's origin with the whole address of a request.
- `environment.*.ts` has `sentry`, and `neko-hoa/scripts/generate-build-id.mjs` also writes the commit and the DSN into `build-id.ts`.

**Shared pieces to reuse**

- `reportError(error)` in `neko-hoa/src/app/core/errors/error-reporting.ts` reports an error that you catch but didn't expect. Angular's `ErrorHandler` already calls it.
- `scrubText` takes email addresses, phone numbers and tokens out of a message.

---

## 2027-01-02 · Production safety, part 3: Sentry traces, and scrubbed browser telemetry (005) · [#519](https://github.com/nbon12/hoa_management_system/pull/519)

Spec: [005](../specs/005-otel-aspire-observability/spec.md), FR-023 and FR-031. Part of [#442](https://github.com/nbon12/hoa_management_system/issues/442).

**Behavior and contract changes**

- Sentry now gets the API's OpenTelemetry spans, which it never did before. Every environment with a Sentry DSN sends 20% of its requests (`Observability:SentryTraceSampleRatio`), without health checks. Set it to 0 to stop that.
- Nothing sent to Sentry has a query string.
- `POST /telemetry` redacts sensitive attributes, and cuts the query and fragment off addresses, before it passes browser spans on. It drops a payload it can't read, and still answers 202.

**Shared pieces to reuse**

- `OtlpTraceScrubber` applies the `ScrubbingPolicy` to an OTLP trace payload. In tests, `Otlp` builds one.

---

## 2027-01-02 · Production safety, part 2: rate limits per client behind Cloudflare (014) · [#518](https://github.com/nbon12/hoa_management_system/pull/518)

Spec: [014](../specs/014-post-deploy-hardening/spec.md), FR-002a. Part of [#442](https://github.com/nbon12/hoa_management_system/issues/442).

**Behavior and contract changes**

- Every environment made from `infra/modules/environment` has its own edge secret, `<env>-edge-secret`. The API gets it, and a Cloudflare rule adds it to requests for the API. From then on, signed-out callers are limited by their own address and no longer share one limit. An IPv6 client counts by its /64 network.
- Reports to Sentry no longer have request headers, except for a few harmless ones.
- **The rule isn't there yet.** The Cloudflare token needs two more permissions, which only nbon12 can add: see [#269](https://github.com/nbon12/hoa_management_system/issues/269). `infra-apply` creates the rule by itself once it can. Until then, limits work as before.
- Requests straight to a `*.run.app` address, such as the deploy checks and per-PR environments, still share the `unknown` limit, so it stays high on Dev.

**Open follow-ups**

- M14: a zone has one ruleset for this kind of rule. If Production uses the same zone as Dev, both hosts must go into one `cloudflare_ruleset`.

---

## 2027-01-02 · The MVP's proof: a new HOA from sign-up to its first payment (045) · [#515](https://github.com/nbon12/hoa_management_system/pull/515)

Spec: [045](../specs/045-mvp-acceptance/spec.md). Part of [#443](https://github.com/nbon12/hoa_management_system/issues/443).

**Behavior and contract changes**

- **Paying by card and setting up auto-pay work.** Both stopped with "Please try again", because Stripe now refuses to confirm before `elements.submit()` was called. Call it first wherever you confirm with Stripe's form. The unit tests' fake form now refuses too. If our API fails after Stripe has charged or saved a card, the page says so and retries only our part, so nobody pays twice.
- `neko-hoa/e2e/mvp-journey.spec.ts` sets up a new community, charges dues, pays by test card and runs the community, with no seeded community, home or person. It runs in every PR environment, and on Dev as `npm run e2e:mvp` **before a version is promoted**. If you change a label or a step it uses, change the journey in the same PR.
- `DELETE /e2e/cleanup` leaves test users who wrote in a history that is kept, such as a violation's. It failed on the first one, and then removed nobody.

**Shared pieces to reuse**

- `TEST_CARD`, `paymentElementFrame`, `fillCard` and `clickBelowCardForm` in `neko-hoa/e2e/helpers/stripe.ts` type a card into Stripe's form, and `postDues` in `helpers/accounts.ts` runs the dues job.
- A new table whose user can't be deleted needs a line in `E2ECleanupEndpoint`, or a test fails.

**Assumptions that no longer hold**

- The Dev deployment doesn't only read: each run leaves one archived "E2E Maple Row …" community.

---

## 2027-01-02 · Production safety, part 1: stored Stripe events without personal data (006) · [#514](https://github.com/nbon12/hoa_management_system/pull/514)

Spec: [006](../specs/006-stripe-payments/spec.md), FR-026 and FR-032a. Part of [#442](https://github.com/nbon12/hoa_management_system/issues/442).

**Behavior and contract changes**

- `WebhookEventInbox.Payload` holds only the fields that processing reads. **A handler that reads another field of an event, or a charge stamped with another metadata key, needs that name in `StripePayloadScrubber` too.** Without it the first try works, and the sweep's retry doesn't see the field.
- A declined or returned payment, a lost dispute, a failed auto-pay draft and an alert that couldn't be sent mark their request's trace as errored, with a code and no message. The answer is still 200.

**Shared pieces to reuse**

- `FailureSpans` marks the current trace as errored. In tests, `RequestSpanAsync(path)` waits for a request's span.

**Migration**

- `ScrubWebhookPayloads` cuts down the events stored so far, which can't be undone, and adds `WebhookEventInbox.PayloadScrubbed`. The reconcile job scrubs events that an older version stores during a deploy.

---

## 2027-01-02 · Company and community settings, part 3: the remaining company screens (030) · [#511](https://github.com/nbon12/hoa_management_system/pull/511)

Spec: [030](../specs/030-company-administration/spec.md). Finishes [#441](https://github.com/nbon12/hoa_management_system/issues/441) and [#251](https://github.com/nbon12/hoa_management_system/issues/251). Design: [screens.mjs](../specs/030-company-administration/design/screens.mjs).

**Behavior and contract changes**

- Add community, Company defaults, Company administrators, the invitation page and the company sign-in follow their designs. Nothing changed in what they do.
- Field labels no longer say "(required)". Only optional fields are marked, as in every other form. Tests that look for "County (required)" need "County".
- Buttons that take something away (archive, end, revoke, remove) are red.
- The architectural rules show time zones as "Eastern Time (New York)".

---

## 2027-01-02 · Company and community settings, part 2: set-up list, people and residents (030) · [#508](https://github.com/nbon12/hoa_management_system/pull/508)

Spec: [030](../specs/030-company-administration/spec.md), FR-029 and FR-029a. Part of [#441](https://github.com/nbon12/hoa_management_system/issues/441). Design: [screens.mjs](../specs/030-company-administration/design/screens.mjs).

**Behavior and contract changes**

- While a community is Onboarding, its Profile starts with a set-up list. **Mark Active** is its last step, and no longer a button at the top of every section.
- **Residents** is a settings section of its own (`…/settings/residents`), next to Homes. It was at the end of Managers and memberships.
- The "Mark it Active" dialog says how many homes start being charged dues.

**Shared pieces to reuse**

- `CommunitySettingsContext.sectionPath('homes')` gives the address of a settings section in both areas.
- Stories for these screens are now under `Screens/Community settings`, so the design checks open them at phone and desktop width.
- M13: the list of homes in Residents is the table "Homes and their residents", and the buttons are "Mark Active" and "Appoint a manager", without the community's name.

---

## 2027-01-02 · Notification settings, part 3: turn emails off from the email (043) · [#512](https://github.com/nbon12/hoa_management_system/pull/512)

Spec: [043](../specs/043-notification-settings/spec.md), user story 4. Finishes [#439](https://github.com/nbon12/hoa_management_system/issues/439).

**Behavior and contract changes**

- Every email from the outbox, except notices about the account, ends with a link to the notification settings. One that people can turn off also has a link that turns that kind off without signing in, and the headers for the mail app's own "Unsubscribe" button.
- New public page `/unsubscribe#t=…`, and `POST /notifications/unsubscribe`, `…/check` and `…/one-click`.

**Shared pieces to reuse**

- The outbox adds these links when it sends, in `NotificationLinks`. Don't write them into an email's text.
- End-to-end tests read a working link as `unsubscribeLink` from `GET /e2e/auth-codes`.

---

## 2027-01-02 · Notification settings, part 2: the page (043) · [#507](https://github.com/nbon12/hoa_management_system/pull/507)

Spec: [043](../specs/043-notification-settings/spec.md), user stories 1 and 3. Part of [#439](https://github.com/nbon12/hoa_management_system/issues/439).

**Behavior and contract changes**

- "Notification settings" in the account menu, at `/app/account/notifications` and `/app/company/account/notifications`.
- Payment alerts moved there from the auto-pay page, which now links to them. `app-payment-alerts` is gone.

---

## 2027-01-02 · Company and community settings, part 1: what a community still needs, and a new portfolio (030) · [#506](https://github.com/nbon12/hoa_management_system/pull/506)

Spec: [030](../specs/030-company-administration/spec.md), FR-029a and FR-034. Part of [#441](https://github.com/nbon12/hoa_management_system/issues/441). Contracts: [community-settings.md](../specs/030-company-administration/contracts/community-settings.md), [company.md](../specs/030-company-administration/contracts/company.md).

**Behavior and contract changes**

- `GET /communities/{id}/settings` has `setup` while the community is Onboarding, and null otherwise: which set-up steps are done, which is next, and the numbers of homes, owners to invite and dues behind them. `sections` gained `residents`.
- `GET /company/communities` gives each community `homes` (without retired ones) and `nextStep`.
- The portfolio shows each community's homes and its next step, which opens the page where it is done. It has one filter at a time, and "No manager" is one of them. The community's name opens its settings.
- A community's documents open from a **Documents** button at the top of its settings in the company area. The link in the portfolio row is gone.

**Shared pieces to reuse**

- `CommunitySetup` in `HOAManagementCompany/Features/Company/CommunitySetup.cs` decides the steps. To add one, add it there. `SETUP_STEPS` in `neko-hoa/src/app/features/community-settings/setup-steps.ts` names them in the app.

---

## 2027-01-02 · Notification settings, part 1: API, and every sender follows it (043) · [#503](https://github.com/nbon12/hoa_management_system/pull/503)

Spec: [043](../specs/043-notification-settings/spec.md), user stories 1 to 3. Part of [#439](https://github.com/nbon12/hoa_management_system/issues/439). Contract: [notification-settings.md](../specs/043-notification-settings/contracts/notification-settings.md).

**Behavior and contract changes**

- `GET` and `PUT /account/notifications`: a person turns a kind of email on or off for one community, home or company. No screen uses them yet.
- `PUT /payments/alert-preferences` takes `?homeId=`, for a home that isn't the selected one. Payment alerts stay on the owner record, and nobody's choice changed.
- An email that was turned off while it waited in the outbox is deleted, not marked as failed.

**Shared pieces to reuse**

- **A new kind of email** needs an entry in `NotificationCatalogue`, or a test fails. If people can turn it off, pick the recipients with `NotificationPreferences.WhoWant` and mark the message with `AlertMessage.Optional`. It then shows on the settings page by itself.
- `IPostMailPreferences` and `IArcNotificationPreferences` are gone.

**Migration**

- `AddNotificationChoices`: new `NotificationChoices`.

---

## 2027-01-01 · Board home, part 3: My communities (044) · [#499](https://github.com/nbon12/hoa_management_system/pull/499)

Spec: [044](../specs/044-board-overview/spec.md), user story 4. Part of [#440](https://github.com/nbon12/hoa_management_system/issues/440) and [#180](https://github.com/nbon12/hoa_management_system/issues/180).

**Behavior and contract changes**

- My communities (`/app/board/communities`) lists every community a person serves in, 25 a page. It stopped at the first 25. Roles are in words, and a list that can't be loaded says so, where it used to say that there is no membership.
- Each community is now a link, `/app/board/home?community=<id>`, not a button.
- `GET /me/communities` and the count behind the "My Communities" menu entry leave out the Resident role, which gives no access to board mode.

---

## 2027-01-01 · Account recovery, part 3: the account menu and the Password page (042) · [#498](https://github.com/nbon12/hoa_management_system/pull/498)

Spec: [042](../specs/042-account-recovery/spec.md), user stories 2 and 3. Finishes [#438](https://github.com/nbon12/hoa_management_system/issues/438).

**Behavior and contract changes**

- The initials in the top bar open a menu with **Password** and **Sign out**. It replaces the "🔔 3" button, which signed people out, and the separate "Sign out".
- New page to change the password, at `/app/account/password` and, for the company area, `/app/company/account/password`.

**Shared pieces to reuse**

- **M09:** add "Notification settings" to `pages` in `neko-hoa/src/app/shell/account-menu.component.ts`, with a route under both `account/` and `company/account/`.
- End-to-end tests: `signOut(page)` in `neko-hoa/e2e/helpers/auth.ts`, and `provisionResident` and `emailedToken` in `neko-hoa/e2e/helpers/accounts.ts`, for a test that needs an account of its own.

---

## 2027-01-01 · Board home, part 2: the Community Home screen (044) · [#497](https://github.com/nbon12/hoa_management_system/pull/497)

Spec: [044](../specs/044-board-overview/spec.md), user stories 1 to 3. Part of [#440](https://github.com/nbon12/hoa_management_system/issues/440). Design: [screens.mjs](../specs/044-board-overview/design/screens.mjs).

**Behavior and contract changes**

- Community Home (`/app/board/home`) shows real numbers: what needs attention, how the community is doing, what was done in the last 30 days, and what the community is. Its title is the community's name, without "at a glance".
- It keeps the community in the address (`?community=`), so a reload opens the same one. A test that waits for the address must allow for that.
- A section that can't be loaded says so and has "Try again". It used to say "No metrics yet".
- `/app/board/metrics` leads to Community Home.

**Shared pieces to reuse**

- `app-metrics-section` shows one surface of numbers with its states, `app-glossary-panel` what they mean. The `metric-*` styles are in `neko-hoa/src/styles/_patterns.scss`.

---

## 2027-01-01 · Account recovery, part 2: the pages to get back in (042) · [#496](https://github.com/nbon12/hoa_management_system/pull/496)

Spec: [042](../specs/042-account-recovery/spec.md), user story 1. Part of [#438](https://github.com/nbon12/hoa_management_system/issues/438).

**Behavior and contract changes**

- "Forgot password" on both sign-in pages works. New public pages: `/forgot-password` and `/reset-password#t=…`.

**Shared pieces to reuse**

- `app-auth-card` in `neko-hoa/src/app/features/auth/auth-card.component.ts`: the frame of a page for someone who is signed out (M11).
- `app-new-password` and `newPasswordErrors` in `neko-hoa/src/app/shared/new-password.component.ts`: a new password typed twice, with "Show passwords" and the password rules.

---

## 2027-01-01 · Board home, part 1: API for the community's numbers and overview (044) · [#495](https://github.com/nbon12/hoa_management_system/pull/495)

Spec: [044](../specs/044-board-overview/spec.md), user stories 1 to 3. Part of [#440](https://github.com/nbon12/hoa_management_system/issues/440). Contract: [board-home.md](../specs/044-board-overview/contracts/board-home.md).

**Behavior and contract changes**

- `GET /board/metrics` now answers with 17 real numbers over its three surfaces. It was always empty. Each item gained `link` (`{ label, path }` or null). A number that can't be worked out has the value "Not available" (it was "—") and always a reason in `detail`.
- `GET /communities/{id}/overview` is new: the community's name, profile, status and number of homes. Community Managers, Board Members and Accountants may read it, unlike `…/profile`.

**Shared pieces to reuse**

- Add a number to `HomeMetrics.All` in `HOAManagementCompany/Features/Board/Home/HomeMetrics.cs`, and its query to `CommunityFigures`. Nothing else has to change.
- `BalancesService`: `SummaryAsync` (who owes, and the total), `UnpaidAsync` (the unpaid charges of each home that owes) and `KeptPayments` (payments that weren't taken back).

---

## 2027-01-01 · Account recovery, part 1: API to reset and change a password (042) · [#492](https://github.com/nbon12/hoa_management_system/pull/492)

Spec: [042](../specs/042-account-recovery/spec.md). Part of [#438](https://github.com/nbon12/hoa_management_system/issues/438). Contract: [account-recovery.md](../specs/042-account-recovery/contracts/account-recovery.md).

**Behavior and contract changes**

- `POST /account/password-reset/request`, `/account/password-reset/check` and `/account/password-reset`: a link by email that works once, for 1 hour. The answer to a request is the same for every address and comes after 3 seconds. `POST /account/password` changes the password of the person who is signed in. Nothing in the app links to them yet.
- Changing or resetting a password ends every other session at its next request, disconnects AI apps and voids open links.
- The Owner page asks for the current password to change the email address, and the old address is told when the sign-in moves. `POST /property/owner/email/confirm` takes `currentPassword`.
- The app renews an ended session for the signed-in routes under `/auth` too, such as switching homes. `POST /auth/logout` works without a live access token.

**Overturned assumptions**

- **An access token no longer works until it expires.** It has a claim, `sst`, that ties it to the account's password (`SessionStamp`), and each signed-in request looks the account up once to compare it. A token without the claim is refused, so every browser renews its session once after this release, without signing in again.
- A test that makes its own access token needs the claim: `Services.SessionStampClaim(userId)` in `HOAManagementCompany.Tests/Fixtures/TestSessions.cs`. The account has to exist.

**Shared pieces to reuse**

- Replace a password only through `PasswordService`, which ends the sessions in the same transaction. `RequireCurrentAsync` asks for the current one, with the sign-in lock.
- `AccountNotices` queues a security email that is tried every hour for a day.
- End-to-end tests read the newest link as `resetLink` from `GET /e2e/auth-codes`.

**Migration**

- `AddAccountRecovery`: new `PasswordResets`, and `SessionStamp` on `RefreshTokens`.

---

## 2027-01-01 · Dues and charges, part 4: screens for balances and a home's ledger (039) · [#489](https://github.com/nbon12/hoa_management_system/pull/489)

Spec: [039](../specs/039-assessments-and-charges/spec.md), user stories 3 and 4. Part of [#434](https://github.com/nbon12/hoa_management_system/issues/434). Design: [screens.mjs](../specs/039-assessments-and-charges/design/screens.mjs).

**Behavior and contract changes**

- The board workspace has a new page, **Balances** (`/app/board/balances`): what each home owes, with a search and the total. A home opens its ledger (`/app/board/balances/:homeId`).
- On the ledger, a Community Manager can add a charge, a credit or a check, and undo an entry that wasn't an online payment. Charges, credits and undos ask for a reason. Board Members and Accountants see the same pages without the buttons.

**Shared pieces to reuse**

- `neko-hoa/src/app/shared/money.ts` formats dollars, and a balance below zero.
- `neko-hoa/e2e/balances.spec.ts` charges a home as a manager and finds the charge on the resident's statement (M13).

---

## 2027-01-01 · Dues and charges, part 3: API for balances, ledgers and manual entries (039) · [#486](https://github.com/nbon12/hoa_management_system/pull/486)

Spec: [039](../specs/039-assessments-and-charges/spec.md), user stories 3 and 4. Part of [#434](https://github.com/nbon12/hoa_management_system/issues/434). Contract: [dues.md](../specs/039-assessments-and-charges/contracts/dues.md).

**Behavior and contract changes**

- `GET /communities/{id}/balances` lists what each home owes, with the total and the counts. `GET …/balances/{homeId}` is one home's ledger. Community Managers, Board Members and Accountants may read them. Retired homes are listed only while they have a balance.
- `POST …/balances/{homeId}/charges`, `/credits`, `/checks` and `/entries/{entryId}/undo` add entries. Community Managers only, with the new capability `ManageCharges`. Each entry keeps who made it, their name at the time and the reason. The reason and name are never sent to residents.
- An undo is a new, linked entry for the same amount in the other direction. `OpenCharges` leaves out both.
- The id of an entry comes from the app, so sending it twice adds it once.

**Shared pieces to reuse**

- `EntryService.ChargeAsync` is how to put a charge on a home's ledger, with its refusals, lock and log. Fines (M07) can build on it.
- `BalancesService.ListAsync` gives `counts.owes` and `totalOwed` for "Homes that owe money" (M10).

---

## 2027-01-01 · Dues and charges, part 2: a late fee, if the community wants one (039) · [#485](https://github.com/nbon12/hoa_management_system/pull/485)

Spec: [039](../specs/039-assessments-and-charges/spec.md), user story 2. Part of [#434](https://github.com/nbon12/hoa_management_system/issues/434).

**Behavior and contract changes**

- Community settings has a new section, **Dues and late fees** (`…/settings/dues`), for Community Managers and Company Administrators. `GET` and `PUT /communities/{id}/dues`. New capability `ManageDues`.
- The dues job adds one flat late fee for each month of dues that is still unpaid, in whole or in part, the chosen number of days after it was charged. A payment counts on the day it was made, also while it is clearing, and goes first to dues it is in time for, so one missed month never makes the later ones late. Statements still apply payments to the oldest charge first. It is off until someone turns it on.
- An autopay draft of the full balance never takes more than its notice announced (`RecurringPayments.NoticePeriod`, `NoticeGross`). What is added after the notice waits for the next draft, and the notice says so. A draft is announced 1 to 27 days ahead, whatever `VariableNoticeLeadDays` says. Dues that were held back this way get no late fee before the next draft (`LimitedOn`, `LimitedTo`).
- Turning it on, raising the fee or cutting the days never reaches back to dues that were already charged.
- `GET /property`: `lateFeeAmount` and `lateFeeGraceDays` are the community's rule, 0 when there is none. The property page says when there is no late fee. It lost the finance charge row and the "late fee timeline", which described charges nobody makes.

**Overturned assumptions**

- **`Property.LateFeeAmount`, `LateFeeGraceDays` and `FinanceChargeRate` decide nothing.** The rule is in `CommunityDuesSettings`. Drop the columns once no older revision runs.

**Shared pieces to reuse**

- `parseAmount` in `neko-hoa/src/app/shared/amount.ts` reads dollars as people type them.

---

## 2027-01-01 · The resident's statement shows the right balance, for the dates you choose · [#483](https://github.com/nbon12/hoa_management_system/pull/483)

Part of [#434](https://github.com/nbon12/hoa_management_system/issues/434).

**Behavior and contract changes**

- The Statement page (`/app/payments/statement`) showed the balance after the home's **oldest** entry, and its dates did nothing. It now reads `GET /payments/statements`, which already existed: the balance is the one at the end of the period, the dates work, and it opens on the last 12 months. Entries beyond the newest 100 are no longer missing.
- `PaymentsService.getLedger()` is gone from the app. Use `getStatement(from, to)`. `GET /payments/ledger` is unchanged, and the app no longer calls it.

---

## 2027-01-01 · Dues and charges, part 1: homes are charged every month (039) · [#481](https://github.com/nbon12/hoa_management_system/pull/481)

Spec: [039](../specs/039-assessments-and-charges/spec.md), user story 1. Part of [#434](https://github.com/nbon12/hoa_management_system/issues/434).

**Behavior and contract changes**

- New Cloud Scheduler job `nekohoa-payments-post-dues-<env>`, at 11:11, 13:11 and 21:11 UTC: `POST /payments/jobs/post-dues`. It charges each current home of each Active community its monthly dues on its due day, by the community's date, and catches up a missed month until the end of the next one. **Homes on Dev get real charges on their ledgers from now on.**
- `LedgerEntry.DuesMonth` names the month an entry charges. A unique index on home, type and month makes a second charge impossible. `Property.DuesFrom` is the first day dues can be due. It is set when a home is added, brought back or gets its first dues, and to the release date for homes that existed.
- `GET /dashboard`: `balanceDueDate` is the date of the oldest unpaid charge when the home owes money, and otherwise the next due day. `GET /payments/options`: `nextAssessmentDueDate` skips a month that is already charged, and is null in a community that isn't Active or for a home without dues.
- Previews and notices of a full-balance autopay include dues charged before the draft.
- The statement of unpaid assessments applies payments differently in two cases: money that was returned or refunded no longer pays for anything, so the dues it paid are unpaid again instead of showing as "Reversal"; and an entry that was undone is left out together with its undo.

**Overturned assumptions**

- A home's balance can change without a request. A test that runs the job must use a clock in the past, because the job charges every home in the shared database: start from `DuesTestBase`.

**Shared pieces to reuse**

- `OpenCharges.Of`: what is unpaid on a ledger. `DuesCalendar`: a home's next dues and since when it owes. `db.CommunityZoneAsync(id)` and `zone.DateAt(moment)`: a community's date.

**Open**

- The migration already has the columns and table of the next parts: who entered an entry, why, what it undoes, and the late fee rule. Nothing uses them yet.

---

## 2027-01-01 · Violations, part 4: the residents' screens (041) · [#488](https://github.com/nbon12/hoa_management_system/pull/488)

Spec: [041](../specs/041-violations-management/spec.md), user story 2. Finishes [#437](https://github.com/nbon12/hoa_management_system/issues/437), apart from fines.

**Behavior and contract changes**

- A resident opens a violation at `/app/community/violations/:violationId` and replies there with a message or photos. The address works for any home of theirs, selected or not.
- The residents' Violations page lost controls that did nothing: "Filter", "Export", "Rules", "Appeal a notice" and the summary cards.
- `CommunityService.getViolations` and the `Violation` model are gone. Use `ViolationsService`.

**Open follow-ups**

- Fines wait for the charge service of spec 039 (M04, [#434](https://github.com/nbon12/hoa_management_system/issues/434)). `Violation.FineAmount` is only set by seed code and isn't shown.

---

## 2027-01-01 · Violations, part 3: the managers' screens (041) · [#487](https://github.com/nbon12/hoa_management_system/pull/487)

Spec: [041](../specs/041-violations-management/spec.md), user stories 1 and 3. Part of [#437](https://github.com/nbon12/hoa_management_system/issues/437).

**Behavior and contract changes**

- Board menu: **Violations** (`/app/board/violations`), with a page to record one and a page for each. Board Members can look and see no buttons.

**Shared pieces to reuse** (`neko-hoa/src/app/shared/violations/`)

- `app-photo-input` takes photos in an `app-edit-form`. `shrinkPhoto` makes each one smaller and removes what a phone stores in it, such as the place.
- To show a private image, get it through the API and turn it into a `data:` address, as `ViolationsService.photo` does. The content policy blocks `blob:` addresses and storage links.

---

## 2027-01-01 · Violations, part 2: API to write, change the date, close, reopen and reply (041) · [#482](https://github.com/nbon12/hoa_management_system/pull/482)

Spec: [041](../specs/041-violations-management/spec.md), user stories 2 and 3. Part of [#437](https://github.com/nbon12/hoa_management_system/issues/437). Contract: [violations.md](../specs/041-violations-management/contracts/violations.md).

**Behavior and contract changes**

- Managers: `POST /communities/{id}/violations/{violationId}/messages`, `/fix-by`, `/close` and `/reopen`. Residents of the home: `POST /community/violations/{id}/replies`, with photos. Each adds one history entry with its author and emails the other side. Nothing in the app links to them yet.
- Changing the date, closing and reopening need the `version` that was opened, and answer `VIOLATION_CHANGED` if the owner replied since.

**Shared pieces to reuse**

- Change a violation only through `ViolationService`. It takes the next `Version` and writes the history entry together, and the database refuses a second entry for the same step.

---

## 2027-01-01 · Violations, part 1: API to record and read them (041) · [#479](https://github.com/nbon12/hoa_management_system/pull/479)

Spec: [041](../specs/041-violations-management/spec.md), user story 1 and the reading half of 2. Part of [#437](https://github.com/nbon12/hoa_management_system/issues/437). Contract: [violations.md](../specs/041-violations-management/contracts/violations.md).

**Behavior and contract changes**

- Violations no longer come only from seed code. `POST /communities/{id}/violations` records one with photos and emails the home's owner; `GET` lists and opens them. Community Managers record (`ManageViolations`), and Board Members read (`ViewViolations`). Nothing in the app links to it yet.
- `GET /community/violations/{id}` opens one for anyone linked to its home, selected or not. The list puts open ones first and gains `openCount`, `closedCount`, `ruleCited` and `overdue`.
- Photos come from the API (`…/photos/{photoId}`) after the same access check, never as a storage link: the app's content policy allows images only from itself.

**Shared pieces to reuse**

- `ViolationRules.IsOverdue(today)` and `ViolationRules.OwnerSaysFixed` for any count of violations, and `CommunityTime.Day` for the community's today.
- `ViolationPhotoStore.SaveWithAsync` stores files before the transaction and deletes those it didn't keep.

**Migration**

- `AddViolationHistory`: new `ViolationEvents` and `ViolationPhotos`, and `RuleCited` and `Version` on `Violations`. Existing violations have no history.

---

## 2027-01-01 · Homes and owners, part 5: retire a home and bring it back (038) · [#477](https://github.com/nbon12/hoa_management_system/pull/477)

Spec: [038](../specs/038-properties-and-owners/spec.md), user story 4. Finishes [#433](https://github.com/nbon12/hoa_management_system/issues/433).

**Behavior and contract changes**

- `POST /communities/{id}/homes/{homeId}/retire` and `/restore`. Retiring sets `Property.Status` to `retired`, cancels autopay (reason `home_retired`) and revokes open invitations, in one transaction. The ledger, owner and residents stay, and residents keep access.
- A retired home isn't in the Residents area or the neighbor directory, and isn't counted there. Its own page lists who still has access, and removes them. Sign-in picks a current home before a retired one. Inviting someone to it, saving a payment method or turning on autopay is refused with `HOME_RETIRED`.
- `GET /payments/options` has a next assessment of 0 and no due date for a retired home, and the page then offers only the balance and a custom amount. `GET /dashboard` has a null `balanceDueDate`, and the property page shows no assessment rules.

**Overturned assumptions**

- **Code that charges or counts homes must leave out retired ones** (`PropertyStatuses.Retired`). There is no global query filter, because their history must stay reachable.

---

## 2027-01-01 · Announcements and events, part 4: who is coming (040) · [#471](https://github.com/nbon12/hoa_management_system/pull/471)

Spec: [040](../specs/040-community-publishing/spec.md), user story 4. Finishes [#436](https://github.com/nbon12/hoa_management_system/issues/436).

**Behavior and contract changes**

- Residents answer "Going" or "Not going" on the calendar, and can see how many are going. An event that doesn't ask, or has started, refuses with `RSVP_CLOSED`.
- Editors see who is going, by name and home. People who are going are emailed when the time or place changes, or the event is removed.
- `GET /community/events` gains `attending`. `rsvpCount` is counted from the answers of people who are still residents. **`CalendarEvent.RsvpCount` is unused.** Drop the column once no older revision runs.

**Shared pieces to reuse**

- `db.Going()` in `PostVisibility`: the answers that count.
- `neko-hoa/e2e/posts.spec.ts` publishes as a board member and reads as a resident. M13 can start from it.

---

## 2027-01-01 · Homes and owners, part 4: invite the owners (038) · [#474](https://github.com/nbon12/hoa_management_system/pull/474)

Spec: [038](../specs/038-properties-and-owners/spec.md), user story 3. Part of [#433](https://github.com/nbon12/hoa_management_system/issues/433); settles [#271](https://github.com/nbon12/hoa_management_system/issues/271).

**Behavior and contract changes**

- Managers invite one owner, or every owner who needs it, from the Homes list. These are 030's resident invitations, so they wait until the community is Active. `POST /communities/{id}/homes/owner-invitations` takes 50 homes at a time and reports each owner it left out.
- Changing an owner's email revokes the open invitation to the old address (revoke reason `OwnerEmailChanged`).

**Overturned assumptions**

- Claim codes are for seed and development only. The production way to join a home is the resident invitation. Spec 017 FR-A1a and FR-A1b say so, and a test fails if other code issues one.

**Shared pieces to reuse**

- `InvitationService.RevokeForHomeAsync`, and the `confirm` argument of `CreateAsync`, which runs under the lock.

---

## 2027-01-01 · Announcements and events, part 3: emailing residents (040) · [#469](https://github.com/nbon12/hoa_management_system/pull/469)

Spec: [040](../specs/040-community-publishing/spec.md), user story 3. Part of [#436](https://github.com/nbon12/hoa_management_system/issues/436).

**Behavior and contract changes**

- An editor can have an announcement or event emailed to the community's residents when it comes out. Each person gets it once, at most 10 posts a community are emailed in 24 hours, and removing a post stops the emails that haven't gone out.
- **`OutboxDispatcher.DispatchPendingAsync` skips rows with a `PostId`,** so a mail to everyone never holds up a receipt. Those rows are sent by `DispatchPostsAsync`, from the open app in short turns and from a new job.
- New Cloud Scheduler job `nekohoa-community-send-posts-<env>`, at minutes 1 and 31: `POST /community/jobs/send-posts`. Scheduled posts appear in the app without it.

- Post mail that the provider certainly didn't take (`AlertSendResult.Unavailable`: a limit, a 503 or no connection) stays pending for up to five tries. It is sent with the AWS SDK's own retries off (`AlertMessage.SingleAttempt`), because those could deliver it twice. Every other message works as before.

**For M09 (043)**

- Replace `EveryoneWantsPostMail` with your own `IPostMailPreferences`. It filters the query that both the count and the sending use. Add your settings link to the footer in `PostMail.Render`.

**Assumptions**

- Dev delivers no email yet (#463). The messages are recorded as failed, and the list says so.

---

## 2027-01-01 · Announcements and events, part 2: the screens, and a resident calendar that works (040) · [#467](https://github.com/nbon12/hoa_management_system/pull/467)

Spec: [040](../specs/040-community-publishing/spec.md), user stories 1 and 2. Part of [#436](https://github.com/nbon12/hoa_management_system/issues/436).

**Behavior and contract changes**

- Board menu: **Announcements and events** (`/app/board/posts`) replaces the "Announcements" placeholder.
- The resident calendar, feed and dashboard show times in the community's time zone. Before, an evening event showed on the next day. The timeline lists every coming month; it was fixed to May to September 2026.
- The feed and calendar lost controls that did nothing: subscribe, read more, likes and comments. A community with no poll shows no poll card.
- `CalendarEvent` has `startsAt`, `timeZoneId` and `description`, and `Announcement` has `publishedAt` and `timeZoneId` in place of `date`. `date` on an event is now its day in the community.

**Shared pieces to reuse**

- `dayInZone`, `formatDayAndTimeInZone` and `zoneLabel` in `date-format.ts`.
- Projecting into `app-list-table`: give each `@if` **one** root element. Angular drops a block with two from its slot without a warning.

---

## 2027-01-01 · Announcements and events, part 1: API to write, schedule, publish and remove (040) · [#465](https://github.com/nbon12/hoa_management_system/pull/465)

Spec: [040](../specs/040-community-publishing/spec.md), user stories 1 and 2. Part of [#436](https://github.com/nbon12/hoa_management_system/issues/436). Contract: [posts.md](../specs/040-community-publishing/contracts/posts.md).

**Behavior and contract changes**

- Announcements and events no longer come only from seed code. `/communities/{id}/posts` lists, adds, changes and removes them, for Community Managers and Board Members (new capability `ManagePosts`). Nothing in the app links to it yet.
- `PublishedAt` decides what residents see: null is a draft, later than now is scheduled. Nothing has to run for a scheduled post to appear. **A test or seed that adds an event must set `PublishedAt`,** or residents don't see it.
- Residents get pinned announcements first. Resident and dashboard events carry `timeZoneId`, and the dashboard's "this week" starts at midnight in the community instead of in UTC.
- Removed posts stay in the table with `RemovedAt`.

**Shared pieces to reuse**

- `VisibleToResidents(now)`: every query that shows announcements or events to residents must use it.
- `CommunityTime.ForAsync(db, communityId)` reads and writes what a clock in the community shows, and knows when its day began.

**Migration**

- `AddPostPublishing`: additive columns on `Announcements`, `CalendarEvents` and `OutboxMessages` (`PostId`). Existing events become published from when they were created.

---

## 2027-01-01 · Homes and owners, part 3: import homes from a CSV (038) · [#468](https://github.com/nbon12/hoa_management_system/pull/468)

Spec: [038](../specs/038-properties-and-owners/spec.md), user story 2. Part of [#433](https://github.com/nbon12/hoa_management_system/issues/433).

**What changed**

- Managers import homes at `…/settings/homes/import`. `POST /communities/{id}/homes/import/check` returns a preview or the row errors, and `POST …/homes/import` checks the same file again and saves all of it or nothing. The server never keeps the file.
- The template is `neko-hoa/src/assets/homes-template.csv`. A test fails if its columns and the import's differ.

**Shared pieces to reuse**

- `Csv.Read` reads any CSV, with row numbers that match a spreadsheet, and `HomeImport.Decode` handles UTF-8 and Excel's Western encoding.

---

## 2027-01-01 · Homes and owners, part 2: screens to list, add and edit homes (038) · [#462](https://github.com/nbon12/hoa_management_system/pull/462)

Spec: [038](../specs/038-properties-and-owners/spec.md), user story 1. Part of [#433](https://github.com/nbon12/hoa_management_system/issues/433).

**Behavior changes**

- Community settings has a **Homes** section, in board mode and in the company area. Adding and editing a home are pages below it (`…/settings/homes/new`, `…/settings/homes/:homeId`).
- The Residents area of a community with no homes links to it, instead of saying that properties haven't been loaded.
- A resident's property page shows any due day ("the 22nd") and leaves the year built empty when it isn't known.
- A link styled as a button (`a.btn`) is no longer underlined.

**Shared pieces to reuse**

- `injectSettingsAddress()` says which community a settings page or a page below it is about, in board mode and in the company area.
- Name a screen's stories `Screens/…`, and the design checks open them, as they do `Patterns/…`.
- `ordinal` in `neko-hoa/src/app/shared/date-format.ts`.

---

## 2027-01-01 · Homes and owners, part 1: API to list, read, add and edit homes (038) · [#459](https://github.com/nbon12/hoa_management_system/pull/459)

Spec: [038](../specs/038-properties-and-owners/spec.md), user story 1. Part of [#433](https://github.com/nbon12/hoa_management_system/issues/433). Contract: [homes.md](../specs/038-properties-and-owners/contracts/homes.md).

**Behavior and contract changes**

- Homes no longer come only from seed code. `GET`, `POST` and `PATCH /communities/{id}/homes` list, add and edit them, for Community Managers and Company Administrators (new capability `ManageHomes`). Nothing in the app links to them yet.
- A home added this way has no lot, section or year built (empty, or 0), no late fee, and a directory that shares nothing. Its owner's email may be empty.
- An owner has one name on screen. It is stored in `FirstName` and `LastName`, split at the last space, and `LastName` is empty for a one-word name. Join the two with `HomeRules.OwnerName`.
- Company Administrators see a home's dues but never its balance (030 FR-003).

**Shared pieces to reuse**

- `HomeRules` holds the field rules, the address comparison and `NewHome`. Use `NewHome` wherever a home is created, so that it gets its owner and directory rows.
- `PropertyStatuses` names the two values of `Property.Status`.

---

## 2027-01-01 · Replying STOP turns SMS alerts off · [#461](https://github.com/nbon12/hoa_management_system/pull/461)

Spec: [006](../specs/006-stripe-payments/spec.md), US3 scenarios 7 and 8, FR-031. MVP chunk [#435](https://github.com/nbon12/hoa_management_system/issues/435); part 3 of [#277](https://github.com/nbon12/hoa_management_system/issues/277).

**Behavior and contract changes**

- New `POST /payments/webhooks/twilio/sms`: a signed STOP reply turns `AlertSmsOptIn` off for every owner with that phone and writes the `AlertConsent` opt-out. It answers 404 until `Twilio:AuthToken` and `Twilio:InboundSmsUrl` are set. **It is off everywhere today.**
- With no setup at all, a send that Twilio refuses because the recipient replied STOP (error 21610) turns the channel off the same way. A provider reports it with `AlertSendResult.OptedOut`.
- The outbox checks the opt-in again right before it sends a text, so one queued before a STOP isn't sent.
- `Twilio:AuthToken` no longer counts as sending auth when `Twilio:ApiKeySid` is set: startup then needs `Twilio:ApiKeySecret` too.
- `PUT /payments/alert-preferences` leaves a channel alone when the request leaves it out. The portal sends only what the resident changed, so a page opened before a STOP can't undo it.

**Assumptions**

- Turning alerts back on takes two steps. Twilio blocks the number until the person texts START, and the portal switch records fresh consent. START alone turns nothing on here, and the portal now says to text START first.

---

## 2027-01-01 · Declined cards, bank names and payouts are on record · [#457](https://github.com/nbon12/hoa_management_system/pull/457)

Spec: [006](../specs/006-stripe-payments/spec.md), US1 scenarios 2 and 3, FR-037. MVP chunk [#435](https://github.com/nbon12/hoa_management_system/issues/435); issue [#278](https://github.com/nbon12/hoa_management_system/issues/278).

**Behavior and contract changes**

- A declined one-time card is recorded as its own `Failed` transaction, from Stripe's webhook, and shows in payment history. Its `StripePaymentIntentId` is null (the intent is in `Metadata`), so a retry on the same intent is still recorded. A late failure event no longer turns a succeeded card payment into Failed.
- ACH payments show the bank name and last 4 in the confirmation, history and receipt.
- A one-time payment's method is what Stripe charged, not the button the resident clicked. A bank payment made after choosing "Credit card" now settles, and is reversed when returned, like any ACH payment.
- Confirm never settles a bank payment itself. One that Stripe already reports as succeeded goes through `SettleSucceededAsync`, so a wrong amount is held for review on this path too.
- `reconcile` fills in `StripePayoutId` (and a missing balance transaction) from Stripe's paid payouts. Its response has a new `capturedPayouts`.
- `ReturnCode` holds up to 100 characters. It held 10, so an ACH return with Stripe's own code (`insufficient_funds`) failed to save and was never recorded.
- After a settlement is credited, its row is read back. Before, the tracked copy went back to Pending, which the new payout step would have saved over the settlement.

**Shared pieces to reuse**

- `PaymentTransaction.MaskedMethod` with `ReceiptFactory.LabelFor`, and `IntentDetails.From(metadata)` for a one-time intent's property, amounts and method. `StripeDecline.From(error)` for the attempt that failed: an intent's latest charge can belong to an earlier one.

**Migration**

- `AddPaymentMaskedMethod`: one nullable column and the wider `ReturnCode`.

---

## 2027-01-01 · MVP design foundation, part 3: shared form, confirmation and file import (037) · [#455](https://github.com/nbon12/hoa_management_system/pull/455)

Spec: [037](../specs/037-mvp-design-foundation/spec.md), user stories 3 to 5. Finishes [#432](https://github.com/nbon12/hoa_management_system/issues/432).

**Shared pieces to reuse** (`neko-hoa/src/app/shared/patterns/`)

- `app-edit-form` with `app-form-field`, `appFieldControl` and `app-choice-group`: labels, help, an error summary that links to each field, server refusals and a guard against sending twice. The page checks the values and passes `errors` and `refusal` in.
- `app-confirm-dialog`: what happens, what doesn't change, and a reason when the record needs one.
- `app-file-import`: a CSV in two steps, all or nothing. The server checks the file and returns an `ImportCheck` with a preview or the row errors. The browser's type and size checks are only a convenience: repeat them on the server.

**Behavior changes**

- `app-dialog` handles Esc as a key press and opens again if the browser closes it by itself. Before, pressing Esc a few times closed a dialog while its change was still being saved.

---

## 2027-01-01 · The payment jobs run on a schedule · [#454](https://github.com/nbon12/hoa_management_system/pull/454)

Spec: [006](../specs/006-stripe-payments/spec.md), US2 scenarios 7 and 8. MVP chunk [#435](https://github.com/nbon12/hoa_management_system/issues/435); issue [#275](https://github.com/nbon12/hoa_management_system/issues/275).

**Behavior and contract changes**

- Two new Cloud Scheduler jobs per environment: `nekohoa-payments-run-drafts-<env>` (daily, 14:41 and 22:41 UTC) and `nekohoa-payments-reconcile-<env>` (hourly, :52). **Dev now makes real test-mode Stripe charges on draft days** and sends the receipts, notices and alerts that follow. PR environments get no job.
- `run-drafts` carries on when Stripe gives no answer for one schedule, then answers `503` with `errors` above 0 so that the scheduler retries. A decline is still a normal outcome (200, not retried).
- Before it charges, `run-drafts` looks in Stripe for a charge already made for that schedule and month (`IStripeGateway.FindRecurringChargeAsync`), so a lost answer never leads to a second charge. A charge no later run looks for is recorded by `reconcile` from its success webhook, which now stays in the inbox (`Received`) while its transaction doesn't exist. Because Stripe replays a stored error for a day, a retry then moves to the next key in a fixed sequence (`draft:{id}:{yyyy-MM}:2`, …). A method Stripe refuses outright is a failed draft with an alert.
- Refunds and disputes are applied on the locked payment row (`WebhookProcessor.ChangeLockedAsync`), so a webhook and a sweep retrying it can't both post them. `reconcile` leaves webhooks under 10 minutes old alone, and a webhook that keeps failing is now dead-lettered even if its work was rolled back each time.
- `reconcile` carries on past a payment that Stripe can't answer for.

**Assumptions**

- "Today" for a draft is the UTC date. The first run is at mid-morning US time, so both dates agree. The second catches anyone who enrolled on their draft day after it. After that one, the auto-pay page shows next month, and no run charges the new schedule for that day, `?date=` included (`RecurringDraftService.LastRunUtc`, checked against `scheduler.tf` by a test). Tests that run the job for a past date call `BackdateSchedules()` first.
- A variable-amount notice whose day was missed goes out on the next run. The draft isn't held back for it.
- "Whatever I owe" means the ledger balance less bank payments still clearing, in the draft, the preview and the notice.

**Follow-up**

- If every retry of a day's run fails, that day's schedules wait until next month unless someone runs the job with `?date=`.

---

## 2027-01-01 · MVP design foundation, part 2: shared list and states (037) · [#451](https://github.com/nbon12/hoa_management_system/pull/451)

Spec: [037](../specs/037-mvp-design-foundation/spec.md), user story 2. Part of [#432](https://github.com/nbon12/hoa_management_system/issues/432).

**Shared pieces to reuse** (`neko-hoa/src/app/shared/patterns/`)

- `app-list-table` with `appListCell`: filters with counts, search, sorting, paging and all five states. The page passes rows and `state` in, and loads what the outputs ask for. In a narrow space the rows stack and a "Sort by" menu shows. Use it for every new list.
- `app-state-panel`: loading, couldn't load, nothing yet, nothing matches, not allowed. For anything that isn't a list.

**Behavior changes**

- On a phone, the menu strip scrolls to the current page's entry.
- `npm run test:design` now also checks every Storybook story titled `Patterns/…`.

---

## 2027-01-01 · Receipts are emailed; failure alerts carry the date and a link · [#452](https://github.com/nbon12/hoa_management_system/pull/452)

Spec: [006](../specs/006-stripe-payments/spec.md), US1 scenarios 5 and 6, US2 scenario 2. MVP chunk [#435](https://github.com/nbon12/hoa_management_system/issues/435); parts 1 and 2 of [#277](https://github.com/nbon12/hoa_management_system/issues/277).

**Behavior and contract changes**

- Every successful payment queues one `receipt_email`: one-time card at confirm, ACH at settlement, and auto-pay drafts, which had no receipt at all before. It goes to the resident who paid (new `PaymentTransaction.PaidByUserId`; for auto-pay, whoever enrolled it), or to the owner on file when that is unknown, and ignores the alert opt-in. Payments made before this aren't emailed.
- Failure alerts now include the payment date and a link to the auto-pay page, and the SMS ends with "Reply STOP to opt out."
- New payments, refunds and reversals are dated in the community's time zone on the ledger, as on receipts and alerts (`db.CommunityDateAsync`). They were dated in UTC, so an evening payment showed as the next day.
- The unused `Payments:AutoPayPageUrl` setting is gone. Links come from `AppLinks`.

**Shared pieces to reuse**

- `AlertService.IssueReceiptAsync` is the only way to create a `Receipt`. Call it inside the transaction that records the payment, then dispatch the outbox.
- `OutboxDispatcher.DispatchForTransactionAsync` sends only one payment's messages. Use it where a person is waiting for the response.

**Migration**

- `AddPaymentPaidByUser`: one nullable foreign key.

---

## 2027-01-01 · Auto-pay drafts record what really happened · [#447](https://github.com/nbon12/hoa_management_system/pull/447)

Spec: [006](../specs/006-stripe-payments/spec.md), US2 scenarios 5 and 6, US3 scenario 6. MVP chunk [#435](https://github.com/nbon12/hoa_management_system/issues/435); closes the gaps in [#276](https://github.com/nbon12/hoa_management_system/issues/276).

**Behavior and contract changes**

- An ACH auto-pay draft that Stripe reports as `processing` is recorded `Pending` (draft `Scheduled`), not `Failed`. The success webhook or the reconcile sweep settles it, writes the one ledger credit and marks the draft `Paid`. A failure or a bank return marks the draft `Failed`.
- A declined draft now alerts the opted-in owner, once. `POST /payments/jobs/run-drafts` also sends what it queued (alerts and variable-amount notices) instead of leaving it for reconcile, and its response has a new `pending` count.
- A pending ACH payment that the reconcile sweep finds failed takes the same path as the webhook (`WebhookProcessor.FailAsync`), so it alerts too.
- `FailAsync` decides on the locked row and commits the status, draft, alert and ledger entries together. The sweep also picks up a card charge that Stripe left `processing`.
- `OutboxDispatcher` locks each row while it sends it (`FOR UPDATE SKIP LOCKED`), so overlapping dispatches never deliver a message twice.

---

## 2026-12-31 · MVP design foundation, part 1: flows, screen inventory and artboards (037) · [#448](https://github.com/nbon12/hoa_management_system/pull/448)

Spec: [037](../specs/037-mvp-design-foundation/spec.md). Part of [#432](https://github.com/nbon12/hoa_management_system/issues/432).

**What changed**

- Every MVP chunk can look up its screens, addresses, roles, flow and artboards in [`design/inventory.md`](../specs/037-mvp-design-foundation/design/inventory.md) and `design-map.json`. The rules all screens follow are in [`design/patterns.md`](../specs/037-mvp-design-foundation/design/patterns.md).
- `npm run artboards -- <spec design folder>` turns a `screens.mjs` into self-contained artboards in the app's own styles. Other chunks use it for theirs.
- New check in the **Frontend** job: `npm run test:design` opens every spec's artboards (and Storybook stories titled `Patterns/…`) at 390 and 1360 px, and fails on sideways scrolling or a WCAG 2.1 AA violation. Run `npm run build-storybook` first.
- **App-wide look:** primary and violet buttons have dark text, links are dark with a rose underline, muted text and field borders are darker, and errors are red instead of rose, all to reach WCAG AA contrast. New tokens: `--on-accent`, `--field-line`, `--danger`. Use them instead of literal colours.

**Assumptions**

- Homes and dues are sections of Community settings. Balances, posts and violations are pages in the board menu. **M08 builds the account menu** that M09 adds to.

---

## 2026-12-31 · MVP plan and coordinator · [#445](https://github.com/nbon12/hoa_management_system/pull/445)

Tooling and documentation only. Plan: [`docs/mvp/plan.md`](mvp/plan.md). Board: [#430](https://github.com/nbon12/hoa_management_system/issues/430).

**What changed**

- The MVP is defined as "a new HOA goes from sign-up to its first payment with no seed data", split into 13 chunks (#432 to #444). Issues labelled `mvp` belong to the **MVP coordinator**, a new routine that keeps two worker sessions going. The Done story sweep skips them, and skips issues labelled `mvp-planned` (covered by a chunk, or deferred).
- **Claude designs the screens.** #211 and #251 no longer wait for a Claude Design handoff.
- Spec numbers 037 to 046 are taken by the plan. The placeholder folder `specs/046-production-environment` makes the Spec Kit script give any other new spec 047 or higher.

**Assumptions**

- The $25 a month budget for cloud tests stays alert-only. The chunk that would have enforced it (#431) was dropped.
- Two workers at a time, because usage limits have already stopped scheduled runs.
- Vendor management (#179), the budget planner (#225) and restricting resident rights (#252) come after the MVP.

---

## 2026-12-31 · CI/CD least privilege, part 2: pr-env job split, per-PR scheduler secret, branch protection as code (021-E) · [#427](https://github.com/nbon12/hoa_management_system/pull/427)

Spec: [021 sub-spec E](../specs/021-security-hardening-subspec-e/spec.md). Issue [#98](https://github.com/nbon12/hoa_management_system/issues/98); closes the US2-AS2, US2-AS3 and US3-AS2 gaps in [#400](https://github.com/nbon12/hoa_management_system/issues/400).

**Behavior and contract changes**

- `pr-env.yml` now runs as six jobs split by trust: `provision`, `build-web`, `deploy-web`, `e2e`, `report` and `cleanup`. Only `provision` and `cleanup` get `id-token` and infra secrets, and neither runs `npm`/`npx`. `build-web` and `e2e` run the PR's packages with no cloud auth and no secret. `deploy-web` gets the built files as an artifact and only the Cloudflare token. The status check `Provision + validate (pr-<n>)` keeps its name; e2e is now its own check, `E2E against the PR preview (pr-<n>)`.
- Each PR environment has its **own scheduler secret** (`pr-<n>-scheduler-secret`, regenerated every run) instead of `dev-scheduler-secret`. It's masked when generated and never placed in an `env:` block, and it reaches `e2e` as a 1-day artifact. The pr-environment module has a new required input, `scheduler_secret`, and destroy-only callers pass a dummy. See the [module contract](../specs/013-ephemeral-pr-envs/contracts/pr-environment-module.md).
- `infra-plan`'s job is now fork-guarded (`head.repo.full_name == github.repository`).
- `main`'s branch protection is recorded in `.github/branch-protection.json`. The new **ci-hardening** step fails if the live setting drops a recorded check or starts requiring a review. Change both together when you change the required checks.
- `assert-secret-scoping.py` now also enforces the job-level rules: a job that runs package code has no `id-token`, no cloud-auth action, no `gcloud secrets` and no secret. It also fails on `pull_request_target` and on OIDC-capable PR jobs without a fork guard.

**Assumptions**

- US2 scenario 3 and FR-E5 were rewritten around the automated guards (constitution §14). They no longer ask for a required reviewer.

**Open follow-ups (issue #98)**

- T009/T010 (US1: no `roles/owner`, a read-only plan SA, a main-only apply SA) and the read-only plan tokens (T011, US2-AS1). T019 (distinct per-PR DB roles).

---

## 2026-12-28 · Nightly hygiene: three wording and naming fixes · [#426](https://github.com/nbon12/hoa_management_system/pull/426)

**Behavior and contract changes**

- The board's reminder email says "request revisions" in the vote tally and "vote Request revisions", matching the vote button ([031 FR-013](../specs/031-arc-review-refinements/spec.md)).
- The dialog that drafts responsibility rows says it can take up to 90 seconds, which is the server's limit. It said "a few minutes" ([036](../specs/036-responsibility-matrix/spec.md)).
- Document search, the catalog and reading a document show a community without a short name by its legal name, as the responsibility lookup already did.

---

## 2026-12-25 · Payments Integrity: exactly-once ACH settlement, per-property idempotency, settlement amount review · [#399](https://github.com/nbon12/hoa_management_system/pull/399)

Spec: [`specs/018-security-hardening-subspec-b/spec.md`](../specs/018-security-hardening-subspec-b/spec.md). Closes #95.

**Behavior and contract changes**

- ACH settlement (`WebhookProcessor.SettleSucceededAsync`, shared by the webhook and the reconcile sweep) commits the status flip, the ledger credit and the receipt in one transaction. Its signature gains `long amountReceivedMinor`: pass the provider's `AmountReceived`.
- The new partial unique index `IX_LedgerEntries_TransactionId_EntryType` allows **one `Payment` ledger entry per transaction**. A second insert raises a unique violation, which the settlement path collapses to a no-op. Anything else that re-credits a transaction must use another entry type: a won dispute now writes `Credit` (`LedgerService.AddPaymentAsync` takes `entryType`).
- A settlement whose `amount_received` differs from `Total`, compared exactly in minor units, writes **no credit**, stays `Pending`, and adds one `SettlementReviewQueue` row. Test fixtures that fire `payment_intent.succeeded` must include a matching `amount_received`.
- A client `Idempotency-Key` is forwarded to Stripe as `{propertyId:N}:{key}` (`IdempotencyService.ForProvider`), since Stripe's key space is account-wide.
- `PaymentTransactions` idempotency keys are now unique per property (`IX_PaymentTransactions_PropertyId_IdempotencyKey`), not globally. On a concurrent same-key confirm, the original transaction is returned instead of a 500.
- New operator endpoints, gated by `X-Scheduler-Secret` and sent with `no-store`: `GET /api/v1/payments/settlement-review`, and `POST /api/v1/payments/settlement-review/{id}/resolve` and `…/dismiss`. Dismiss settles the held payment normally (one credit for the gross amount). Resolve closes it as `Failed` with no credit. A refund or chargeback on a held, never-credited payment writes nothing to the ledger. The contract is `contracts/settlement-review.md`.

**Shared pieces to reuse**

- `Features/Payments/Jobs/OperatorSecret.cs` holds the constant-time operator-secret check. `ReconcileEndpoint` uses it now.
- `Infrastructure/Persistence/PaymentIndexNames.cs` holds the index names to match on when collapsing a unique violation.
- `Features/Payments/Settlement/SettlementAmounts.cs` converts amounts to minor units and compares them.

**Migration**

- `20261225102914_AddPaymentsIntegrity` is forward-only. The ledger index has no pre-flight check, so a historical duplicate `Payment` credit halts startup on purpose. See `runbooks/ledger-dup-index-failure.md`.

**Open follow-ups**

- There's no role model yet, so the review queue uses the shared operator secret (research D-B6). Move it to a role once one exists. Until then, `ResolvedByUserId` stays null and the resolution note names who acted.
- That secret is also the Cloud Scheduler's (`Jobs:SchedulerSharedSecret`). A dedicated operator secret needs a new secret provisioned, which only the owner can do.
- The review endpoints have no rate limit yet.

---

## 2026-12-25 · Security hardening sub-spec C: platform & data protection · [#102](https://github.com/nbon12/hoa_management_system/pull/102)

Spec: [019 sub-spec C](../specs/019-security-hardening-subspec-c/spec.md) (umbrella tasks US4 T048–T060, T095 in [016 tasks](../specs/016-security-hardening/tasks.md)).

**Behavior and contract changes**

- **Logs are scrubbed (FR-C1).** `TelemetryScrubbingEnricher` is registered, so `{Email}` and the other sensitive fields are `[REDACTED]` in every Serilog sink. An integration test fails if it is dropped.
- **Paging is clamped (FR-C2, T095).** The community announcements, violations, events and documents lists take `limit`/`offset`: limit 1–100, default 50, offset ≥ 0. `page`/`pageSize` still work as deprecated aliases and are clamped the same way. Responses add `limit` and `offset` next to `page`/`pageSize`. **Documents now return at most 100 per call (was 200).** The ledger's page math is 64-bit and capped, so a huge `page` no longer causes a 500. Shared helper: `Features/Common/PageWindow.cs`.
- **Rate limits (FR-C3/C4).** The `telemetry` policy is keyed by the trusted-edge client IP (as `auth` is), not the connection address. A new **global default limiter** covers every endpoint without a named policy: per signed-in user, else per trusted-edge IP, else the shared `unknown` bucket. Its limit is `RateLimiting:GlobalPermitsPerMinute`, default 600. Endpoints with their own `RequireRateLimiting`, and `/health`, are not counted. Registration already had the `auth` policy (016-A).
- **500s on Dev are generic now (FR-C5).** `DevTools:ExposeExceptionDetail` defaults to on in local `Development` only, and is forced off everywhere else, **deployed `Dev` included** (014 had turned it on there). Every 500 body carries `correlationId`: the trace ID, or the request ID if there is none. The same ID is logged with the exception, so search the logs for it instead of reading the response.
- **Verified email change and field caps (FR-C6).** `PATCH /property/owner` no longer changes the email. It sends a code to the new address and returns `pendingEmail`. `POST /property/owner/email/confirm {email, code}` applies the change, and only for the user who asked. When the signed-in account's login was the owner's old address, the login email and username move too. An address that another account signs in with is refused with `409 EMAIL_IN_USE`. Field caps: first and last name 100, second owner 200, email 254, mailing address 500. Phone input like `(919) 555-1234` is accepted and **stored as E.164**. The owner page shows a code box while a change is pending.
- **Review fixes.** `PATCH /property/owner` now carries `resident-writes`, so the email-change mail it sends is limited per user. A pending email change is tied to the home it was asked for: new nullable `EmailVerifications.PropertyId`, migration `AddEmailVerificationPropertyId`, additive. Scheduler jobs (`/payments/jobs/*`, `/architectural/jobs/sweep`, `/documents/jobs/convert`) and the Stripe webhook opt out of the global limiter with `DisableRateLimiting()`, and unmatched routes (404) are not counted. The documents page follows `offset` until it reaches `totalCount`, so nothing past 100 is lost.
- **No edge secret configured anywhere yet.** `RateLimiting:TrustedEdge` is empty in every environment, so a request that isn't edge-verified is counted by its connection address in the `telemetry` and global limiters (the pre-019 telemetry behavior), never in one shared bucket. Once nbon12 sets the edge secret, both switch to the real client IP with no code change. The owner page now sends only the fields that changed, so a phone stored before the E.164 rule doesn't block other edits. The rule applies when the phone itself is edited.
- **Security headers (FR-C7).** `SecurityHeadersMiddleware` runs first in the pipeline. It adds nosniff, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, COOP, Permissions-Policy and a deny-all CSP (skipped under `/swagger`). HSTS is sent everywhere except local Development. Every header is set only when absent, so the app never duplicates one the edge adds.

**Assumptions recorded (decided without a human gate)**

- Global limit is 600/min per client. It is a flood backstop, not a quota. Raise it with `RateLimiting__GlobalPermitsPerMinute` if the SPA ever hits it.
- A bare 10-digit phone number is read as North American (+1), since the product's communities are in the US.
- The login identity is synced only when it was the owner's previous email. A co-resident who edits the owner's contact email does not have their own sign-in moved.
- The confirm step has its own resident endpoint, not the anonymous `/auth/verify-email/confirm`, so a code can only be spent by the account that asked for it.

**Open follow-ups**

- None required. The board and company list endpoints already used `Paging.Normalize` (limit ≤ 100).
- The 033–036 endpoints merged alongside this (MCP, OAuth, document search) keep their own policies. OAuth discovery and token are opted out of the global limiter with `DisableRateLimiting()`, to keep 034's rule that nothing a stranger does can block token refreshes.

---

## 2026-12-25 · CI/CD and container least privilege, part 1 (021-E) · [#388](https://github.com/nbon12/hoa_management_system/pull/388)

Spec: [021 sub-spec E](../specs/021-security-hardening-subspec-e/spec.md). Issue [#98](https://github.com/nbon12/hoa_management_system/issues/98). Supersedes the spec-only draft [#104](https://github.com/nbon12/hoa_management_system/pull/104).

**Behavior and contract changes**

- Every third-party action is pinned to a commit SHA. New check **ci-hardening** (`.github/workflows/ci-hardening.yml`) fails a PR that adds a tag-pinned action, a job-level secret in `infra-plan`/`pr-env`/teardown/sweep, operator secrets in the infra plan, a root or tag-pinned container image, or a compose port bound to all interfaces.
- `infra-plan` no longer receives `TF_VAR_OPERATOR_SECRETS` or `DEPLOY_ALERT_WEBHOOK_URL`: it plans with placeholders (no resource diff; secret versions ignore `secret_data`). Provider inputs are on the tofu steps only.
- `pr-env`, `pr-env-teardown` and `pr-env-sweep`: `TF_VAR_*` moved from job env to the tofu steps. In `pr-env`, the frontend build (`npm ci`) is split from the Pages deploy. The deploy alone gets the Cloudflare token and uses the SHA-pinned `cloudflare/wrangler-action`, never a wrangler from the PR's `node_modules`. The assertion now flags any `npm`/`npx`/yarn/pnpm step that holds a secret.
- Containers: the API images run as the non-root `app` user (`USER $APP_UID`); the UI image is now `nginx-unprivileged` and **listens on 8080** (compose maps `127.0.0.1:4200:8080`). All base and compose images are digest-pinned; Dependabot's `docker` and `docker-compose` ecosystems keep them current.
- Local compose ports bind to `127.0.0.1` only. Reaching Postgres/MinIO/the dashboard from another machine on your network no longer works.
- Sonar's branch argument is validated by `.github/scripts/safe-branch-name.sh` before use.
- Advisory `CODEOWNERS` added (review routing only; not a merge gate).

**Assumptions**

- FR-E5's required-reviewer environment is superseded by constitution section 14 (no human gates); automated guards stand in.

**Open follow-ups (issue #98)**

- FR-E3/FR-E4 are only partly met. The plan still runs as the Owner deployer SA, so PR-authored HCL can read secret versions during `tofu plan`. Untrusted steps in `pr-env` can still write `$GITHUB_ENV`/`$GITHUB_PATH` and reach later secret-holding steps. Fixes: the read-only plan SA (T009/T010), and moving the build and e2e into separate jobs (T012 remainder).
- T009/T010: drop `roles/owner`, split read-only plan SA and main-only apply SA (ref-scoped WIF). T011 remainder: read-only Neon/Cloudflare tokens for the plan. T019: distinct per-PR Neon roles. T016: `main` branch protection (admin setting).

---

## 2026-12-23 · Who's responsible: a checked list of who maintains, pays and insures · [#393](https://github.com/nbon12/hoa_management_system/pull/393)

Spec: [036-responsibility-matrix](../specs/036-responsibility-matrix/spec.md). Last of four, after 035.

**What changed**

- **"Who's responsible"** is a new page under Documents. The AI or a manager proposes rows, each with the pages that say so. A board member accepts, changes or rejects each one.
- **A fourth AI tool, `who_is_responsible`**, on `/mcp` and in the portal chat. It returns accepted rows only, and the AI is told to call it first for such questions.
- **New tables** `ResponsibilityItems` and `ResponsibilitySources`. New column `HoaDocuments.ResponsibilitiesDraftedAt`.

**Contracts to know**

- New capability `ConfirmResponsibilities`: board members only. Managers and Company Administrators prepare rows with `ManageDocuments`.
- `DocumentScope.Filter` has an overload for rows. A source is shown only to people who can open its document.
- A party of `Community` with no `CommunityId` means that the documents don't say which association. Never fill it in.
- Rows are for owners or the board, never managers only: a board member has to be able to check them. `AdvisoryLock` key space 36001 serializes changes to one community's list.
- Drafting never changes a listed row. The answer's `differing` names the rows that the document contradicts or adds to, and the page shows them.
- `ApplicationDbContext.RegexpReplace` is Postgres's `regexp_replace`, for queries. Strip punctuation with it before `ToTsVector`: Postgres takes "Roofs/siding" for a file name.
- Word groups now match a plural to its singular, in search too: "shingles" finds what "shingle" does.
- Playwright tests that open a PDF use `expectPdfOpensAt` in `neko-hoa/e2e/helpers/pdf.ts`. CI's browser can't show PDFs, so a tab that opens one stays at `about:blank`.

**Open follow-ups**

- Drafting hasn't run against the real Claude API yet, because no environment has a key.

---

## 2026-12-23 · Ask your documents: a chat in the portal · [#392](https://github.com/nbon12/hoa_management_system/pull/392)

Spec: [035-document-chat](../specs/035-document-chat/spec.md). Third of four, after 034.

**What changed**

- **"Ask your documents"** is a new page in the resident and board menus, and in the company area from a community's Documents page. The answer streams in, and its citations open the PDF at the page.
- **The portal pays for these answers**, so questions are counted: 30 per person per day and 500 per community per month by default (`DocumentChat` options). Only counts and tokens are stored (`DocumentChatUsages`), never a question or an answer.
- **Owners can't ask until their board allows it** with "Owners can ask too" on that page (`Communities.OwnerChatEnabled`).
- The chat is off until the environment has a Claude API key.

**Contracts to know**

- `KnowledgeToolbox` defines the AI's tools once, for `/mcp` and the chat. Add or change a tool there.
- `POST /communities/{id}/document-chat` answers with server-sent events (`lookup`, `text`, `done`, `problem`), or a JSON refusal. Text before a `lookup` is a remark, not the answer.
- New capability `AskDocuments`: board, manager, accountant and Company Administrator.

**Shared UI**

- `openInTab` (`neko-hoa/src/app/shared/open-in-tab.ts`) opens a signed link in a new tab safely. Use it instead of copying the pattern.

**Open follow-ups**

- The question set hasn't been answered by a real AI yet. The quickstart has the command.

---

## 2026-12-23 · Connect your own AI: an MCP server over the association's documents · [#391](https://github.com/nbon12/hoa_management_system/pull/391)

Spec: [034-mcp-connector](../specs/034-mcp-connector/spec.md). Second of four, after 033.

**What changed**

- **`/mcp`** is a remote MCP server (Streamable HTTP, stateless) with three read-only tools: `catalog`, `search` and `read_document`. Each calls `DocumentKnowledgeService` as the connected person, so an AI reads exactly what that person can.
- **The API is an OAuth 2.1 authorization server** for those AI apps: metadata under `/.well-known/`, `/oauth/register`, `/oauth/token`, and a consent page in the portal at `/connect`. Codes and refresh tokens are single-use and stored as hashes.
- **"Connect your AI"** is a new page in the resident, board and company menus: steps per assistant, and the list of connected apps with Disconnect.
- **New tables** `AiConnections` and `AiConnectionSecrets`. **New package** `ModelContextProtocol.AspNetCore`.

**Contracts to know**

- AI tokens have the audience `<API origin>/mcp` and are refused by the portal's API; portal tokens are refused by `/mcp`. Keep it that way when touching the JWT setup.
- `KnowledgeText` holds the tool output format and the answering rules. The portal chat (035) uses the same text.
- `KnowledgeDocument.ConvertedPages` says how much text a document has. Use it rather than `ConversionStatus`, which only says how a conversion is going.
- The sign-in page accepts a `returnUrl`, but only for `/connect?…`. Don't widen it: it guards against open redirects.

**Shared UI**

- The sign-in page now fits phones: the welcome panel shrinks to the logo.

**Open follow-ups**

- `RateLimiting:TrustedEdge` isn't set in any environment, so callers without a known address share one limit. A flood of anonymous requests can hold up new app registrations, not connected apps.
- `AiConnections:Enabled` is off unless the environment has its own API domain. It is on in Dev.

---

## 2026-12-22 · Document knowledge base: add, convert, search and review association documents · [#390](https://github.com/nbon12/hoa_management_system/pull/390)

Spec: [033-document-knowledge](../specs/033-document-knowledge/spec.md). First of four: 034 (MCP server), 035 (portal chat) and 036 (responsibility matrix) build on it.

**What changed**

- **Documents have a visibility** (Owner, Board, Manager), a review status, and a short number used in citations, `[D12 p.3]`. Existing documents became Owner; new uploads default to Board, in the database too.
- **`DocumentKnowledgeService`** has catalog, search and read, and applies the caller's scope inside each query. Use it for any new reader; don't query `DocumentPages` directly.
- **Boards and managers** get a Documents page (upload, conversion progress, word groups, review beside the PDF). Company Administrators reach it from the portfolio. Residents can search inside Owner documents.
- **Conversion** runs in short steps driven by the open page and an hourly Cloud Scheduler job. Without an AI key, PDFs with a text layer still convert; scans fail with a reason. A failed step waits 2, 10, then 50 minutes before the next try.
- **New capabilities** `ViewDocuments` and `ManageDocuments`: board members, community managers, Company Administrators.
- **New packages**: `Anthropic` and a PDF reader on the backend, `pdfjs-dist` (self-hosted worker) on the frontend.

- **YamlDotNet is pinned** to 18.1.2 (it comes with `FastEndpoints.Swagger`): the older version fails the image scan with CVE-2026-142212.
- **Content-Security-Policy**: files under `/assets/pdfjs/` have their own policy, which allows WebAssembly for JPEG 2000 scans. The app's policy is unchanged.

**Assumptions that no longer hold**

- "Scope never crosses the parent link" (025) has one exception: rights in a sub-association also read the parent's Owner documents. It lives only in `DocumentScopeResolver`.
- `DocumentStorageInitializer` used to overwrite every document's file with a sample PDF at each dev-like startup. It now adds only missing files, so uploaded PDFs survive a restart.

**Shared UI**

- New: `app-markdown` (safe rendering, citation links), `app-pdf-page`, `app-document-search`.
- Fixed: `app-dialog` opened in the top-left corner on every page that uses it; on phones every board page scrolled sideways.

**Open follow-ups**

- AI conversion is off until the owner adds a key: see the spec's [quickstart](../specs/033-document-knowledge/quickstart.md).

---

## 2026-12-01 · Repowise health gate self-heals a stale index cache (unblocks all PR merges) · [#354](https://github.com/nbon12/hoa_management_system/pull/354)

CI/tooling only; no application behavior change.

**What was broken**

- The required **Repowise health gate (no LLM)** check (`.github/workflows/repowise.yml`) was failing on every PR, so nothing could merge (e.g. the pyyaml bump in [#349](https://github.com/nbon12/hoa_management_system/pull/349) sat `blocked`).
- **Root cause:** the job caches `.repowise/` and restores it with `restore-keys`, so a warm cache carried a sync-base commit no longer reachable in the PR ref's history (after `main` advanced). `repowise update --index-only` exits 1 with `Sync base '<sha>' is not in the git history`. The cache key is stable, so the stale index kept being restored — failing the gate for all PRs.

**Fix**

- The index step now runs `repowise update --index-only || repowise init --index-only`: when the incremental update can't diff from an unreachable base, it rebuilds the index from scratch (the remedy the tool itself prints). Only the index (re)build changed; the gate checks are unchanged.

**Open follow-up**

- The cache can still restore a stale index each run (the fallback just rebuilds it every time until the key rotates). If the init-rebuild time becomes a concern, drop `restore-keys` or key the cache on a reachable commit so warm caches stay valid.

---

## 2026-11-13 · Backend host startup fixed: pin OpenTelemetry to 1.20.* (1.21.0 dropped net9.0) · [#332](https://github.com/nbon12/hoa_management_system/pull/332)

Dependency pins; no application behavior change beyond restoring startup.

**What was broken**

- `main`'s CI `Build & Test` job was red and every ephemeral PR environment's Cloud Run container failed its startup probe (`HEALTH_CHECK_CONTAINER_ERROR`). 1155/1661 backend integration tests failed at host startup with `System.MissingMethodException: … InstrumentAdvice\`1.set_HistogramBucketBoundaries`.
- **Root cause:** OpenTelemetry **1.21.0** (released alongside .NET 11 on 2026-11-13) dropped its `net8.0`/`net9.0` target assets — it ships `net10.0`/`net11.0`/`netstandard2.0` only. Because the OTel packages were referenced with a floating `1.*`, the net9.0 backend resolved 1.21.0 and fell back to the `netstandard2.0` asset, whose dependencies require `Microsoft.Extensions.*` and `System.Diagnostics.DiagnosticSource >= 11.0.0`. The .NET 11 `DiagnosticSource` changed the `InstrumentAdvice<T>.set_HistogramBucketBoundaries` signature that the net9.0 `HostingMetrics` ctor binds to, so the host crashed at boot.

**Fix**

- Pin the OpenTelemetry packages to `1.20.*` (the last line with real net8.0/net9.0 assets and 9.0.x `Microsoft.Extensions.*` deps) in `HOAManagementCompany.csproj` (`OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Instrumentation.AspNetCore`, `OpenTelemetry.Instrumentation.Http`, `OpenTelemetry.Exporter.OpenTelemetryProtocol`) and `HOAManagementCompany.Tests.csproj` (`OpenTelemetry.Exporter.InMemory`). With no `>= 11` floor, `Microsoft.Extensions.*`/`DiagnosticSource` resolve back to 9.0.x and the host starts.

**Assumption that no longer holds / open follow-up**

- Floating `*` version ranges across the backend make every CI run non-deterministic and let a new-TFM package release (here, OTel dropping net9.0 for .NET 11) break a net9.0 build. The durable fix is NuGet lock files (`RestorePackagesWithLockFile`) or Central Package Management with pinned versions — left as a dedicated follow-up. **Revisit the OTel pin** when OpenTelemetry ships a net9.0 asset again or the backend moves to net10.0.

---

## 2026-11-05 · Done story sweep: the hoa dispatcher was archived; repaired, and dispatchers now refuse to be archivable · [#320](https://github.com/nbon12/hoa_management_system/pull/320)

Tooling only.

**What happened**

- **The hoa dispatcher session was archived on 2026-11-02 at 18:20 UTC**, seconds after its verification re-run. The session itself didn't do it, and the cause isn't known.
- **Its scheduled task didn't turn off.** On 2026-11-03 it rebound to a fresh scheduled session with no session tools or repo, so the 11-03, 11-04 and 11-05 dispatch runs did nothing.
- **The watchdog caught it** and pushed "didn't run" each day. mmo-engine's dispatcher ran normally.

**Repair (2026-11-05)**

- A new dispatcher session, "Done story sweep dispatcher: hoa_management_system (scheduled daily; do not archive)", now has a new daily task at 5:17 AM America/New_York (`CRON_TZ=America/New_York 17 5 * * *`), "Done story sweep dispatch: hoa_management_system". The broken task was deleted, and a catch-up sweep ran the same day.
- **Assumption that no longer holds:** "archiving the dispatcher disables its task" (the #289 entry). The task keeps running, bound to a session that can't sweep, so the watchdog is the only signal. Repair it as the #289 entry says.

**Changes**

- `.routines/done-story-sweep.md` Step 0:
  - **Lost dispatcher:** a run that starts from the dispatch task's prompt but has no session tools means the dispatcher session is gone, or someone pressed "Run now" on the dispatch task. It pushes at once, saying to check that the dispatcher session is still active and to recreate it only if not, and stops, instead of falling into watchdog mode. This only fires if that session can read the routine: the fresh sessions seen on 2026-11-02 had no GitHub access, so it may not, and the 6:30 watchdog stays the guaranteed signal.
  - **Never archivable:** the dispatcher ends every reply by saying the chat must not be archived, and answers no when asked. Sessions now end replies with an "archivable" note.
  - The watchdog's likely-cause text no longer says archiving disables the task.

---

## 2026-11-02 · Documentation is executable: a docs gate on every PR · [#309](https://github.com/nbon12/hoa_management_system/pull/309)

No application code. It adds a blocking pull request check over the Markdown a change touches, so it will fail your PR if a document says something that is not true.

**Changes earlier assumptions**

- **A backticked repository path is now a claim.** `scripts/docs-test.sh` checks that every backticked path in a document exists, so writing about something that was removed means leaving the path as prose instead of backticking it.
- **Documented commands have to be real.** `npm run <script>` must exist in `neko-hoa/package.json`, `dotnet … --project <path>` must point at a project, `docker compose <command> <service>` must name a service the compose file defines, and `gh workflow run <file>` must name a workflow.
- **Shell, JSON and YAML blocks have to parse.** Shell blocks go through `bash -n` with `<placeholders>` substituted first; a block that is a fragment rather than a whole document says so with `docs-test=skip reason="..."` on its fence line.
- **`tasks.md`, `plan.md`, `research.md`, handoffs and this file are point-in-time**, as constitution section 11 says: their examples and links are still checked; the backticked paths in their prose are not. `spec.md`, `quickstart.md`, contracts and READMEs are held to the present.
- A block annotated `docs-test=run` is **executed** in CI, on the pull request that introduces it, in a job with no secrets, an unpersisted read-only token and a 10-minute cap. The annotation contract — `cwd`, `needs`, `timeout`, `exit`, `expect`, and the denylist that keeps runnable examples hermetic — is in `docs-tests/README.md`.

**Shared pieces you can reuse**

- `scripts/docs-test.sh --changed origin/main` is what the gate runs; `--all` is the weekly sweep; `--no-exec` skips execution. It builds `.venv-docs-tests/` itself.
- `.github/workflows/docs-test.yml` has both depths: the PR gate (Python only, seconds) and a Monday sweep over the whole corpus with .NET and Node available plus an external link check. The sweep keeps one issue open while documentation is rotten and closes it when clean.
- The harness is [Sybil](https://sybil.readthedocs.io/) plus this repository's parsers in `docs-tests/docs_test/`. To check a new fence language, add it to `DEFAULT_LANGUAGES`, write an evaluator, register it in `fences.py`.
- Scope lives in `docs-tests/docs-test.toml` (corpus, point-in-time documents, deliberately hypothetical paths).

**Fixed on the way in**

`npm run lint` in 008's quickstart (never existed), three links in 009 to a handoff note that was never written (the work shipped as 010), 007's SendGrid sandbox contract pointing at the provider 026 removed, 025's citation of the 021 spec's location, the CSP `_headers` path in 016's contract, two `appsettings` fragments fenced as whole JSON documents, and 020's quickstart commands that only work from `neko-hoa/`. `.claude/settings.local.json` is now git-ignored, as 016's checklist assumes.

**Left open**

- `csharp`, `sql` and `hcl` blocks are not checked at all — checking them needs a toolchain the gate does not have.
- External links are checked weekly, not per PR, because they are flaky.

---

## 2026-11-02 · One "never at-mention Claude" rule in `CLAUDE.md`; sweep finds the newest report by paging · [#313](https://github.com/nbon12/hoa_management_system/pull/313)

Tooling only. These are the review fixes for #312, which merged before they landed.

**Changes earlier assumptions**

- **Root `CLAUDE.md` holds the full rule** ("Never at-mention Claude in what you post to GitHub"). The Done story sweep routine and its worker message restate it in one line, for long-lived sessions that loaded `CLAUDE.md` before the rule existed, and point to it. Every session posts as nbon12: reviewers, hygiene, workers and the dispatcher. The rule:
  - lists the real triggers: comments, PR review comments, submitted review bodies, and an issue's title or body when it is opened or **assigned**. PR titles and bodies aren't checked;
  - covers any letter case and text inside backticks or quotes;
  - forbids opening or assigning an issue that contains the mention.
- **One rule finds the newest report** on the `sweep-log` issue (Step 6, "Finding the newest report"), for both the notify step (before it posts) and the watchdog. It reads the comment count, fetches only the last page with `perPage: 100`, and steps back a page only if needed. A failed fetch is retried once, then treated as a failed lookup, never as a partial list. Without it, once the log passed 30 comments, bot replies included, either step could read an old report: the notify step would send repeat pushes, and the watchdog would raise a false "didn't run" alert.

**Left open**

- A prompt rule depends on every writer remembering it. The root-cause fix is a guard in `.github/workflows/claude.yml` that tells sessions' text apart from nbon12's own, for example running only when the comment *starts* with the mention, or skipping text that carries the session footer. A label-based guard such as skipping `sweep-log` would only cover the log issue. This is a workflow change, so it needs a separate, guarded-path PR.

---

## 2026-11-02 · Spec test review: tests are checked against the spec, and fixed automatically · [#304](https://github.com/nbon12/hoa_management_system/pull/304)

Issue: [#302](https://github.com/nbon12/hoa_management_system/issues/302). CI only. No application behavior, API or data change.

**Changes earlier assumptions**

- **PRs to `main` get a new check, `Spec test verdict`** (`.github/workflows/spec-test-review.yml`).
  - **When it runs:** when a PR is opened ready, marked ready, reopened, or pushed to while ready.
  - **What passes without a review:** drafts, Dependabot, and PRs that change only Markdown, `docs/`, `specs/` or `wireframes/`.
  - **Fork PRs fail it.** They get no secrets, so a maintainer merges those.
- **The `CLAUDE.md` NLT rule is now enforced, not only advisory.** Claude maps each Acceptance Scenario and Independent Test the PR touches (`US3-AS4`, `US3-IT`) to its test and judges the test Faithful, Weak, Missing or Skipped.
  - It probes suspect tests: it breaks the behavior in production code and runs only that test. A test that survives is a confirmed finding.
  - Blocking findings are scenarios whose behavior, code or test the diff adds or changes. Gaps elsewhere in the touched stories are listed as earlier debt and don't count.
- **Findings are fixed automatically, and the loop always ends green.**
  - On blocking findings, Claude fixes the tests, or disputes a finding with evidence, in a read-only job. A separate job applies its patch to a clean checkout and pushes to the PR branch with `MERGE_TOKEN`, which starts the next review. **Pull before you push again.**
  - A guard refuses an attempt that changes anything but test code, skips or focuses a test (including `Skip.If`), or ends with fewer test declarations or assertions than it started with. A refused attempt uses up that attempt, and the next pass retries with the refusal reason in front of it.
  - Commits carry a `Spec-Test-Review-Fix: <n>` trailer. After three attempts, or when there's nothing the fixer can change (for example, the faithful test fails because the code is wrong), the last pass files the remaining findings in a follow-up issue, "Spec test gaps deferred from #N", and the check passes.
  - A later green pass on the same PR closes that issue.
  - A review that crashes is retried once. If it still can't run (an outage, or a missing or expired Claude token), it gets its own issue, "Spec test review couldn't run on #N", and the check passes. Constitution section 14 says a credentials problem must not block a merge, but the maintainer is told. Watch for these issues: they mean PRs are merging unreviewed.
  - If a follow-up issue can't be filed, the check fails instead of passing silently.
- **The report is one comment with nothing to resolve.** It is an issue comment, not a review thread, and each run rewrites it in place. Each fix attempt also posts a short "Spec test auto-fix" comment.
- **The check is a merge gate.** Under `.routines/merge-policy.md` rule 1 it blocks a session's merge while it is red. GitHub blocks everyone once `Spec test verdict` is a required status check on `main`.
- **Auto-merge (#306) knows about it.** `auto-merge.yml` re-decides when "Spec test review" finishes. The inner jobs ("Review tests against specs", "Fix the tests", "Push the fix") hold the merge while they run, but how they ended doesn't count: `Spec test verdict` speaks for them.
- **A PR can't loosen its own review.** The jobs run `main`'s copy of `scripts/spec-test-review.sh`, and claude-code-action runs `main`'s `.claude/` (the procedure). `scripts/spec-test-review*` is now a guarded path (`GUARDED_PATHS` in `auto-merge.yml`).
- **Disputing a finding:** reply on the PR with its ID and evidence, then push or re-run the workflow. The next review weighs the evidence and withdraws the finding if it holds.

**Shared pieces you can reuse**

- `/review-spec-tests <PR#>` (`.claude/commands/review-spec-tests.md`) runs the same review in a session before you mark a PR ready. Probes edit the working tree, so they only run on a clean checkout of the PR.
  - In CI, claude-code-action restores `.claude/` and `CLAUDE.md` from `main`, so a PR is always reviewed under `main`'s procedure. A change to the procedure takes effect once it merges.
- `scripts/spec-test-review.sh` holds the deterministic parts, each tested in `scripts/tests/spec-test-review.test.sh`:
  - `scope`: whether a PR needs review;
  - `patch`: the fixer's changes as a patch;
  - `guard`: what a fix may commit;
  - `push`: commit and push a fix attempt;
  - `decide`: the check, including the follow-up issue;
  - `post`: the sticky comment.
- The fix pushes use `MERGE_TOKEN`. A push made with `GITHUB_TOKEN` starts no workflows, so it would never be reviewed.

---

## 2026-11-02 · Decisions D1 and D2: guarded-path PRs merge without asking; Prod deploys are automated · [#308](https://github.com/nbon12/hoa_management_system/pull/308)

Handoff: [`docs/handoffs/2026-11-02-zero-touch-operations.md`](handoffs/2026-11-02-zero-touch-operations.md) §5 and §8 (#295, [decision record](https://github.com/nbon12/hoa_management_system/issues/295#issuecomment-6590561424)). Spec: [`specs/010-dev-env-iac-opentofu/spec.md`](../specs/010-dev-env-iac-opentofu/spec.md) FR-026 (amended). No application change.

**Changes earlier assumptions**

- **D1: never ask nbon12 to review, approve or merge a PR.** A guarded-path PR gets the independent automated review in [`.routines/merge-policy.md`](../.routines/merge-policy.md) and then merges, followed by a notification. Constitution amendments are the only exception (§13, §14).
- **D2: Prod is no longer gated by a required reviewer.** Spec 010 FR-026 is amended, and the clarification and acceptance scenario 2 change with it.
  - A scheduled promotion workflow promotes to Prod while repo variable **`PROD_OPS_AUTOMATED`** is exactly `on`. Unset or any other value, including `ON`, refuses the promotion and reports why.
  - These gates must also pass:
    - the commit reached Staging at least 24 h ago, with no failed Staging run since;
    - the Staging smoke and E2E gates pass;
    - the Prod plan has no delete or replace of a stateful resource.
  - After the apply, Cloud Run rolls back on its own if health fails within 15 min.
  - The `prod` GitHub Environment stays: it limits deploys to `main` and scopes the Prod secrets. It just has no reviewer.

**Shared pieces to reuse**

- `scripts/prod-promotion-gate.sh switch|soak|plan`, tested in `scripts/tests/prod-promotion-gate.test.sh`, which CI runs under "Ops scripts". Nothing calls it until Prod exists.

**Left open**

- Build `prod-promote.yml` when `infra/environments/prod` is added. Its shape is sketched at the bottom of `infra-apply.yml`. `PROD_OPS_AUTOMATED` doesn't need setting until then.
- Z1 (#295 S7) runs on its own once the P3 window clears on 2026-11-03.

---

## 2026-11-02 · Merge policy: the independent review runs in a subagent · [#311](https://github.com/nbon12/hoa_management_system/pull/311)

Process and agent guidance only. No application behavior, API or data change.

**Changes earlier assumptions**

- **A guarded-path PR is reviewed by a fresh subagent, not a separate session** (`.routines/merge-policy.md`, the independent review's step 1). Pass it your session's `model`. The policy is nbon12's standing request for that subagent, so don't ask first. This replaces "a separate session" in #299's entry below and in the zero-touch handoff's §3.
- **Why:** in the desktop app, a session can start another session only on nbon12's own message. From an automated turn (an Auto-fix alert, a finished session) the start becomes a card nbon12 has to click, which happened twice on #306.
- **Fallback:** if the subagent fails twice, start a separate session: `create_session` in the cloud, `start_session` on the desktop. If that can only be a card, say on the PR that it's waiting for a reviewer, and start the reviewer in the next turn nbon12 starts.

---

## 2026-11-02 · Done story sweep: no Claude at-mentions in sweep comments; watchdog reads the newest report · [#312](https://github.com/nbon12/hoa_management_system/pull/312)

Tooling only.

- **Sweep comments no longer start the Claude workflow by accident.** The 18:20 UTC report on #290 quoted the at-sign mention of Claude while describing Step 3. It posted as nbon12, so `claude.yml` ran on the log issue (run 41499658412, "No action taken"). The routine and its worker message now forbid that mention, and the report template says "Claude workflow run" instead. #313 moved the rule into the root `CLAUDE.md`.
- **The watchdog now reads the newest *report* on the `sweep-log` issue**, meaning nbon12's newest comment that starts with `Done story sweep report`, rather than the newest comment of any kind. A bot reply there can no longer cause a false "didn't run" alert.

---

## 2026-11-02 · Auto-merge for nbon12's PRs once every check passes · [#306](https://github.com/nbon12/hoa_management_system/pull/306)

Tooling only. No application behavior, API or data change.

**New**

- **Auto-merge** (`.github/workflows/auto-merge.yml`): a ready PR into `main` that nbon12 opens is squash-merged once **every** check on its head has passed (not only the required ones, so `pr-env`'s end-to-end tests count) and every conversation is resolved. That includes every Claude session's PR, since sessions open PRs as nbon12. Dependabot's and anyone else's PRs are untouched.
- It decides on each PR event and whenever CI, Security Scan, pr-env or Repowise finishes (`workflow_run`). **A new PR workflow must be added to that list**, or PRs it runs on wait for a finish the workflow never hears about.
- **Left alone (manual):** drafts, the `hold` label, a review requesting changes, a failed or cancelled check, a guarded path (`GUARDED_PATHS` in the workflow, now the one list the merge policy points to), 300+ changed files, a base other than `main`. The run summary says which.
- **The `auto-merge` label** marks the PRs it is handling. It only turns off auto-merge on those, so `/merge` on a guarded PR still works. `hold` turns off anyone's.
- **Fails closed:** if a run errors, a last step turns off the PR's auto-merge (using `GITHUB_TOKEN`, so it works even when `MERGE_TOKEN` is broken). It refuses to merge if `main` loses its required checks.
- Like `/merge`, it merges with `MERGE_TOKEN`, so the squash push still starts the push-to-main workflows.

**Changes earlier assumptions**

- **Settings changed alongside this PR:** `main`'s required checks are now Build & Test, Frontend (neko-hoa), Ops scripts (shellcheck + tests) and the Repowise health gate, as well as the two Trivy scans; and "Require conversation resolution before merging" is on. Before, a PR could merge while Build & Test was still running (#299 did). Labels `auto-merge` and `hold` exist now.
- **Open a PR as a draft and mark it ready when it is ready to merge.** `.routines/merge-policy.md` and `CLAUDE.md` say so now: marking it ready is the decision to merge, because the workflow can't check the verification list in the description or the patch notes.
- A session no longer merges its own non-guarded PR; auto-merge does. Guarded-path PRs still follow the merge policy's independent review, and the session merges them.
- `/merge` (#297, below) works alongside this: the workflow leaves alone auto-merge that `/merge` turned on, so `/merge` is how a guarded PR, or one auto-merge left alone, gets merged once the merge policy's rules hold. Non-guarded PRs no longer need it.

---

## 2026-11-02 · Email-provider removal test scans only git-tracked files · [#291](https://github.com/nbon12/hoa_management_system/pull/291) · Closes [#216](https://github.com/nbon12/hoa_management_system/issues/216)

Test harness only. No application behavior, API or data change.

**Changes earlier assumptions**

- `EmailProviderRemovalTests` (026 SC-006) now scans the files `git ls-files` lists under `HOAManagementCompany/`, `HOAManagementCompany.Tests/` and `.github/workflows/`. Untracked and gitignored files, such as a local `appsettings.Secrets.json` with a stale pre-026 email-provider section, no longer fail it. Without git, it falls back to every file on disk, as before.
- With failure 2 already fixed in #280, a plain local `dotnet test` no longer fails because of a developer's local secrets file. This resolves #216.

---

## 2026-11-02 · `/merge` comment command; the Claude workflow can update PR branches · [#297](https://github.com/nbon12/hoa_management_system/pull/297)

Tooling only. No application behavior, API or data change.

**New**

- **`/merge`** (`.github/workflows/merge-command.yml`): when the owner comments `/merge` (first line, exactly) on an open PR, the workflow marks a draft ready, runs `gh pr update-branch`, then `gh pr merge --squash --auto`. It merges at once if every requirement is met, otherwise GitHub merges when the required checks pass. Conflicts stop it with a comment. No model is involved.
- It runs only for an owner comment that no app posted: `author_association == OWNER` **and** no `performed_via_github_app`. Comments that Claude cloud sessions post as nbon12 carry `performed_via_github_app: claude`, so **cloud sessions can't trigger `/merge`**. A local agent that comments through nbon12's own `gh` login or browser can, and nbon12 allows it: agents may post `/merge`.
- It uses the `MERGE_TOKEN` secret (fine-grained PAT: Contents + Pull requests, read/write), not `GITHUB_TOKEN`, so the squash push to `main` still starts the push-to-main workflows. It also needs Settings → "Allow auto-merge".

**Changes earlier assumptions**

- **The Claude workflow (`claude.yml`) can now check and update a PR branch.** It has a full-history checkout, plus `git fetch/log/diff/status/merge/merge-base/rev-parse` and `gh pr view/checks/diff/update-branch`. It still has **no merge tool on purpose**. Before this, "is it ready / update the branch" failed with permission denials (seen on #291).
- A Claude session subscribed to a PR still won't merge because a GitHub comment asked it to. Merge with `/merge`, the button, or by asking in the session itself.

---

## 2026-11-02 · Constitution 3.2.0: no human gates, human input is feedback after merge · [#300](https://github.com/nbon12/hoa_management_system/pull/300)

Spec: none (constitution amendment). Process and agent guidance only. No application behavior, API or data change.

**Changes earlier assumptions**

- **The maintainer is no longer a step in the pipeline.** New constitution section 14 ("Autonomous Delivery & Human Input", numbered after Governance so section 13 citations stay valid). New and changed specs, plans, tasks, checklists, quickstarts and PR descriptions must not contain:
  - tasks or checklist items assigned to a person;
  - manual verification or QA;
  - "STOP and validate", approval or sign-off checkpoints;
  - "things only a human can do" sections.

  Every check is an automated test or CI check. Existing specs are not rewritten only to remove an earlier human step.
- **Ambiguity is decided, not asked.** Pick the most defensible default, record it under the spec's Assumptions, and continue. No `[NEEDS CLARIFICATION]` markers and no mid-workflow questions. `CLAUDE.md` says this overrides the upstream Spec Kit text that asks the user: the clarification questions in `/speckit.specify` and the "incomplete checklists, proceed anyway?" prompt in `/speckit.implement`.
- **Unless otherwise specified:** when the maintainer themselves runs `/speckit.specify` or `/speckit.clarify` (or says they want to be involved), the agent engages and asks in those two phases. Plan, tasks, analyze, implement, the PR and the merge stay hands-off either way. Commands an agent, scheduled task or routine starts on its own are never maintainer-driven. The exception relaxes only "decide, don't ask": no human steps in artifacts and merge on green still apply.
- **A green PR always merges.** When every required check passes, the agent merges it or enables auto-merge, and nobody is asked to review at that stage. CI/CD or ops controls are automated guards (dry run, rate limit, kill switch, audit trail), not required reviewers. Product features where people act (a board vote, a moderation queue) are unaffected.
- **Exceptions are narrow:** third-party accounts and root credentials, billing, admin-only settings, amending the constitution, and an irreversible action on production data or real money that no guard bounds. Even then the work ships inert and safe by default, the maintainer is told once with exact steps, and nothing blocks a merge.
- **Templates changed.** The spec template's Constitution Requirements and Assumptions text, the plan template's Constitution Check, and the tasks template: "STOP and VALIDATE" is now "VALIDATE … continue when green", "Deploy/Demo" is "Deploy", quickstart validation is an automated check, and the Polish phase has a human-step audit task.
- **Testing constitution 2.1:** "approved in writing" now reads "documented in the plan", so it can't be read as an approval gate.

**Left open**

- Amendments to the constitution stay owner-merged under section 13. This one merged on the owner's explicit approval. The owner can relax the rule by amending section 13.

**Read together with the merge policy.** [`.routines/merge-policy.md`](../.routines/merge-policy.md) (#299, handoff task S3) landed first and agrees with section 14: no human review, and guarded paths get an independent *automated* review. `CLAUDE.md` now links it, which closes the open item in the #299 entry below.

---

## 2026-11-02 · Merge policy: sessions merge their own PRs · [#299](https://github.com/nbon12/hoa_management_system/pull/299)

Handoff: [`docs/handoffs/2026-11-02-zero-touch-operations.md`](handoffs/2026-11-02-zero-touch-operations.md) §3–4 (#295, task S3). Tooling only.

**Changes earlier assumptions**

- **Sessions now squash-merge their own PRs under [`.routines/merge-policy.md`](../.routines/merge-policy.md).** The conditions are:
  - checks are green;
  - no unresolved review threads and no "changes requested" review;
  - the PR is ready, and its description lists what was verified;
  - patch notes are included when required.

  A PR that touches guarded paths also needs an independent automated review by a separate session, and nbon12 gets a push notification after the merge. These paths are workflows, `scripts/pr-env-*`, `.routines/`, `CLAUDE.md`, `infra/`, Auth, Payments and migrations. Constitution changes stay owner-merged.
- **The Done story sweep's OWNER ONLY class no longer includes approvals or "merges reserved for the owner".** Workers merge under the policy. The sweep also skips the `ops-log` issue (#296).

**Left open**

- `CLAUDE.md` doesn't link the merge policy yet. The session's auto-mode check refuses `CLAUDE.md` edits.

---

## 2026-11-02 · Zero-touch ops: a policy gate replaces the `ops` approval, the sweep reaps orphans · [#298](https://github.com/nbon12/hoa_management_system/pull/298)

Handoff: [`docs/handoffs/2026-11-02-zero-touch-operations.md`](handoffs/2026-11-02-zero-touch-operations.md) (#295). Tooling only. No application behavior, API or data change.

**Changes earlier assumptions**

- **`pr-env-repair` writes no longer need a person to approve them.** This takes effect once nbon12 removes the `ops` Environment's required reviewer (handoff task O1). Until then, runs wait for approval *and* pass the new checks. The job now refuses, changes nothing and goes red unless all of these hold (`scripts/pr-env-policy-gate.sh`):
  - **P1:** repo variable `OPS_AUTOMATION` is `on`. This is the kill switch: unset or `off` refuses.
  - **P3:** there have been at most 3 write dispatches in 24 h, refused ones included.
  - **P4:** no other pr-env, teardown or repair run for the PR is unfinished.
  - **P5:** for `destroy` and `reap`, the PR is closed.
  - **P8:** the dispatcher has write access.
  - **P7:** a dry run in the same job plans only this PR's per-PR names (at most 10 resources), or, for `destroy`, only deletes under `module.pr_environment`.
- **The `allow_open_pr` input is removed.** An open PR's leftovers are reaped by its own next `pr-env` run.
- **The run-name is now `pr-env-repair <action> dry_run=<bool> (pr-<n>)`.** It still ends in `(pr-<n>)`. P3 counts the `dry_run=false` ones.
- **`pr-env-sweep` reaps orphans by name on its own.** These are closed PRs' leftovers with no state prefix, the PR 217 class. It acts only once the PR has been closed 24 h, does at most 3 PRs a run, and goes through the same gate and P7 check. The job is red only if orphans remain after the reap.
- **Failures are reported on the ops log issue [#296](https://github.com/nbon12/hoa_management_system/issues/296)** (label `ops-log`). Each repair write is also summarised on its PR.
- **#234's Verification 8 and task O10 are superseded** (decision 7 in the 2026-10-26 handoff). Run the new handoff's Z1–Z6 instead, in the order its Status section gives.

**Shared pieces to reuse**

- `scripts/pr-env-policy-gate.sh preflight|check-plan`: callers `repair` and `sweep`.
- `pr-env-reap.sh` `ITEMS_OUT=<file>` lists what a run would delete or did delete. Stripe and Pages lines now name their host or branch.
- `pr-env-audit.sh` `ORPHANS_OUT=<file>` lists the closed PRs that have orphans.

**Left open**

- Owner tasks O1 (remove the `ops` reviewer, after this merges), O2 (set `OPS_AUTOMATION=on`) and O3 (answer decisions D1 and D2).
- S7: run Z1–Z6 once O1 and O2 are done.

---

## 2026-11-02 · Done story sweep: dispatcher session + watchdog · [#289](https://github.com/nbon12/hoa_management_system/pull/289)

Tooling only. No application behavior, API or data change.

**Changes earlier assumptions**

- **A scheduled task that starts a fresh session never gets the session tools.** These are `list_sessions`, `create_session`, `send_message` and the rest. This holds whether the task was made in the claude.ai UI or from a session (both tested 2026-11-02). Its `claude-code-remote` server has at most `add_repo` and the PR subscribe tools. That is why the "Daily done checker" run on 2026-11-02 did nothing.
- **A session started from another session does have them** (origin `claude_code_mcp_seed`), and so does a scheduled task that messages that session.
- **The Claude workflow (`claude.yml`) works as of 2026-11-02.** Before that, every real run failed with "Either ANTHROPIC_API_KEY, CLAUDE_CODE_OAUTH_TOKEN … is required". The first successful run was [41497347693](https://github.com/nbon12/hoa_management_system/actions/runs/41497347693). The sweep doesn't start Claude workflow runs. It hands off to sessions, and only counts a Claude workflow run already in progress as "agent already on it" (Step 3).

**How the sweep runs now** (`.routines/done-story-sweep.md`, Step 0 picks the mode)

- **Dispatch:** each repo has a long-lived dispatcher session and a daily scheduled task that messages it:
  - "Done story sweep dispatcher: hoa_management_system (scheduled daily; do not archive)", messaged by **"Done story sweep dispatch: hoa_management_system"** at 5:17 AM America/New_York;
  - the mmo-engine pair, messaged at 5:29 AM.

  Each dispatcher runs its own repo's routine: triage, hand off to worker sessions, then post a `Done story sweep report <date>` comment on the open `sweep-log` issue. It sends a push notification only when something new needs nbon12, or a step failed. There is one dispatcher per repo because a session started from a session can't `add_repo` a second repo: auto mode denies it.
- **Watchdog:** the existing **"Daily done checker"** task (6:30 AM, a fresh session, push notifications on) runs the same file. With no session tools, it only checks that today's report exists in both repos, and pushes a notification if one is missing.
- The sweep skips the `sweep-log` issue as a candidate.

**Dispatcher setup / repair** (if the watchdog says the dispatcher didn't run)

1. The usual cause is that the dispatcher session was archived~~, which disables its scheduled task~~. (Corrected 2026-11-05: the task keeps running, rebound to a fresh session that can't sweep; see that entry.) From any interactive cloud session, create a new dispatcher session with `create_session`, using that repo as the source and the same title.
2. Point a daily task at it: `create_trigger` with `persistent_session_id` set to the new session, the old task's cron and the old task's prompt. Then delete the old task.
3. To test it, don't use "Run now" (`fire_trigger`). On a task bound to a session, it starts a fresh session with no session tools (seen 2026-11-02). Since 2026-11-05 that session takes the routine's "Lost dispatcher" path and pushes a false alarm, so check that the dispatcher session is still active before recreating anything. Instead, create a one-shot task with `run_once_at` and the same `persistent_session_id`, or `send_message` the task's prompt to the session. Then check that today's report appears on the `sweep-log` issue.

**Left open**

- ~~If the dispatcher keeps failing, the watchdog could fall back to posting Claude at-mention comments in this repo.~~ Dropped: sweep comments must never at-mention Claude (2026-11-02, #312 and #313). mmo-engine has no `claude.yml` at all.

---

## 2026-10-31 · Repo hygiene sweep: dead code, duplicate tests, spec/doc reconciliation, small spec fixes · [#280](https://github.com/nbon12/hoa_management_system/pull/280)

One-time first pass of the planned nightly hygiene routine. No API, data or UI change for residents or staff.

**Changes earlier assumptions**

- **Removed shared pieces. Don't call them; use the replacements.**
  - `ClaimsPrincipalExtensions` (`RequirePropertyId`/`RequireCommunityId`): resident endpoints use `ResidentAccess.RequireAsync` (030).
  - `AllocationService.ApplyPaymentAsync`: use `LedgerService.AddPaymentAsync`.
  - `LedgerService.RecomputeBalancesAsync`: running balances are computed per append, and 006 FR-007d forbids mutating ledger entries.
  - Frontend `BoardService.getMemberships/createMembership/updateMembership` and `ArchitecturalService.getSettings/putSettings`: use `CommunitySettingsService`.
  - `CommunityService.searchDocuments` and `PaymentsService.getBalance`.
  - `scripts/setup-test-db.sh` and `HOAManagementCompany.Tests/run-playwright-tests.sh`: tests always use Testcontainers, and the .NET Playwright tests were deleted in June.
- **Backend OTLP traces and metrics now go to `<OTEL_EXPORTER_OTLP_ENDPOINT>/v1/traces` and `/v1/metrics`.** Before, they went to the bare base URL, which HTTP/protobuf uses verbatim (005 FR-022). Logs and the browser proxy already appended their paths. Set the endpoint to the OTLP *base* URL.
- **Sign-in lockout settings are validated at startup.**
  - `Identity:Lockout:MaxFailedAttempts` (1–100) and `LockoutMinutes` (1–1440) are now `IdentityLockoutOptions`.
  - A bad value fails startup instead of silently weakening lockout. Defaults are unchanged (10 / 30).
- **The Sandbox test tier skips, rather than errors, without provider secrets.**
  - The harness now blanks every Twilio key unless both Twilio test credentials are set.
  - A plain local `dotnet test` with no secrets goes from 10 failures to 8 skipped. This resolves failure 2 of #216.
- **API fixes from spec 003/006:**
  - A missing or invalid token now gets `401 { code: "UNAUTHORIZED", message }`; the body used to be empty.
  - The dashboard `currentBalance` follows ledger `Sequence`, not `EntryDate`, so a backdated payment no longer leaves a stale balance. Same-date ledger rows list by `Sequence`.
  - `GET /community/documents?pinned=` filters, and `GET /community/events?category=A&category=B` returns the union.
- **Payment webhook fixes (006):**
  - A refund that includes the card fee restores only the principal on the owner's ledger (FR-004d).
  - `charge.refund.updated` is no longer cast to `Charge`, so it no longer fails every time.
  - A one-time ACH return no longer sends a failure alert (FR-014c: recurring only).
  - `PUT /payments/recurring` is rate-limited with the `payments` policy.
- **Manual `security-scan` runs** (`workflow_dispatch`) scan the published `sakurapatch/nekohoa-api:latest`, as the 011 quickstart says. PR and push runs are unchanged.
- **Per-PR Stripe webhooks** also subscribe to `charge.dispute.created` and `charge.dispute.closed`. They still skip `charge.refund.updated`: its payload is a Refund object, which `WebhookProcessor` can't read.
- **Spec text now matches what shipped**, with "Amended by PR #…" / "Superseded by specs/NNN" notes. Older specs (005–030) were updated for later specs and for deliberate changes such as Artifact Registry (#242), ARC refinements (031) and SES (026). Stale READMEs were refreshed; the tests README describes Testcontainers.

**Left open**

- Spec gaps too large or too risky for an unattended pass are tracked as `spec-gap` issues: #263–#271 and #273–#279.
  - The most urgent is #275: nothing schedules `run-drafts`/`reconcile` in deployed environments.
- The constitution's Docker Hub mandate versus Artifact Registry is #272.
- Pre-existing: the skipped Cypress test in `alert-preferences.cy.ts` stays parked under #215. Test factories in `HOAManagementCompany.Tests/Factories` are unused but kept, as the constitution's prescribed pattern.

---

## 2026-10-31 · Architecture Police: nightly duplicate-pattern consolidation · [#259](https://github.com/nbon12/hoa_management_system/pull/259)

Tooling only. No application behavior, API or data change.

**What changes for people working nearby**

- The **Architecture Police** scheduled task runs nightly at 4:41 AM America/New_York. It follows `.claude/skills/architecture-police/SKILL.md`.
- Each run consolidates **one** duplicated pattern into a single shared implementation, with no behavior change. It squash-merges a `refactor(architecture-police): …` PR from an `architecture-police/<date>` branch, but only once every check is green.
- Each of those PRs adds its own entry here, naming the canonical piece and the removed variants. Read those entries before re-adding a helper.
- It skips candidates that touch files in other open PRs. A branch opened later may still need a rebase after a night's merge.
- It never changes `infra/**`, `.github/**`, migrations, `specs/` or `.specify/`. Duplicates found there go into the PR description as findings.

**Shared pieces you can reuse**

- `.claude/skills/architecture-police/find_clones.py` is a standard-library clone finder:
  - `python3 -I find_clones.py [--fuzzy] [--min-lines N] PATH…`;
  - `--fuzzy` also matches copies with renamed identifiers;
  - it is useful before adding a helper, to check whether one already exists.

---

## 2026-10-29 · Time zone dropdown and plain lapse-rule wording · [#247](https://github.com/nbon12/hoa_management_system/pull/247)

Frontend only, no API or data change. It touches the architectural review form shared by Community settings › Architectural review and Company defaults (030 briefs 07 and 08).

**Changes earlier assumptions**

- **Time zone is picked, not typed.** The field is a searchable dropdown of IANA names (`app-combo-picker` in its new `dropdown` mode). Clicking it or its ▾ button lists every zone, with the common US zones first. Typing filters by name, city, generic name ("Eastern"), abbreviation ("EST", either season) or offset ("UTC-5", either season). The common US zones also match big US cities that aren't IANA names ("Dallas") and "Arizona", "Alaska" and "Hawaii". Name matches are listed first, and the first match is highlighted, so Enter chooses it. The list opens over the content below it. Text that isn't chosen from the list is discarded on blur, so the form can no longer send a mistyped zone.
  - The list comes from `Intl.supportedValuesOf('timeZone')`, plus `UTC`. Chrome lists 19 renamed zones by their old names (`Asia/Calcutta`, `Europe/Kiev`, `America/Indianapolis`, …). `RENAMED_TIME_ZONES` in `shared/time-zones.ts` maps them to the current names (when the browser resolves the current name), so every browser saves the same name. A saved zone that isn't in the list still shows, first.
  - The server is unchanged: `ArcRuleValidator` still accepts any zone `TimeZoneInfo` resolves.
- **Lapse rule wording.** These are UI labels only. The enum and API values are unchanged.
  - The field is now "After the review period ends without a decision". It was "When the review period ends without a decision".
  - The options are now "Auto approve" (`DeemedApproved`), "Auto reject" (`DeemedDenied`) and "No automatic action" (`FlagOverdueOnly`), in that order. Spec 027 calls them "deemed approved", "deemed denied" and "flag overdue only".
  - A helper under the field explains what each one does, including the exception: under "Majority of votes cast (with a quorum)", a side that leads with a quorum at the due date decides instead.
  - The behavior is spec 027 FR-027, as before: `ArcSweepService` reaches the decision once the due date passes, and a Community Manager records it.

**Shared frontend pieces you can reuse**

- `ComboPickerComponent` has new opt-in inputs:
  - `dropdown`: click or ▾ to list every option. The list is an overlay, and typing highlights the first match.
  - `helperFirst`: the helper goes above the field.
  - `inputId`: the field's id, for error-summary links.
  - `settingId`: sets `data-setting-id`, for settings search.
- `PickerOption.keywords` holds search words that aren't shown. Label matches are listed before keyword-only matches.
- In every mode, the active option now scrolls into view as you arrow through a long list, and a press anywhere in the open list (its padding or scrollbar) keeps focus in the field.
- `timeZoneOptions(current)` in `shared/time-zones.ts` gives the time zone list.

**Left open**

- `lapseRuleCitation` still has no field in the Architectural review form (031 T024).

---

## 2026-10-29 · Fix: ARC settings Save stuck on "Saving…" · [#248](https://github.com/nbon12/hoa_management_system/pull/248)

Spec: [`specs/030-company-administration/contracts/community-settings.md`](../specs/030-company-administration/contracts/community-settings.md) § Architectural review section.

**Changes earlier assumptions**

- `PUT /api/v1/communities/{cid}/architectural-settings` now answers with the **GET body** (`ArcSettingsSectionDto`: the rules plus `companyDefaults`, `differsFromDefaults`, `canEdit` and `lapseRuleCitation`), the same as `POST …/reset`. It used to answer with 027's narrower `ArcSettingsDto`. Every 027 field is still there, so clients that read only those are unaffected.
- `ArcSettingsDto` is no longer sent by any endpoint. `ArcSettingsSection` still builds it in memory, and the `ArcSettingsChanged` log uses it.

**Why**

- Community settings › Architectural review stores the PUT result as its state. With the narrow body, its `summary()`/`matches()` computeds threw on every change-detection pass. Save then stayed on "Saving…" although the write had succeeded.
- Component specs that mock the service can't catch this kind of drift. When a write's result replaces UI state, answer with the GET body, and pin that in a backend integration test.

**Tests**

- `ArcSettingsSectionTests.SavingTheRules_AnswersWithTheGetBody`, run as Company Administrator and as Community Manager. It checks that the PUT body carries the section fields and equals the next GET.

---

## 2026-10-29 · ARC review refinements (031) · [#243](https://github.com/nbon12/hoa_management_system/pull/243)

Spec: [`specs/031-arc-review-refinements/spec.md`](../specs/031-arc-review-refinements/spec.md). Builds on 027 (board ARC review) and 029 (resident ARC requests), and amends both specs.

**Changes earlier assumptions**

- **Votes can change.** 027's "votes are final" no longer holds. A board member can undo and recast a vote until the decision is final. That is one day after the deciding threshold is met, but never past the end of the due date in the application's time zone. A decision reached on or after the due date can change until the end of that day.
  - Lapse decisions and votes-cast decisions made at the due date are final at once.
  - Logic: `ArcVoting` in `Features/Board/Architectural/`.
- **Votes during the grace period.** Votes are accepted while a decision is in its grace period, and they are re-evaluated on every change:
  - losing the threshold reopens the application;
  - a different winning side starts a new grace period;
  - the same winning side keeps the original deadline.
- **Recording the outcome waits.** Recording an outcome during the grace period returns `409 DECISION_NOT_FINAL`.
  - **Tests:** advance `Clock.UtcNow` past the row's `VotesLockAt` before recording.
  - **Comparing instants:** compare DB round-tripped timestamps with a 1 ms tolerance, because Postgres stores microseconds.
- **Recusal waiver.** A board member linked to the property is recused only while someone else can still vote. A one-member board's member votes on their own property. See `ArcQueries.Eligible` and `IsRecusedAsync(userId, communityId, propertyId)`.
- **Board size is fixed at decision.** Final and closed tallies use `ArchitecturalApplications.EligibleVoterCount`, snapshotted when the decision is reached, at withdrawal, or at close if missing. They do not use the current board size.
- **UI wording only.** The `RevisionsNeeded` vote choice is labelled **"Request revisions"**; the enum and API values are unchanged. "Info" / "Request info" is labelled **"Ask question"**.

**New API**

- `DELETE /api/v1/communities/{cid}/architectural-applications/{id}/votes/mine` undoes the caller's vote.
  - Error codes: `NOT_VOTED` (404), `APPLICATION_DECIDED`, `APPLICATION_CLOSED`.
- `POST /api/v1/property/architectural-applications/{id}/comments` posts a homeowner comment.
  - Multipart body: `message` plus up to 5 `files`.
  - Allowed on any request that wasn't withdrawn.
  - Files count toward the application's file limits and carry over to a revision.
- **New board list/detail fields:** `decisionFinal`, `votesLockAt`, `canUndoVote`.
- **New board detail fields:** `ownerComments`, `lapseStatement`. Attachments gain `ownerCommentId`.
- **New resident detail fields:** `comments`, `canComment`.
- `lapseRuleCitation` is an optional field on `PUT …/architectural-settings` and is returned by its GET. It is per-community. It is not a company default, and "Reset to company defaults" leaves it alone.

**Data:** migration `20261027022709_AddArcReviewRefinements` (additive).

- `ArchitecturalApplications`: + `DecisionFinalAt`, `EligibleVoterCount`.
- New table `ArchitecturalOwnerComments`.
- `ArchitecturalAttachments`: + `OwnerCommentId`.
- `CommunityArcSettings`: + `LapseRuleCitation`.

**Shared frontend pieces you can reuse**

- `VoteChoiceComponent` (`app-arc-vote-choice`): pick a choice, then a Submit/Save button appears.
- `FinalMarkComponent` (`app-arc-final-mark`): labelled ✓ / ✕ / ↻ marks.
- Global styles in `styles.scss`:
  - `.vote-choice` (with hover and `aria-pressed` states);
  - `.skeleton` (shimmer; stops under reduced motion);
  - `.final-mark--*`;
  - `.btn--danger`;
  - a hover tint on `.field`.
- On the board ARC page, rows are clickable and the page re-reads its counts from the server after every change. Don't decrement counts locally.

**Seed (Dev)**

- `ArchitecturalSeeder` removes the demo staff's links to properties a non-demo user lives on. This was the cause of the "0/0 board" on the demo resident's requests.
- The seeder adds **ARC-1040**, closed as approved by default.
- The demo community's citation is a placeholder ("Article IX, Section 9.4 of the Declaration of Covenants, Conditions and Restrictions"). Replace it with the real clause.

**Left open**

- No field yet for `lapseRuleCitation` in the Community settings "Architectural review" form. That form is shared with company defaults (030), so the field must appear in the community variant only. Tracked as T024 in `specs/031-arc-review-refinements/tasks.md`.
- The updated Playwright and Cypress ARC specs haven't run against a live stack yet.
- A Claude Design brief for the new UI states is in [`specs/031-arc-review-refinements/design-brief.md`](../specs/031-arc-review-refinements/design-brief.md).

---

## Before 2026-10-29

This file starts with #243. For earlier work, read the feature specs under `specs/` (each one's `spec.md` lists its acceptance scenarios and amendments), the "Recent Changes" list in `CLAUDE.md`, and the incident handoffs under [`docs/handoffs/`](handoffs/).
