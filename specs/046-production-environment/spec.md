# Feature Specification: Production environment, ready but switched off

**Feature Branch**: `046-production-environment`
**Created**: 2027-01-02
**Status**: Draft
**Input**: MVP chunk M14, issue [#444](https://github.com/nbon12/hoa_management_system/issues/444): "Production environment, ready but switched off".

## Context

Only Dev exists. Spec 010 decided how Production works: the same definition as Dev, promoted by a schedule behind automated gates, with a switch and no reviewer (FR-026, decision D2 of 2026-11-02). The gates have been written and tested since then, but nothing calls them.

This spec builds the rest: Production's definition, the workflow that promotes to it, an application that starts empty and safe there, and backups that are proven to restore. Everything stays off until the maintainer turns it on.

## Terms

- **The switch**: the repository variable `PROD_OPS_AUTOMATED`. Production changes only while it is exactly `on`.
- **The proving environment**: where a commit has to run without a failure for 24 hours before it is promoted. Decision D2 names Staging. The repository variable `PROD_SOAK_ENVIRONMENT` can name Dev instead.
- **The ops log**: the GitHub issue labelled `ops-log`.
- **Live**: the commit whose promotion to Production was the last to finish.
- **Seed data**: made-up communities, people and payments that code creates for development.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - While it is switched off, nothing touches Production (Priority: P1)

As the maintainer, I can merge all of this and keep merging, knowing that Production doesn't change until I say so.

**Independent Test**: with the switch off, go through every workflow and show that none reaches Production, then run the promotion and show that it stops before it holds any Production credential.

**Acceptance Scenarios**:

1. **Given** any workflow, **When** a commit is merged to `main`, **Then** nothing that the merge starts can use a Production credential or change Production.
2. **Given** the switch is unset, or anything other than exactly `on`, **When** the scheduled promotion runs, **Then** it stops without an error, no later step runs, and the run says why.
3. **Given** the switch has been off for days, **When** the promotion runs each day, **Then** the ops log says so once, and again only when the reason changes.
4. **Given** the repository's own sign-in to Production's cloud account, **When** a job that isn't on `main` in the `prod` Environment tries to use it, **Then** the account's own rule refuses it.

---

### User Story 2 - A proven commit reaches Production by itself (Priority: P1)

As the maintainer, I turn the switch on, and from then on Production follows `main` a day behind, without anyone's approval.

**Independent Test**: with recorded answers from GitHub and the cloud, run a promotion from the choice of the commit to the report, and run it again for each way it can be refused or fail.

**Acceptance Scenarios**:

1. **Given** commits that reached the proving environment 2, 30 and 50 hours ago, and no failure since, **When** the promotion runs, **Then** it picks the one from 30 hours ago.
2. **Given** a deployment to the proving environment failed after that commit reached it, **When** the promotion runs, **Then** it is refused, and the ops log names the gate.
3. **Given** `PROD_SOAK_ENVIRONMENT` isn't set, **When** the promotion runs, **Then** it looks for commits that reached Staging, and is refused while there are none.
4. **Given** a planned change would delete or replace something that holds data, **When** the promotion plans Production, **Then** it stops before it applies anything.
5. **Given** the commit is already live, **When** the promotion runs, **Then** it changes nothing and reports nothing.
6. **Given** a Production credential is missing, **When** the promotion starts, **Then** it stops before it signs in anywhere and names what is missing.
7. **Given** the new version doesn't become healthy, or answers like a development environment, **When** it is checked before it gets traffic, **Then** it never gets any.
8. **Given** the new version has traffic, **When** it becomes unhealthy or returns too many server errors within 15 minutes, **Then** traffic goes back to the version before it, the ops log says so, and that commit isn't tried again.
9. **Given** everything went well, **When** the promotion ends, **Then** the web app is the same commit as the API, and the ops log says which commit is live.

---

### User Story 3 - Production starts empty and safe (Priority: P1)

As the first management company, I start with a system that holds nothing but my own company, and nobody can use a development tool on it.

**Independent Test**: start the API as Production on an empty database, and find the company, no people, no communities and no development tools. Then create the first Company Administrator.

**Acceptance Scenarios**:

1. **Given** an empty database, **When** the API starts as Production, **Then** it creates the tables and holds only the management company and its default settings: no person, community, home or payment.
2. **Given** settings that ask for seed data, API documentation pages or test tools, **When** the API starts as Production, **Then** it has none of them.
3. **Given** a new Production without a Company Administrator, **When** the promotion ends, **Then** the person whose email is set for it gets an invitation to become the first one.
4. **Given** there is a Company Administrator, **When** a later promotion ends, **Then** nobody is invited and nothing changes.
5. **Given** a live Stripe key outside Production, or keys of which one is live and the other isn't, **When** the API starts, **Then** it refuses and says which setting is wrong, without showing a key.
6. **Given** no Stripe publishable key, **When** the web app is built for Production, **Then** the build fails.

---

### User Story 4 - A lost database can be brought back (Priority: P1)

As the maintainer, I know that Production's data can be restored, because it is done every day without me.

**Independent Test**: fill a database through the application, back it up, restore it into an empty one, compare every row, and start the API on the result.

**Acceptance Scenarios**:

1. **Given** a database with communities, people and payments, **When** it is backed up and restored into an empty database, **Then** every table has the same rows, and the API starts on it.
2. **Given** someone writes to the database during a backup, **When** the backup is checked, **Then** it matches the moment that it was taken.
3. **Given** a backup that is cut short, or that differs from what was recorded when it was taken, **When** it is restored, **Then** the restore fails and says so.
4. **Given** a database that holds data, **When** someone restores into it, **Then** it is refused and the data is untouched.
5. **Given** backups are on, **When** the daily backup runs, **Then** it is kept for 35 days apart from the database, and has been restored and compared before the run is green.
6. **Given** the promotion switch is off, **When** the daily backup runs, **Then** it still takes a backup.

---

### User Story 5 - Environments that share a domain don't undo each other (Priority: P2)

As a resident, I am limited by my own use and not by everyone's, in Dev and in Production alike.

**Independent Test**: with a zone that has Dev's edge rule, add Production's, change it, and find Dev's as it was.

**Acceptance Scenarios**:

1. **Given** the zone has Dev's edge rule, **When** Production's is added, changed or already right, **Then** Dev's stays as it is.
2. **Given** the zone has no rule yet, **When** an environment adds its own, **Then** requests for that environment's API, and for no other host, carry its secret.
3. **Given** the token may not manage the rule, **When** an environment is applied, **Then** the rest is applied, and the run has a warning.

### Edge Cases

- **First promotion**: there is no version to go back to. A new version that fails its checks gets no traffic, so the address keeps answering as it did.
- **Two promotions at once**: the second waits for the first.
- **The promotion stops halfway**, for example before the web app is deployed: the commit isn't live, so the next run does it again.
- **A migration ran before a version was rolled back**: the version before it runs on the new tables, so a migration must not remove what that version needs. The backup taken before the deployment is the way back if that isn't enough.
- **No failure for a day, but no deployment either**: the newest commit that is old enough stays the candidate, and it is already live.
- **No email settings**: the API runs without email. The first administrator can't be invited, and the promotion's report says so.

## Requirements *(mandatory)*

### Functional Requirements

**The switch (US1)**

- **FR-001**: Only jobs in the `prod` GitHub Environment MUST be able to use a Production credential. They MUST be in workflows that start only on a schedule or by hand, and MUST run only after a job that holds no Production credential has let them through. An automated check on every pull request MUST enforce this for all workflows.
- **FR-002**: Production's cloud account MUST accept this repository's sign-in only from a job on `main` in the `prod` Environment.
- **FR-003**: A refusal or a failure MUST be on the run's summary and on the ops log. The same reason twice in a row MUST be one comment. The switch being off, or nothing new to promote, isn't an error.

**Promotion (US2)**

- **FR-004**: The promotion MUST run daily, from `main`, and MUST pick the newest commit whose deployment to the proving environment, with its health and end-to-end checks, succeeded at least 24 hours ago. It MUST be refused if any deployment to, or infrastructure change of, that environment failed after that, also if it passed when it ran again, or if the last infrastructure change before it failed.
- **FR-005**: The proving environment MUST be Staging unless `PROD_SOAK_ENVIRONMENT` is `dev`.
- **FR-006**: The infrastructure plan MUST pass the plan gate of spec 010 before it is applied, and exactly the plan that passed MUST be applied.
- **FR-007**: Production MUST run the image that was scanned and that passed in the proving environment, not a new build. It MUST be identified by the digest that CI recorded, because a tag can be overwritten.
- **FR-008**: A backup MUST be taken before a version that may change the database is started.
- **FR-009**: The new version MUST be healthy, MUST be Production (no API documentation, no test tools), and MUST refuse a request without a sign-in, before it gets traffic.
- **FR-010**: For 15 minutes after it got traffic, the promotion MUST watch its health and the share of server errors, and send traffic back to the version before it if either is bad. A commit that was rolled back MUST NOT be tried again, and Production MUST NOT go back to a commit older than the live one, than one that already has the traffic, or than one that was rolled back. A version that was left behind by a failed promotion MUST NOT stop the next one.
- **FR-011**: The web app MUST be built from the same commit without Production credentials, and deployed only after the watch.

**The application in Production (US3)**

- **FR-012**: In Production the API MUST apply migrations when it starts, and MUST NOT seed data, show API documentation or offer test tools, whatever its settings say. It MUST check every setting before it touches the database.
- **FR-013**: The promotion MUST run spec 030's setup step with the email set for the first Company Administrator. It changes nothing once there is one, or while an invitation that was sent can still be accepted.
- **FR-014**: The API MUST refuse to start with a live Stripe key outside Production, or with a live and a test key together.
- **FR-015**: The API in Production MUST be able to send email, with settings that come from the infrastructure code and the secret store.

**Backup and restore (US4)**

- **FR-016**: A backup MUST hold the whole database as of one moment, with a record of each table's rows that the restored copy can be compared with.
- **FR-017**: Backups MUST be taken daily, independent of the switch, and be kept for 35 days in storage that isn't public and that refuses to delete one in its first 7 days.
- **FR-018**: Each daily backup MUST be restored into a throwaway database and compared. A pull request that touches migrations or the backup MUST run the same rehearsal on seeded data.
- **FR-019**: A restore MUST refuse a database that has any table.
- **FR-020**: Logs of these public workflows MUST NOT show data, names of people or how many records Production has.

**Edge (US5)**

- **FR-021**: Each environment MUST manage only its own edge rule, so that environments in one zone can coexist. This replaces the single ruleset that spec 014's FR-002a allowed.

### Key Entities

- **Promotion**: one try to make a commit live, with its result on the ops log.
- **Backup**: a dump of the database, and the record it can be compared with.

## Assumptions

- **Dev as the proving environment.** Decision D2 asks for a day on Staging, which doesn't exist. Dev runs the same checks on each merge, including the whole path from sign-up to payment (045), which needs test tools that Staging doesn't have. Using Dev is weaker than D2 in one way: Dev isn't set up like Production. So it isn't the default, and takes the maintainer's own variable.
- **The switch being off is a green run.** The sketch in spec 010 wanted a red one. A red run each day for the normal state would hide real failures.
- **Domains**: `nekohoa.com` for the app and `api.nekohoa.com` for the API, as the web app and specs 005 and 020 already have them.
- **Backups are separate from the switch**, because turning promotions off in an emergency shouldn't also stop backups. They have their own variable, `PROD_BACKUPS`, because there is nothing to back up before Production exists.
- **At most a day is lost.** The database provider can also go back to any moment within its history, which is 6 hours on the current plan. A variable raises that on a larger plan.
- **Test-mode Stripe keys are allowed in Production**, so that it can be tried before real money moves.
- **Documents aren't in the backup.** They are in Cloudflare R2. The issue asks for the database, and documents are a follow-up.
- **Text messages stay off in Production**, as in Dev ([#463](https://github.com/nbon12/hoa_management_system/issues/463)).

## Success Criteria *(mandatory)*

- **SC-001**: With the switch off, a merge starts nothing that can reach Production, checked on every pull request.
- **SC-002**: A rehearsal on every pull request that touches migrations or the backup restores a database with no row missing or changed, and the API starts on it.
- **SC-003**: Every way a promotion can be refused or fail ends with Production on the version it had, except when a check of the web app or the setup step fails after the watch.
- **SC-004**: Production on an empty database has no community, home or person.

## Constitution Alignment

- **§3 tenancy**: nothing here reads or changes community data, except whole-database backups.
- **§7 and §8**: no long-lived keys, secrets only in the `prod` Environment and the secret store, separate from Dev. New settings are validated at startup.
- **§10**: Production has its own database, service and storage.
- **§11**: each scenario maps to an automated test in [tasks.md](./tasks.md).
- **§14**: no approval step. What only the maintainer can supply is reported once on the issue, and everything stays off without it.
