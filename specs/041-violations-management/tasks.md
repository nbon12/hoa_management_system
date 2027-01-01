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

- [x] T011 Message, date, close and reopen (FR-003, FR-004, FR-009, FR-012)
- [x] T012 Replies, and the managers' email (FR-003, FR-010)
- [x] T013 Integration tests for US2 and US3

## Slice 4: managers' screens (US1, US3)

- [x] T014 Violations service, photo shrinking and the list page with its menu entry (FR-001, FR-007)
- [x] T015 Record a violation
- [x] T016 A violation: details, photos, history and the four actions

## Slice 5: residents' screens (US2)

- [x] T017 The list without dead controls, with rows that open (FR-014)
- [x] T018 A violation with the reply form
- [x] T019 End-to-end test from recording to closing (SC-001)
- [ ] T020 Note on the MVP board for M04, M10 and M13

## Tests per scenario

Filled in as each slice lands. `Record` is `HOAManagementCompany.Tests/Integration/Violations/RecordViolationTests.cs`, and `Mine` is `HOAManagementCompany.Tests/Integration/Violations/MyViolationsTests.cs`. `Follow` is `HOAManagementCompany.Tests/Integration/Violations/ViolationFollowThroughTests.cs`, and `Reply` is `HOAManagementCompany.Tests/Integration/Violations/ViolationReplyTests.cs`. On the managers' screens, `List`, `Form` and `Page` are `neko-hoa/src/app/features/board/violations/violations-page.component.spec.ts`, `record-violation.component.spec.ts` and `violation-page.component.spec.ts` next to it. On the residents' screens, `MyList` and `MyPage` are `neko-hoa/src/app/features/community/violations/violations.component.spec.ts` and `my-violation.component.spec.ts` next to it. Their tests name the scenario. SC-001 is `neko-hoa/e2e/violations.spec.ts`.

| Scenario | Test |
|---|---|
| US1-AS1 | `Record.Recording_SavesIt_StartsTheHistory_AndEmailsTheOwnerOnce`; `Form` |
| US1-AS2 | `Record.Photos_AreKeptInStorage_AndServedOnlyByTheApi` and `Record.OneBadFile_RefusesTheWholeRequest`; `Page` |
| US1-AS3 | `Record.EachProblemIsNamedAtItsField_AndNothingIsSaved`; every rule in `ViolationRulesTests`; `Form` |
| US1-AS4 | `Record.TheSameRequestTwice_RecordsOneViolation_AndSendsOneEmail`, `Record.ARetry_IsToldItWasRecorded_EvenIfTheDatePassedOrStorageIsDown` and `Record.TheSameRequestTwiceAtOnce_RecordsItOnce_AndLeavesNoPhotoBehind`; `Form` |
| US1-AS5 | `Record.AnEmailThatDidntReachTheOwner_IsShown`, the "noAddress" row; `Form` and `Page` |
| US1-AS6 | `Record.TheList_ShowsOpenOnesSoonestFirst_WithSignsAndCounts`, `Record.TheList_FiltersSearchesSortsAndPages` and `Record.TheList_SortsByHome_TheWayPeopleCount_AndShows25AtATime`; `List` |
| US1-AS7 | `Record.ABoardMember_ReadsEverything_AndRecordsNothing` and `Follow.OnlyAManagerOfTheCommunity_ChangesAnything`; `List` and `Page` |
| US1-AS8 | `Record.NobodyElse_MayListReadRecordOrOpenAPhoto` and `Record.AnotherCommunitysViolationOrPhoto_UnderMyOwnAddress_IsRefusedTheSameWay`; for changes, `Follow.OnlyAManagerOfTheCommunity_ChangesAnything` and `Follow.AnotherCommunitysViolation_CantBeChangedFromMine`; `Form` |
| US1-AS9 | `Record.ARetiredHome_OrACommunityThatIsntActive_TakesNoViolation`; `ArchivedCommunityWritesTheoryTests`, "violation record"; `Form` |
| US2-AS1 | `Mine.IReadMyHomesViolations_OpenOnesFirst_WithPhotosAndHistory`; `MyList` and `MyPage` |
| US2-AS2 | `Mine.ANeighborsViolation_IsRefusedLikeOneThatDoesntExist` and `Reply.ANeighbor_CantReply_AndIsToldTheSameAsForOneThatDoesntExist`; `MyPage` |
| US2-AS3 | `Mine.ALinkAboutMyOtherHome_Opens`; `MyPage` |
| US2-AS4 | `Reply.AReply_IsInTheHistoryWithMyName_AndEachManagerGetsOneEmail` and `Reply.ARetry_IsToldItWasSent_WhateverHappenedSince`; `MyPage` |
| US2-AS5 | `Reply.SayingItIsFixed_ShowsToTheManager_AndLeavesItOpen_UntilALaterNotYet`; `MyPage` |
| US2-AS6 | `Reply.AClosedViolation_TakesNoReply`; `MyPage` |
| US2-AS7 | `Reply.AnEmptyTooLongOrWrongReply_IsNamed_AndNotSaved`; `MyPage` |
| US2-AS8 | `Mine.OnceIAmNoLongerAResident_MyNextRequestIsRefused` and `Reply.SomeoneRemovedWhileReplying_IsRefused`; `MyPage` |
| US3-AS1 | `Follow.AMessage_IsInTheHistory_AndEmailedToTheOwnerOnce`; `Page` |
| US3-AS2 | `Follow.AnotherDate_ShowsTheOldAndTheNewOne`; `Page` |
| US3-AS3 | `Follow.Closing_SetsTodaysDate_AndEmailsTheNote`; `Page` |
| US3-AS4 | `Follow.AClosedViolation_CanOnlyBeReopened_WithAReasonAndADate`; `Page` |
| US3-AS5 | `Follow.TheHistory_NamesTheAuthorAndTimeOfEveryStatusChange_AfterTheyLeaveToo`; `Page` |
| US3-AS6 | `Follow.WhatChangedAfterIOpenedIt_StopsMyChange`; `Page` |
| US3-AS7 | `Follow.TwoManagersClosingAtOnce_CloseItOnce` |
| US3-AS8 | `Follow.AnEmailThatFailed_IsShownAtItsEntry`; `Page` |
