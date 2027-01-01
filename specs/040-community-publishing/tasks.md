# Tasks: Announcements and Events

**Spec**: [spec.md](./spec.md) · **Plan**: [plan.md](./plan.md) · **Contract**: [contracts/posts.md](./contracts/posts.md)

## Slice 1: spec and design

- [x] T001 Spec, plan, contract and tasks
- [x] T002 Artboards from `design/screens.mjs`; point 037's design map, inventory and flow at them
- [x] T003 Independent critique of the rendered artboards, and fixes

## Slice 2: API (US1, US2)

- [ ] T004 Migration: publishing, version, author and removal columns, and `OutboxMessage.PostId` (FR-002 to FR-007)
- [ ] T005 `ManagePosts` capability (FR-001)
- [ ] T006 Field and time rules, with unit theories (FR-002, FR-003, FR-008)
- [ ] T007 `PostService` and endpoints: list, options, read, create, edit, remove (FR-002 to FR-007)
- [ ] T008 `VisibleToResidents` in every resident query, and the order of announcements (FR-004)
- [ ] T009 Integration tests for US1 and US2

## Slice 3: screens (US1, US2)

- [ ] T010 Posts service, list page and menu entry, with tests and stories (FR-001)
- [ ] T011 Announcement and event forms, with tests and stories
- [ ] T012 Resident announcements, calendar and dashboard: community time, every month, no dead controls (FR-008, FR-015)

## Slice 4: email (US3)

- [ ] T013 Recipients, renderer, daily limit, and queuing with the post (FR-009, FR-012, FR-013)
- [ ] T014 Post mail kept apart in the dispatcher; the send route and the job (FR-010, FR-011)
- [ ] T015 Scheduler job in `infra/`
- [ ] T016 Email choice, confirmation and progress in the app
- [ ] T017 Note on the MVP board for M09

## Slice 5: who is coming (US4)

- [ ] T018 Answers counted from rows, closed when they should be; names for editors (FR-014)
- [ ] T019 Emails when an event changes or is removed
- [ ] T020 Answering on the calendar, and who is coming on the event page
- [ ] T021 End-to-end test from publishing to a resident's page (SC-001)

## Tests per scenario

Filled in as each slice lands.

| Scenario | Test |
|---|---|
