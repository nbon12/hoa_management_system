# Tasks: Notification settings

**Spec**: [spec.md](./spec.md) · **Plan**: [plan.md](./plan.md) · **Contract**: [contracts/notification-settings.md](./contracts/notification-settings.md)

## Slice 1: spec and design

- [x] T001 Spec, plan, contract and tasks; point 006, 027, 030, 040 and 041 at this spec
- [x] T002 Artboards from `design/screens.mjs`; point 037's design map, inventory and flow at them
- [x] T003 Independent critique of the rendered artboards, and fixes

## Slice 2: API (US1 to US3)

- [ ] T004 Migration: `NotificationChoices` (FR-003)
- [ ] T005 The catalogue, and who wants a type (FR-001, FR-004)
- [ ] T006 Read and change the settings (FR-002, FR-005, FR-008, FR-009)
- [ ] T007 Senders ask when they queue: posts, architectural review, violation replies, added communities (FR-006)
- [ ] T008 The outbox asks again when it sends (FR-007)
- [ ] T009 Payment alerts for any of the caller's homes (FR-005)
- [ ] T010 Integration tests for US1 to US3

## Slice 3: the page (US1, US3)

- [ ] T011 "Notification settings", in the resident, board and company areas (FR-002, FR-003)
- [ ] T012 Texts for failed payments on the page, and the link on the auto-pay page (FR-005, FR-013)

## Slice 4: from the email (US4)

- [ ] T013 Signed links, added to emails when they are sent, and the mail apps' headers (FR-010 to FR-012)
- [ ] T014 The page behind the link (FR-011)
- [ ] T015 End-to-end test from an email to "off" (SC-003)

## Tests per scenario

Each slice fills in its rows.

| Scenario | Test |
|---|---|
| US1-AS1 to AS10 | Slices 2 and 3 |
| US2-AS1 to AS7 | Slice 2 |
| US3-AS1 to AS5 | Slices 2 and 3 |
| US4-AS1 to AS6 | Slice 4 |
