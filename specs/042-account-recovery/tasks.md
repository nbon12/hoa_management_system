# Tasks: Account recovery

**Spec**: [spec.md](./spec.md) · **Plan**: [plan.md](./plan.md) · **Contract**: [contracts/account-recovery.md](./contracts/account-recovery.md)

## Slice 1: spec and design

- [x] T001 Spec, plan, contract and tasks
- [x] T002 Artboards from `design/screens.mjs`; point 037's design map, inventory and flow at them
- [x] T003 Independent critique of the rendered artboards, and fixes

## Slice 2: API (US1 to US4)

- [x] T004 Migration: `PasswordResets`, and the stamp on `RefreshTokens` (FR-003, FR-009)
- [x] T005 Sessions tied to the password: `sst` in access tokens, and the stamp checked on renewal (FR-009)
- [x] T006 Ask for a link: one answer, the limit per account, the email (FR-002, FR-003, FR-012)
- [x] T007 Check and use a link (FR-005, FR-006, FR-008, FR-009, FR-011)
- [x] T008 Change a password (FR-006, FR-007, FR-009 to FR-011)
- [x] T009 The newest link for end-to-end tests
- [x] T010 Integration tests for US1 to US4

## Slice 3: getting back in (US1)

- [x] T011 "Forgot password" on both sign-in pages, and the page behind it (FR-001)
- [x] T012 "Choose a new password" (FR-004, FR-005)

## Slice 4: changing it (US2, US3)

- [x] T013 The account menu (FR-013)
- [x] T014 "Password", in the resident, board and company areas (FR-007, FR-010)
- [x] T015 End-to-end test from "Forgot password" to being signed in (SC-001)
- [ ] T016 Note on the MVP board for M09, M11 and M13

## Tests per scenario

Filled in as each slice lands. `Reset` is `HOAManagementCompany.Tests/Integration/Auth/PasswordResetTests.cs`. `Change` is `HOAManagementCompany.Tests/Integration/Auth/PasswordChangeTests.cs`, which also holds the tests of the sign-in limit (`Limit`) and the end-to-end helper. `Forgot` and `Choose` are `neko-hoa/src/app/features/auth/forgot-password.component.spec.ts` and `reset-password.component.spec.ts` next to it. `Page` is `neko-hoa/src/app/features/account/password-page.component.spec.ts`, and `Menu` is `neko-hoa/src/app/shell/account-menu.component.spec.ts`. Their tests name the scenario. SC-001 is `neko-hoa/e2e/account-recovery.spec.ts`, which also changes the password and sees the other browser signed out.

| Scenario | Test |
|---|---|
| US1-AS1 | `Forgot` |
| US1-AS2 | `Reset.ALink_IsEmailedOnce_InAnyLetterCase_AndWorksForOneHour` |
| US1-AS3 | `PasswordLinkAnswerTests.AKnownAndAnUnknownEmail_GetTheSameAnswer_AfterTheSameTime` in the file of `Reset`, also with a slow and a failing mail service; `Forgot` |
| US1-AS4 | `Reset.SomethingThatIsntAnEmail_IsNamedAtTheField_AndNothingIsSent`; `Forgot` |
| US1-AS5 | `Reset.AWorkingLink_NamesTheAccount_ReplacesThePassword_AndTellsTheAccount`; `Choose` |
| US1-AS6 | `Reset.AUsedLink_IsRefused_AndChangesNothing`; `Choose` |
| US1-AS7 | `Reset.AnExpiredLink_IsRefused_AndChangesNothing`; `Choose` |
| US1-AS8 | `Reset.ALinkThatWasNeverIssued_IsRefused`; `Choose` |
| US1-AS9 | `Choose`, on opening and on saving |
| US1-AS10 | `Reset.APasswordThatBreaksARule_IsNamed_AndTheLinkStillWorks`; `Choose` |
| US1-AS11 and the Independent Test | `Reset.ALockedOutPerson_GetsBackIn_AtOnce` |
| US1-AS12 | `Reset.AWorkingLink_NamesTheAccount_ReplacesThePassword_AndTellsTheAccount`; `Choose` |
| US1-AS13 | `Reset.TheSameLinkTwiceAtOnce_ChangesThePasswordOnce` |
| US2-AS1 | `Menu`; `Page` |
| US2-AS2 | `Change.Changing_KeepsThisBrowserSignedIn_AndReplacesThePassword` and `Change.Changing_KeepsTheSelectedHome`; `Page` |
| US2-AS3 | `Change.AWrongCurrentPassword_IsNamed_AndChangesNothing`; `Page` |
| US2-AS4 | `Change.APasswordThatBreaksARule_IsNamed_AndChangesNothing`; `Page` |
| US2-AS5 | `Change.AfterTooManyWrongPasswords_EvenTheRightOneIsRefused`; `Page` |
| US2-AS6 | `Change.WithoutASession_ItIsRefused` |
| US3-AS1 | `Change.AChange_EndsTheOtherBrowser_AtItsNextRequest_AndNobodyElses` |
| US3-AS2 | `Change.AReset_EndsEveryBrowser_AndNobodyElses` |
| US3-AS3 | `Change.AConnectedAiApp_IsDisconnected` |
| US3-AS4 | `Change.ASessionMadeDuringTheChange_DoesntWork`, and `Change.ASessionMadeDuringTheChange_DoesntWork_WhenTheChangeGoesFirst` for the other order |
| US3-AS5 | `Change.AChange_EndsTheOtherBrowser_AtItsNextRequest_AndNobodyElses` and `Change.AReset_EndsEveryBrowser_AndNobodyElses` |
| US3 Independent Test | The three tests of US3-AS1 to AS3 |
| US4-AS1 | `Limit.ABurstFromOneClient_IsRefused_AndAnotherClientIsnt` |
| US4-AS2 | `Reset.TheSixthLinkInAnHour_IsNotSent_AndTheAnswerIsTheSame` |
| US4-AS3 | `Reset.NoLinkPasswordOrAddress_IsLoggedOrStored` |
| US4 Independent Test | The tests of US4-AS1 and AS2 |
| FR-015 | `EmailChange_WithoutTheCurrentPassword_IsRefused_AndKeepsTheCodeUsable` and `VerifiedEmailChange_AppliesOnConfirm_AndSyncsTheLoginIdentity` in `HOAManagementCompany.Tests/Integration/Security/OwnerProfileTests.cs` |
