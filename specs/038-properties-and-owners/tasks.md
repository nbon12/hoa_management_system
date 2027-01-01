# Tasks: Homes and Owners

**Spec**: [spec.md](./spec.md) · **Plan**: [plan.md](./plan.md) · **Contract**: [contracts/homes.md](./contracts/homes.md)

## Slice 1: spec and design

- [x] T001 Spec, plan, contract and tasks
- [x] T002 Artboards from `design/screens.mjs`; point 037's design map, inventory and flow at them
- [x] T003 Independent critique of the rendered artboards, and fixes

## Slice 2: API to list, read, add and edit (US1)

- [ ] T004 `ManageHomes` capability (FR-001)
- [ ] T005 Field rules, owner name split and address key, with unit theories (FR-002, FR-004)
- [ ] T006 `HomeService`: list, read, add, edit under the community lock (FR-001 to FR-005)
- [ ] T007 Endpoints, rate limits and change events
- [ ] T008 Integration tests for US1

## Slice 3: screens to list, add and edit (US1)

- [ ] T009 `homes` settings section, on the server and in the registry
- [ ] T010 Homes service, list page and form page, with tests and stories
- [ ] T011 Resident pages that assumed seed values (due day ending, year built, one-word owner)
- [ ] T012 030's spec: properties now come from the app

## Slice 4: import (US2)

- [ ] T013 CSV reader and `HomeImportService`, with unit theories (FR-006, FR-007)
- [ ] T014 Check and save endpoints, with integration tests
- [ ] T015 Import page and template, with tests and stories

## Slice 5: invite owners (US3)

- [ ] T016 Owner invitation endpoints, and revoking on an email change, with integration tests (FR-008 to FR-009a)
- [ ] T017 "Invite owners" and "Invite owner" on the Homes page
- [ ] T018 The journey from a new community to an owner's home, as one test (SC-001)
- [ ] T019 Amend spec 017 and close #271 (FR-011)

## Slice 6: retire and bring back (US4)

- [ ] T020 Retire and restore endpoints; retired homes left out of Residents, directory and inviting; autopay refused (FR-010)
- [ ] T021 Retire and bring back on the Homes pages
- [ ] T022 Patch notes, and a note on the MVP board for M04 and M11

## Tests per scenario

Filled in as each slice lands.
