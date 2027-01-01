# Tasks: Violations

**Spec**: [spec.md](./spec.md) · **Plan**: [plan.md](./plan.md) · **Contract**: [contracts/violations.md](./contracts/violations.md)

## Slice 1: spec and design

- [x] T001 Spec, plan, contract and tasks
- [x] T002 Artboards from `design/screens.mjs`; point 037's design map, inventory and flow at them
- [x] T003 Independent critique of the rendered artboards, and fixes

## Slice 2: API to record and read (US1, US2)

- [x] T004 Migration: `ViolationEvents`, `ViolationPhotos`, and the rule and version of a violation (FR-002, FR-003)
- [x] T005 `ViewViolations` and `ManageViolations` (FR-001)
- [x] T006 Field, date and photo rules, with unit theories (FR-002, FR-007, FR-013)
- [x] T007 Record with photos, history and the owner's email (FR-003, FR-006, FR-008, FR-009)
- [x] T008 Managers' list, read and photo (FR-001, FR-006, FR-011)
- [x] T009 Residents' list, read and photo (FR-005, FR-006)
- [x] T010 Integration tests for US1, and US2-AS1 to AS3 and AS8

## Slice 3: API to follow through (US2, US3)

- [ ] T011 Message, date, close and reopen (FR-003, FR-004, FR-009, FR-012)
- [ ] T012 Replies, and the managers' email (FR-003, FR-010)
- [ ] T013 Integration tests for US2 and US3

## Slice 4: managers' screens (US1, US3)

- [ ] T014 Violations service, photo shrinking and the list page with its menu entry (FR-001, FR-007)
- [ ] T015 Record a violation
- [ ] T016 A violation: details, photos, history and the four actions

## Slice 5: residents' screens (US2)

- [ ] T017 The list without dead controls, with rows that open (FR-014)
- [ ] T018 A violation with the reply form
- [ ] T019 End-to-end test from recording to closing (SC-001)
- [ ] T020 Note on the MVP board for M04, M10 and M13

## Tests per scenario

Filled in as each slice lands. `Record` is `HOAManagementCompany.Tests/Integration/Violations/RecordViolationTests.cs`, and `Mine` is `HOAManagementCompany.Tests/Integration/Violations/MyViolationsTests.cs`.

| Scenario | Test |
|---|---|
| US1-AS1 | `Record.Recording_SavesIt_StartsTheHistory_AndEmailsTheOwnerOnce` |
| US1-AS2 | `Record.Photos_AreKeptInStorage_AndServedOnlyByTheApi` and `Record.OneBadFile_RefusesTheWholeRequest` |
| US1-AS3 | `Record.EachProblemIsNamedAtItsField_AndNothingIsSaved`; every rule in `ViolationRulesTests` |
| US1-AS4 | `Record.TheSameRequestTwice_RecordsOneViolation_AndSendsOneEmail`, `Record.ARetry_IsToldItWasRecorded_EvenIfTheDatePassedOrStorageIsDown` and `Record.TheSameRequestTwiceAtOnce_RecordsItOnce_AndLeavesNoPhotoBehind` |
| US1-AS5 | `Record.AnEmailThatDidntReachTheOwner_IsShown`, the "noAddress" row |
| US1-AS6 | `Record.TheList_ShowsOpenOnesSoonestFirst_WithSignsAndCounts`, `Record.TheList_FiltersSearchesSortsAndPages` and `Record.TheList_SortsByHome_TheWayPeopleCount_AndShows25AtATime` |
| US1-AS7 | `Record.ABoardMember_ReadsEverything_AndRecordsNothing` |
| US1-AS8 | `Record.NobodyElse_MayListReadRecordOrOpenAPhoto` and `Record.AnotherCommunitysViolationOrPhoto_UnderMyOwnAddress_IsRefusedTheSameWay` |
| US1-AS9 | `Record.ARetiredHome_OrACommunityThatIsntActive_TakesNoViolation`; `ArchivedCommunityWritesTheoryTests`, "violation record" |
| US2-AS1 | `Mine.IReadMyHomesViolations_OpenOnesFirst_WithPhotosAndHistory` |
| US2-AS2 | `Mine.ANeighborsViolation_IsRefusedLikeOneThatDoesntExist`, for reading |
| US2-AS3 | `Mine.ALinkAboutMyOtherHome_Opens` |
| US2-AS8 | `Mine.OnceIAmNoLongerAResident_MyNextRequestIsRefused` |
