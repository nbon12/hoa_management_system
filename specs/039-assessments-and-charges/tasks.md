# Tasks: Dues and Charges

**Spec**: [spec.md](./spec.md) · **Plan**: [plan.md](./plan.md) · **Contract**: [contracts/dues.md](./contracts/dues.md)

## Slice 1: spec and design

- [x] T001 Spec, plan, contract and tasks
- [x] T002 Artboards from `design/screens.mjs`; point 037's design map, inventory and flow at them
- [x] T003 Independent critique of the rendered artboards, and fixes

## Slice 2: dues (US1)

- [x] T004 Migration: dues month, who, why and undo columns on the ledger, the unique indexes, `DuesFrom`, and the dues settings table (FR-001, FR-002, FR-010, FR-011)
- [x] T005 `DuesSchedule`: which months a home is due, as pure functions with unit theories (FR-001 to FR-003)
- [x] T006 `DuesService` and the job route (FR-001, FR-004); `DuesFrom` set when a home is brought back or gets its first dues
- [x] T007 `OpenCharges`, shared by the statement and the dashboard; the next due date on the payment page (FR-012)
- [x] T008 Autopay previews and notices include coming dues (FR-015)
- [x] T009 Scheduler job in `infra/`
- [x] T010 Integration tests for US1

## Slice 3: late fee (US2)

- [x] T011 `ManageDues`, the rule's routes, and when it takes effect (FR-005, FR-007)
- [x] T012 Late fees in the job (FR-006)
- [x] T013 The rule on the resident's property page (FR-016)
- [x] T014 "Dues and late fees" in Community settings, with tests and stories

## Slice 4: balances API (US3, US4)

- [x] T015 Balances list and a home's ledger (FR-008)
- [x] T016 `ManageCharges`; charge, credit, check and undo (FR-009 to FR-014)
- [x] T017 Integration tests for US3 and US4

## Slice 5: balances screens (US3, US4)

- [x] T018 Balances page and menu entry, with tests and stories
- [x] T019 A home's ledger and its dialogs, with tests and stories
- [x] T020 End-to-end test from a manager's charge to the resident's statement
- [ ] T021 Note on the MVP board for M07, M10 and M13

## Tests per scenario

Filled in as each slice lands. `Dues` is `HOAManagementCompany.Tests/Integration/Dues/PostDuesTests.cs`, and `Schedule` is `HOAManagementCompany.Tests/Unit/Payments/DuesScheduleTests.cs`. `Fees` is `HOAManagementCompany.Tests/Integration/Dues/LateFeeTests.cs`, `Balances` is `HOAManagementCompany.Tests/Integration/Dues/BalancesTests.cs`, `Entries` is `HOAManagementCompany.Tests/Integration/Dues/ManualEntryTests.cs`, and `Rule` is `neko-hoa/src/app/features/community-settings/dues/dues-section.component.spec.ts`. On the screens, `List` is `neko-hoa/src/app/features/board/balances/balances-page.component.spec.ts` and `Ledger` is `neko-hoa/src/app/features/board/balances/home-ledger-page.component.spec.ts`; their tests name the scenario.

| Scenario | Test |
|---|---|
| US1-AS1, US1-AS2 | `Dues.AHome_IsChargedOnItsDueDay_AndNotAgainThatMonth` |
| US1-AS3, SC-002 | `Dues.TwoRunsAtTheSameMoment_ChargeOnce` and `Dues.TheDatabase_RefusesASecondChargeForAMonth` |
| US1-AS4 | `Dues.TheCharge_IsOnTheResidentsStatement_AndCanBePaid` |
| US1-AS5 | `Dues.TheDueDay_IsTheCommunitys_NotUtcs` |
| US1-AS6 | `Dues.AMissedMonth_IsCaughtUpOnce_UntilTheEndOfTheNext` |
| US1-AS7 | `Dues.RetiredHomes_HomesWithoutDues_AndCommunitiesThatArentActive_ArentCharged` and `Dues.AHomeRetiredWhileTheJobRuns_IsntCharged` |
| US1-AS8 | `Dues.AHomeThatStartsAfterItsDueDay_IsFirstChargedNextMonth` and `Dues.ACommunityThatStartsAfterTheDueDay_IsFirstChargedNextMonth` |
| US1-AS9 | `Dues.ChangingTheDuesOrDueDay_AppliesFromTheNextMonth` and `Dues.ALaterDueDay_DoesntBringASkippedMonthBack` |
| US1-AS10 | `Dues.OneHomeThatFails_DoesntStopTheOthers_AndIsChargedByTheNextRun` |
| US1-AS11 | `Dues.TheJob_NeedsTheSchedulersSecret` |
| US1-AS12 | `Dues.AFullBalanceDraft_IsAnnouncedWithTheDuesChargedBeforeIt` |
| US1-AS13 | `Dues.TheDashboard_ShowsSinceWhenTheBalanceIsDue_OrTheNextDueDay` |
| US2-AS1 | `Fees.WithoutARule_NoFeeIsCharged_OrMentioned`; `neko-hoa/src/app/features/property/info/property-info.component.spec.ts` |
| US2-AS2 | `Fees.UnpaidDues_GetOneFee_OnTheDayItIsDue_AndNeverAnother` |
| US2-AS3 | `Fees.UnpaidDues_GetOneFee_OnTheDayItIsDue_AndNeverAnother` and `Fees.TwoRunsAtTheSameMoment_ChargeOneFee` |
| US2-AS4 | `Fees.DuesThatArePaid_OrStillClearing_GetNoFee`, `Fees.OneMonthsFee_NeverMakesAnotherMonthLate_WhateverTheCommunitysOrder` and `Fees.DaysBeforeARestore_DontCount` |
| US2-AS5, FR-007 | `Fees.AStricterRule_DoesntReachBack` and `Fees.ALooserRule_KeepsItsStart` |
| US2-AS6 | `Fees.APaymentThatWasReturned_LeavesTheDuesUnpaid` |
| US2-AS7 | `Fees.SavingTheRule_SaysWhenItStarts_AndResidentsSeeIt` and `Fees.TheNextFee_IsNamed_EvenForDuesChargedTwoMonthsAgo`; `Rule`; `neko-hoa/src/app/features/property/info/property-info.component.spec.ts` |
| US2-AS8 | `Fees.AWrongRule_IsRefusedAtItsField_AndNothingIsSaved`; `Rule` |
| US2-AS9 | `Fees.OnlyManagersAndTheCompanysAdministrators_MayReadOrChangeTheRule`; `Rule` |
| US2-AS10 | `Fees.ARetiredHome_GetsNoFee` |
| FR-015, late fee | `Fees.AnAutopayNotice_IncludesTheLateFeeChargedBeforeTheDraft` |
| US3-AS1 | `Balances.Balances_ShowsWhoOwes_HighestFirst_WithSinceWhen` and `Balances.AnUndonePayment_DoesntCount` |
| US3-AS2 | `Balances.Balances_FiltersSearchesSortsAndPages` and `Balances.TwoThousandHomes_OpenInUnderTwoSeconds_25AtATime` |
| US3-AS3 | `Balances.Balances_ShowsWhoOwes_HighestFirst_WithSinceWhen` |
| US3-AS4, SC-005 | `Balances.ALedger_ShowsEveryEntry_NewestFirst_AndWhoMadeIt` |
| US3-AS5 | `Balances.OthersAreRefused_AndSoIsAnotherCommunitysHome` and `Balances.TheBoardAndAccountants_CanLook_ButNotChange` |
| US4-AS1, US4-AS2 | `Entries.ACharge_RecordsWhoAndWhy_AndTheResidentSeesAndPaysIt` |
| US4-AS3 | `Entries.ACredit_LowersTheBalance_AndMayPutTheHomeInCredit` |
| US4-AS4, US4-AS7 | `Entries.ACheck_IsRecordedOnce_UnlessTheFirstWasUndone` |
| US4-AS5 | `Entries.AWrongEntry_IsRefusedAtItsField_AndNothingIsAdded` |
| US4-AS6 | `Entries.TheSameEntrySentTwice_IsAddedOnce` |
| US4-AS8 | `Entries.UndoingAnEntry_AddsItsOpposite_AndLeavesItAsItWas` |
| US4-AS9 | `Entries.OnlinePayments_Undos_AndUndoneEntries_CantBeUndone` and `Entries.TwoPeopleUndoingTheSameEntry_UndoItOnce` |
| US4-AS10 | `Entries.ARetiredHome_CantBeCharged_ButTakesCreditsChecksAndUndos` |
| US4-AS11 | `Entries.OnlyTheCommunitysManagers_MayAddOrUndo` and `Balances.TheBoardAndAccountants_CanLook_ButNotChange` |
| US3-AS1 | `Balances.Balances_ShowsWhoOwes_HighestFirst_WithSinceWhen` and `Balances.AnUndonePayment_DoesntCount`; `List` |
| US3-AS2 | `Balances.Balances_FiltersSearchesSortsAndPages` and `Balances.TwoThousandHomes_OpenInUnderTwoSeconds_25AtATime`; `List` |
| US3-AS3 | `Balances.Balances_ShowsWhoOwes_HighestFirst_WithSinceWhen`; `List` |
| US3-AS4, SC-005 | `Balances.ALedger_ShowsEveryEntry_NewestFirst_AndWhoMadeIt`; `Ledger` |
| US3-AS5 | `Balances.OthersAreRefused_AndSoIsAnotherCommunitysHome` and `Balances.TheBoardAndAccountants_CanLook_ButNotChange`; `List` and `Ledger` |
| US4-AS1, US4-AS2 | `Entries.ACharge_RecordsWhoAndWhy_AndTheResidentSeesAndPaysIt`; `Ledger`; `neko-hoa/e2e/balances.spec.ts`, in the per-PR environment |
| US4-AS3 | `Entries.ACredit_LowersTheBalance_AndMayPutTheHomeInCredit`; `Ledger` |
| US4-AS4, US4-AS7 | `Entries.ACheck_IsRecordedOnce_UnlessTheFirstWasUndone`; `Ledger` |
| US4-AS5 | `Entries.AWrongEntry_IsRefusedAtItsField_AndNothingIsAdded`; `Ledger` |
| US4-AS6 | `Entries.TheSameEntrySentTwice_IsAddedOnce`; `Ledger` |
| US4-AS8 | `Entries.UndoingAnEntry_AddsItsOpposite_AndLeavesItAsItWas`; `Ledger` |
| US4-AS9 | `Entries.OnlinePayments_Undos_AndUndoneEntries_CantBeUndone` and `Entries.TwoPeopleUndoingTheSameEntry_UndoItOnce`; `Ledger` |
| US4-AS10 | `Entries.ARetiredHome_CantBeCharged_ButTakesCreditsChecksAndUndos`; `Ledger` |
| US4-AS11 | `Entries.OnlyTheCommunitysManagers_MayAddOrUndo` and `Balances.TheBoardAndAccountants_CanLook_ButNotChange`; `Ledger` |
| US4-AS12 | `ArchivedCommunityWritesTheoryTests`, the "ledger" rows |
| FR-010 | `Entries.WhoMadeAnEntry_IsKept_WhenTheAccountIsDeleted` |
| SC-001 | `Entries.AHomeAddedInTheApp_IsCharged_IsInBalances_AndIsPaidToZero` |
| SC-004 | `Balances.TwoThousandHomes_OpenInUnderTwoSeconds_25AtATime` |
| Edge cases, late fee | `Fees.UndoneDues_GetNoFee_AndAnUndoneFee_IsntChargedAgain` |
| FR-004 | `SchedulerJobsTests`, "payments_post_dues" and `Dues_ArePostedBeforeTheDaysFirstDraftRun` |
| FR-012, edge cases | `Schedule` |
| SC-003 | `Dues.FiveHundredHomes_AreChargedInUnderAMinute` |
