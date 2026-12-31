# Tasks: MVP Design Foundation

**Spec**: [spec.md](./spec.md) · **Plan**: [plan.md](./plan.md)

## Slice 1: design map, artboards and checks (US1)

- [x] T001 Write `design/inventory.md`, `design/flows.md`, `design/patterns.md` and `design/design-map.json`
- [x] T002 Add the artboard builder in `neko-hoa/scripts/artboards/` and the `artboards` npm script
- [x] T003 Draw the screens in `design/screens.mjs` and generate `design/artboards/`
- [x] T004 Add the design checks in `neko-hoa/design-tests/`, the `test:design` npm script and the CI step
- [x] T005 Fix the contrast of primary buttons, links and muted text in `neko-hoa/src/styles.scss`
- [x] T006 Have an independent subagent critique the rendered artboards, and fix what it finds

## Slice 2: lists (US2)

- [ ] T007 State panel, with tests and stories
- [ ] T008 List table, with tests and stories

## Slice 3: forms, confirmation, import (US3 to US5)

- [ ] T009 Form field and edit form, with tests and stories
- [ ] T010 Confirm dialog, with tests and stories
- [ ] T011 File import, with tests and stories
- [ ] T012 Patch notes, and a note on the MVP board

## Tests per scenario

| Scenario | Test |
|---|---|
| US1-AS1, AS2, AS4 | `neko-hoa/design-tests/design-map.spec.ts`, by scenario number |
| US1-AS3 | `neko-hoa/design-tests/artboards.spec.ts`, "… works at phone / desktop width" |
| US1-AS5 | `neko-hoa/design-tests/artboards.spec.ts`, "a new spec's artboards are found with no change to the checks" |
| US2 to US5 | Added with slices 2 and 3 |
