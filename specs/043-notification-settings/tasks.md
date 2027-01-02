# Tasks: Notification settings

**Spec**: [spec.md](./spec.md) · **Plan**: [plan.md](./plan.md) · **Contract**: [contracts/notification-settings.md](./contracts/notification-settings.md)

## Slice 1: spec and design

- [x] T001 Spec, plan, contract and tasks; point 006, 027, 030, 040 and 041 at this spec
- [x] T002 Artboards from `design/screens.mjs`; point 037's design map, inventory and flow at them
- [x] T003 Independent critique of the rendered artboards, and fixes

## Slice 2: API (US1 to US3)

- [x] T004 Migration: `NotificationChoices` (FR-003)
- [x] T005 The catalogue, and who wants a type (FR-001, FR-004)
- [x] T006 Read and change the settings (FR-002, FR-005, FR-008, FR-009)
- [x] T007 Senders ask when they queue: posts, architectural review, violation replies, added communities (FR-006)
- [x] T008 The outbox asks again when it sends (FR-007)
- [x] T009 Payment alerts for any of the caller's homes (FR-005)
- [x] T010 Integration tests for US1 to US3

## Slice 3: the page (US1, US3)

- [x] T011 "Notification settings", in the resident, board and company areas (FR-002, FR-003)
- [x] T012 Texts for failed payments on the page, and the link on the auto-pay page (FR-005, FR-013)

## Slice 4: from the email (US4)

- [x] T013 Signed links, added to emails when they are sent, and the mail apps' headers (FR-010 to FR-012)
- [x] T014 The page behind the link (FR-011)
- [x] T015 End-to-end test from an email to "off" (SC-003)

## Tests per scenario

`Settings` is `HOAManagementCompany.Tests/Integration/Notifications/NotificationSettingsTests.cs`. `Sweep` is `ArcSweepPreferencesTests.OptedOutBoardMember_GetsNoBoardEmail_OthersDo` in `HOAManagementCompany.Tests/Integration/Board/Architectural/ArcSweepTests.cs`. `Link` is `HOAManagementCompany.Tests/Integration/Notifications/UnsubscribeTests.cs`. `Page` is `neko-hoa/src/app/features/account/notifications-page.component.spec.ts`, `Menu` is `neko-hoa/src/app/shell/account-menu.component.spec.ts` and `Off` is `neko-hoa/src/app/features/auth/unsubscribe.component.spec.ts`, whose tests name the scenario.

| Scenario | Test |
|---|---|
| US1-AS1, US1-AS2 | `Settings.EachPersonSeesTheTypesOfTheirRoles_AsTheCatalogueStartsThem`; `Page` |
| US1-AS3 to US1-AS5, and the Independent Test | `Settings.TurningPostsOff_StopsThemAtTheOutbox_ForThisPersonOnly_UntilTheyAreOnAgain` |
| US1-AS4 and SC-001 for the other types | `Sweep`; `Settings.AManagerWhoTurnedRepliesOff_GetsNone_AndTheOtherManagerDoes`; `Settings.AnAdministratorWhoTurnedAddedCommunitiesOff_GetsNone_AndTheOtherDoes`; `FileRequestTests.Submit_SendsNoConfirmation_ToAResidentWhoTurnedItOff`; US3-AS2 |
| US1-AS6 | `ArcSweepPreferencesTests.OnTwoBoards_TurningATypeOffForOne_KeepsItForTheOther`, in the file of `Sweep` |
| US1-AS7 | `Settings.AnEmailThatWaits_IsDropped_WhenItsTypeIsTurnedOff`, `Settings.AnEditedPost_KeepsItsEmailsOptional`, `Settings.AFailedPaymentEmailThatWaits_IsDropped_WhenItIsTurnedOff` |
| US1-AS8 | `Page` |
| US1-AS9 | `Menu` |
| US1-AS10 | `Settings.SomebodyWithoutOptionalEmails_SeesOnlyWhatIsAlwaysOn`; `Page` |
| US2-AS1 | `Settings.AnAlwaysOnType_CantBeTurnedOff_AndStillGoesOut` |
| US2-AS2, and the Independent Test with US2-AS1 | `Settings.APlaceWithoutTheRole_IsRefused_AndNothingIsStored` |
| US2-AS3 | `Settings.AnEndedRole_IsGoneFromThePage_AndItsChangeIsRefused`; `Page` |
| US2-AS4 | `Settings.WithoutASession_ItIsRefused` |
| US2-AS5 | `Settings.TurningPostsOff_StopsThemAtTheOutbox_ForThisPersonOnly_UntilTheyAreOnAgain` |
| US2-AS6 | `Settings.AnUnknownType_OrAMissingField_IsRefused` |
| US2-AS7 | `Settings.AChange_IsLogged_WithoutAnAddress` |
| US3-AS1, and the Independent Test | `Settings.ExistingPaymentAlertChoices_AreShown_AndStillFollowed` |
| US3-AS2, US3-AS3 | `Settings.FailedPaymentEmails_FollowTheSwitchOfTheirHome_WithTheConsentRecorded`; `Page` |
| US3-AS4 | `Settings.Texts_AreTurnedOnPerHome_WithANumberAndConsent`; `Page` |
| A STOP reply while the page is open (edge case, 006 US3-AS9) | `006 US3-AS9` in `Page`; `SmsStopTests.PageLoadedBeforeTheStop_SavingEmail_LeavesSmsOff` |
| US3-AS5 | `043 US3-AS5` in `neko-hoa/src/app/features/payments/recurring/recurring.component.spec.ts` |
| US4-AS1, US4-AS3, US4-AS4, and the Independent Test | `Link.TheLinkInAnEmail_NamesTheType_AndTurnsItOff_ForThatPlaceOnly`, `Link.LinksForAHomeAndACompany_NameThem_AndTurnThemOff`; `Off` |
| US4-AS2 | `Link.AnAlwaysOnEmail_LinksToTheSettings_AndHasNoLinkToTurnItOff` |
| US4-AS5 | `Link.ALinkThatWeDidntSign_IsRefused_AndChangesNothing`; `Off` |
| US4-AS6 | `Link.AMailAppsOwnButton_TurnsItOff_WithOneRequest`; `SesEmailProviderTests.An_optional_email_carries_the_unsubscribe_headers`; `NotificationLinksTests` |
| SC-003 | `neko-hoa/e2e/notification-settings.spec.ts` |
| FR-001 | `Settings.EveryKindOfOutboxEmail_IsInTheCatalogueOnce` |
