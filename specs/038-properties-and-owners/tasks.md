# Tasks: Homes and Owners

**Spec**: [spec.md](./spec.md) · **Plan**: [plan.md](./plan.md) · **Contract**: [contracts/homes.md](./contracts/homes.md)

## Slice 1: spec and design

- [x] T001 Spec, plan, contract and tasks
- [x] T002 Artboards from `design/screens.mjs`; point 037's design map, inventory and flow at them
- [x] T003 Independent critique of the rendered artboards, and fixes

## Slice 2: API to list, read, add and edit (US1)

- [x] T004 `ManageHomes` capability (FR-001)
- [x] T005 Field rules, owner name split and address key, with unit theories (FR-002, FR-004)
- [x] T006 `HomeService`: list, read, add, edit under the community lock (FR-001 to FR-005)
- [x] T007 Endpoints, rate limits and change events
- [x] T008 Integration tests for US1

## Slice 3: screens to list, add and edit (US1)

- [x] T009 `homes` settings section, on the server and in the registry
- [x] T010 Homes service, list page and form page, with tests and stories
- [x] T011 Resident pages that assumed seed values (due day ending, year built, one-word owner)
- [x] T012 030's spec: properties now come from the app

## Slice 4: import (US2)

- [x] T013 CSV reader and `HomeImportService`, with unit theories (FR-006, FR-007)
- [x] T014 Check and save endpoints, with integration tests
- [x] T015 Import page and template, with tests and stories

## Slice 5: invite owners (US3)

- [x] T016 Owner invitation endpoints, and revoking on an email change, with integration tests (FR-008 to FR-009a)
- [x] T017 "Invite owners" and "Invite owner" on the Homes page
- [x] T018 The journey from a new community to an owner's home, as one test (SC-001)
- [x] T019 Amend spec 017 and close #271 (FR-011)

## Slice 6: retire and bring back (US4)

- [x] T020 Retire and restore endpoints; retired homes left out of Residents, directory and inviting; autopay refused (FR-010)
- [x] T021 Retire and bring back on the Homes pages
- [x] T022 Patch notes, and a note on the MVP board for M04 and M11

## Tests per scenario

Filled in as each slice lands. `HomesTests` is `HOAManagementCompany.Tests/Integration/Homes/HomesTests.cs`.

| Scenario | Test |
|---|---|
| US1 Independent Test | `HomesTests.AHome_CanBeAdded_FoundByItsOwnersEmail_AndCorrected` |
| US1-AS1 | `HomesTests.ANewCommunity_HasNoHomes` |
| US1-AS2 | `HomesTests.AddingAHome_SavesItAndItsOwner_InThatCommunityOnly` |
| US1-AS3 | `HomesTests.TheList_IsPaged_InNaturalAddressOrder_WithAccessAndCounts` |
| US1-AS4 | `HomesTests.Search_FindsByAddressOwnerAndEmail_AndLeavesTheCountsAlone` |
| US1-AS5 | `HomesTests.AnEdit_ChangesOnlyWhatWasSent_AndResidentsSeeIt` |
| US1-AS6 | `HomesTests.AWrongField_IsNamed_AndNothingIsSaved`; every rule in `HomeRulesTests` |
| US1-AS7 | `HomesTests.AnAddressThatIsAlreadyAHome_IsRefused_WhenAddingAndWhenEditing` and `HomesTests.TheSameAddressTwiceAtOnce_IsAddedOnce` |
| US1-AS8 | `HomesTests.AManagerOfAnotherCommunity_GetsTheSame403_AsForOneThatDoesntExist` |
| US1-AS9 | `HomesTests.OnlyManagers_MaySeeOrChangeHomes` |
| US1-AS10 | `HomesTests.InAnArchivedCommunity_ACompanyAdministratorSeesTheHomes_ReadOnly`; `ArchivedCommunityWritesTheoryTests`, "home add" and "home edit" |
| US1-AS11 | `HomesTests.ANewHomesResident_CanUseEveryPageThatShowsTheHome` |
| US2-AS1 | `HomeImportEndpointTests.TheTemplate_HasExactlyTheImportsColumns_AndPassesOnceARowIsFilledIn` |
| US2-AS2 | `HomeImportEndpointTests.AGoodFile_IsPreviewedWithoutSaving_ThenSavedWhole` |
| US2-AS3 | `HomeImportEndpointTests.OneBadRow_SavesNothing_AndIsNamed` |
| US2-AS4 | `HomeImportTests.ARepeatedAddress_NamesTheRowOrTheHomeItRepeats` and `HomeImportEndpointTests.ARepeatedAddressInTheFile_SavesNothing` |
| US2-AS5 | `HomeImportTests.AWrongColumn_IsNamed` and `HomeImportEndpointTests.AMisspelledColumn_IsNamed_AndNothingIsSaved` |
| US2-AS6 | `HomeImportEndpointTests.AFileThatCantBeUsed_IsRefusedWithTheRuleItBreaks` |
| US2-AS7 | `HomeImportEndpointTests.AFileFromExcel_IsReadAsItLooks` and `HomeImportTests.Csv_ReadsCellsAndNumbersRowsAsASpreadsheetDoes` |
| US2-AS8 | `HomeImportEndpointTests.AHomeAddedAfterTheCheck_RefusesTheSave_AndNothingFromTheFileIsSaved` |
| US2-AS9 | `HomeImportEndpointTests.OnlyAManager_MayImport` |
| SC-002 | `HomeImportEndpointTests.TwoThousandHomes_AreCheckedAndSavedInTime` |
| US3-AS1, SC-001 | `OwnerInvitationTests.ANewCommunity_GoesFromNothing_ToAnOwnerSeeingTheirHome` |
| US3-AS2 | `OwnerInvitationTests.InvitingAllOwners_ReachesEachHomeThatNeedsIt_Once` and `OwnerInvitationTests.WhileTheCommunityIsBeingSetUp_InvitationsWait` |
| US3-AS3, AS6 | `OwnerInvitationTests.InvitingAllOwners_ReachesEachHomeThatNeedsIt_Once`; the "Invitation expired" label in `HomesTests.TheList_IsPaged_InNaturalAddressOrder_WithAccessAndCounts` |
| US3-AS4 | `OwnerInvitationTests.AnOwnerWhoCantBeInvited_IsNamed_AndTheOthersStillAre` |
| US3-AS5 | `OwnerInvitationTests.InvitingOneOwner_MarksTheHomeInvited` |
| US3-AS7 | `OwnerInvitationTests.ChangingTheOwnersEmail_RevokesTheInvitationToTheOldOne_AndNoOther` |
| US3-AS8 | `OwnerInvitationTests.OnlyAManager_MayInviteTheOwners` |
| US4-AS1 | `neko-hoa/src/app/features/community-settings/homes/home-status-dialog.component.spec.ts` and `neko-hoa/src/app/features/community-settings/homes/home-page.component.spec.ts`, by scenario number |
| US4-AS2 | `RetireHomeTests.RetiringAHome_EndsItsAutopayAndInvitations_AndKeepsItsHistory` |
| US4-AS3 | `RetireHomeTests.ARetiredHome_IsOnlyUnderRetired_AndNotCountedElsewhere` |
| Edge: charge in progress when the home is retired | `ArchivedCommunityProcessorWritesTests.AChargeSubmittedBeforeItsHomeWasRetired_Settles_AndPostsTheLedgerEntry` |
| Edge: one owner, several homes | `OwnerInvitationTests.AnOwnerOfTwoHomes_GetsAnInvitationForEach` |
| US3-AS7 and US4-AS2 during set-up | `OwnerInvitationTests.ChangingTheOwnersEmail_RevokesAnInvitationThatIsStillWaiting` and `RetireHomeTests.RetiringAHome_RevokesAnInvitationThatIsStillWaiting` |
| FR-011 | `OwnerInvitationTests.OnlySeedAndDevelopmentCode_IssuesClaimCodes` |
| US4-AS4 | `RetireHomeTests.ARetiredHome_TakesNoInvitationAndNoAutopay` |
| US4-AS5 | `RetireHomeTests.BringingAHomeBack_KeepsEverythingButAutopayAndInvitations` |
| US4-AS6 | `RetireHomeTests.OnlyAManagerOfTheCommunity_MayRetireOrBringBack` |
| FR-010: signed in to a current home | `RetireHomeTests.SomeoneWithACurrentHomeToo_IsSignedInToThatOne` |
| US4-AS7 | `RetireHomeTests.AResidentOfARetiredHome_CanStillBeRemoved`; `neko-hoa/src/app/features/community-settings/homes/home-residents.component.spec.ts` |
| US1, on screen | `neko-hoa/src/app/features/community-settings/homes/homes-section.component.spec.ts` and `neko-hoa/src/app/features/community-settings/homes/home-page.component.spec.ts`, by scenario number; US1-AS11 also in `neko-hoa/src/app/features/property/info/property-info.component.spec.ts` |
| US2, on screen | `neko-hoa/src/app/features/community-settings/homes/homes-import.component.spec.ts`, by scenario number |
| US3, on screen | `neko-hoa/src/app/features/community-settings/homes/invite-owners.component.spec.ts` and `neko-hoa/src/app/features/community-settings/homes/invite-owner-dialog.component.spec.ts`; the buttons in the specs of US1 |
| Every state, both widths | `neko-hoa/design-tests/stories.spec.ts`, "Screens/Homes …", "Screens/Home …", "Screens/Import homes …" and "Screens/Invite owners …" |
