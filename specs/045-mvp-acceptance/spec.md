# Feature Specification: MVP acceptance

**Feature Branch**: `045-mvp-acceptance`
**Created**: 2027-01-02
**Status**: Draft
**Input**: MVP chunk M13, issue [#443](https://github.com/nbon12/hoa_management_system/issues/443): "Prove it: a new HOA from sign-up to first payment, with no seed data".

## Context

The MVP is done when a management company can set up a real HOA and run it with no engineer and no seed data (`docs/mvp/plan.md`). Each feature has its own tests, but most of them start from seeded homes, charges or people. This one starts from nothing, goes through all of it in the order a company would, and decides whether the MVP works.

It adds no feature. It is one end-to-end suite, where it runs, and what has to be true so that it can run again and again on a shared environment.

## Terms

- **The journey**: the suite in `neko-hoa/e2e/mvp-journey.spec.ts`. Its tests are chapters of one story and run in order.
- **Seed data**: records that only code can create. The journey starts from the two that every deployment has: the management company and its first Company Administrator (030).

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A company takes a new community live (Priority: P1)

As a Company Administrator, I add a community, appoint its manager, import its homes and mark it Active, all in the app.

**Independent Test**: sign in as the first Company Administrator and end with an Active community that has a manager and two homes, none of which existed before.

**Acceptance Scenarios**:

1. **Given** only the company and its administrator, **When** I add a community and invite a manager by email, **Then** it is Onboarding and can't be marked Active yet, and the manager signs up from the email and lands on a community that has no homes.
2. **Given** a manager, **When** I import a file with two homes, invite their owners and mark the community Active, **Then** the file is checked before anything is saved, both homes are listed, and the community says "Active".

---

### User Story 2 - Owners are charged, and one pays (Priority: P1)

As an owner, I sign up from my invitation, see what I owe and pay it by card.

**Independent Test**: from two invitations, end with one home that owes nothing and has a receipt, and one that still owes its dues and has auto-pay.

**Acceptance Scenarios**:

1. **Given** the community went live, **When** each invited owner signs up from their email, **Then** they land on their own home and owe $0.00.
2. **Given** both homes' dues are due, **When** the dues job runs, and then runs again, **Then** each statement shows its own home's dues exactly once and that amount as the balance.
3. **Given** an owner owes $185.00, **When** they pay it with a test card, **Then** they get a receipt with a confirmation number and only the card's last four digits, the payment says "Succeeded", and the balance is $0.00. **Then** the other home still owes $210.50, and the manager's Balances page shows both amounts.
4. **Given** the other owner has no auto-pay, **When** they set it up with a test card and accept the authorization, **Then** auto-pay is on with that card's last four digits, also after the page is loaded again.

---

### User Story 3 - The manager runs the community (Priority: P1)

As a Community Manager, I publish news and an event, and follow a violation from the record to the end.

**Independent Test**: end with one announcement, one event and one closed violation that only its owner saw.

**Acceptance Scenarios**:

1. **Given** an Active community without posts, **When** I publish an announcement and an event, **Then** a resident reads that one announcement and finds the event in the calendar.
2. **Given** a home with a resident, **When** I record a violation, **Then** its owner opens it and replies that it is fixed, I see the reply and close it, and the owner sees that it is closed. Another resident never sees it.

---

### User Story 4 - A locked-out resident gets back in (Priority: P1)

**Independent Test**: lock an account with wrong passwords, and end signed in with a new one.

**Acceptance Scenarios**:

1. **Given** ten wrong passwords have locked my account, so that even the right one is refused, **When** I ask for a link and choose a new password, **Then** I can sign in with it at once and see my home.

---

### User Story 5 - The proof runs by itself (Priority: P1)

As the maintainer, I know that the MVP still works without trying it, because nothing reaches Dev unless the journey passed there.

**Independent Test**: a pull request and a deployment to Dev each run the journey. If it fails, the pull request's check fails, and the deployment isn't promoted.

**Acceptance Scenarios**:

1. **Given** a pull request that changes the app, **When** its environment is up, **Then** the journey runs there, card payment included.
2. **Given** a merge to `main`, **When** the candidate is deployed to Dev, **Then** the journey runs against it before it gets any traffic.
3. **Given** earlier journeys left people who wrote in a violation's history, **When** the next run cleans up, **Then** those people stay, every other test user is removed, and the cleanup doesn't fail.

### Edge Cases

- **The 29th to the 31st**: due days go up to 28 and a community isn't charged for days before it went live, so no dues can fall due on the day of the run. The manager then charges the first month by hand, as they would have to, and the job must add nothing.
- **A chapter fails**: the rest are skipped. The retry starts again with a new community and new people.
- **Runs at the same time**: every run has its own community, people and email addresses.
- **What a run leaves behind**: an archived community, which the dues job doesn't charge.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: The journey MUST use no seeded community, home, charge, post, violation, manager or resident.
- **FR-002**: Everything a person does in the journey MUST be done in the app, in a browser. Only what no person does may go through the API: reading a link that would be in an email, running the scheduled dues job, entering the wrong passwords, and cleaning up.
- **FR-003**: The card MUST be a real Stripe test card, typed into Stripe's own form.
- **FR-004**: The journey MUST run in the environment of each pull request that gets one, and MUST pass on Dev before a new version gets traffic.
- **FR-005**: The journey MUST archive its community at the end, also when it failed. A run that was cancelled can't, so the next one MUST archive what is left from runs more than 15 minutes old.
- **FR-006**: The cleanup of test users MUST leave the ones whom a kept record names, and remove the others.

### Constitution Requirements

- **Tenant boundary**: the journey checks that one home's owner sees neither the other's balance nor their violation.
- **Security and abuse controls**: links from emails are read through the existing gate for test support (020-D FR-D11), which doesn't exist in Staging and Production. Files about failures on Dev aren't published, because they can contain the secret of that gate.
- **Quality gates**: xUnit for the cleanup. The journey is Playwright, as §9 allows outside Cypress's happy paths.
- **Executable & living spec**: each scenario's test carries its number, and [`tasks.md`](./tasks.md) lists them.
- **Spec independence & parallelism**: depends on 030, 038, 039, 006, 040, 041 and 042, all merged. A proof of the whole can't be split from its parts.
- **Autonomous delivery (no human steps)**: none.

## Success Criteria *(mandatory)*

- **SC-001**: The journey passes in a pull request's environment and on Dev, with the card payment.
- **SC-002**: It takes less than two minutes, so that running it on every change costs little.

## Assumptions

- **No clarifying questions were asked** (constitution §14). These are the defaults chosen.
- **The first Company Administrator is given.** Every deployment creates one from its settings (030). Nobody can sign up as a company.
- **The receipt is the one in the app.** Whether the email about it arrives depends on an email account that Dev doesn't have yet ([#463](https://github.com/nbon12/hoa_management_system/issues/463)). Issuing it is covered by 006's tests.
- **The journey blocks a deployment to Dev,** although that makes the deployment depend on Stripe's test mode. A version that can't take a payment isn't one to promote.
- **No screen is added,** so there is no design folder.
