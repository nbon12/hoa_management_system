# Tasks: Dues and Charges

**Spec**: [spec.md](./spec.md) · **Plan**: [plan.md](./plan.md) · **Contract**: [contracts/dues.md](./contracts/dues.md)

## Slice 1: spec and design

- [x] T001 Spec, plan, contract and tasks
- [x] T002 Artboards from `design/screens.mjs`; point 037's design map, inventory and flow at them
- [x] T003 Independent critique of the rendered artboards, and fixes

## Slice 2: dues (US1)

- [ ] T004 Migration: dues month, who, why and undo columns on the ledger, the unique indexes, `DuesFrom`, and the dues settings table (FR-001, FR-002, FR-010, FR-011)
- [ ] T005 `DuesSchedule`: which months a home is due, as pure functions with unit theories (FR-001 to FR-003)
- [ ] T006 `DuesService` and the job route (FR-001, FR-004); `DuesFrom` set when a home is brought back or gets its first dues
- [ ] T007 `OpenCharges`, shared by the statement and the dashboard; the next due date on the payment page (FR-012)
- [ ] T008 Autopay previews and notices include coming dues (FR-015)
- [ ] T009 Scheduler job in `infra/`
- [ ] T010 Integration tests for US1

## Slice 3: late fee (US2)

- [ ] T011 `ManageDues`, the rule's routes, and when it takes effect (FR-005, FR-007)
- [ ] T012 Late fees in the job (FR-006)
- [ ] T013 The rule on the resident's property page (FR-016)
- [ ] T014 "Dues and late fees" in Community settings, with tests and stories

## Slice 4: balances API (US3, US4)

- [ ] T015 Balances list and a home's ledger (FR-008)
- [ ] T016 `ManageCharges`; charge, credit, check and undo (FR-009 to FR-014)
- [ ] T017 Integration tests for US3 and US4

## Slice 5: balances screens (US3, US4)

- [ ] T018 Balances page and menu entry, with tests and stories
- [ ] T019 A home's ledger and its dialogs, with tests and stories
- [ ] T020 End-to-end test from a manager's charge to the resident's statement
- [ ] T021 Note on the MVP board for M07, M10 and M13

## Tests per scenario

Filled in as each slice lands.
