# Tasks: Announcements and Events

**Spec**: [spec.md](./spec.md) · **Plan**: [plan.md](./plan.md) · **Contract**: [contracts/posts.md](./contracts/posts.md)

## Slice 1: spec and design

- [x] T001 Spec, plan, contract and tasks
- [x] T002 Artboards from `design/screens.mjs`; point 037's design map, inventory and flow at them
- [x] T003 Independent critique of the rendered artboards, and fixes

## Slice 2: API (US1, US2)

- [x] T004 Migration: publishing, version, author and removal columns, and `OutboxMessage.PostId` (FR-002 to FR-007)
- [x] T005 `ManagePosts` capability (FR-001)
- [x] T006 Field and time rules, with unit theories (FR-002, FR-003, FR-008)
- [x] T007 `PostService` and endpoints: list, options, read, create, edit, remove (FR-002 to FR-007)
- [x] T008 `VisibleToResidents` in every resident query, and the order of announcements (FR-004)
- [x] T009 Integration tests for US1 and US2

## Slice 3: screens (US1, US2)

- [x] T010 Posts service, list page and menu entry, with tests and stories (FR-001)
- [x] T011 Announcement and event forms, with tests and stories
- [x] T012 Resident announcements, calendar and dashboard: community time, every month, no dead controls (FR-008, FR-015)

## Slice 4: email (US3)

- [x] T013 Recipients, renderer, daily limit, and queuing with the post (FR-009, FR-012, FR-013)
- [x] T014 Post mail kept apart in the dispatcher; the send route and the job (FR-010, FR-011)
- [x] T015 Scheduler job in `infra/`
- [x] T016 Email choice, confirmation and progress in the app
- [x] T017 Note on the MVP board for M09

## Slice 5: who is coming (US4)

- [x] T018 Answers counted from rows, closed when they should be; names for editors (FR-014)
- [x] T019 Emails when an event changes or is removed
- [x] T020 Answering on the calendar, and who is coming on the event page
- [x] T021 End-to-end test from publishing to a resident's page (SC-001)

## Tests per scenario

Filled in as each slice lands. `Announcements` is `HOAManagementCompany.Tests/Integration/Posts/AnnouncementPostsTests.cs`, and `Events` is `HOAManagementCompany.Tests/Integration/Posts/EventPostsTests.cs`. `Mail` is `HOAManagementCompany.Tests/Integration/Posts/PostMailTests.cs`, and `Answers` is `HOAManagementCompany.Tests/Integration/Posts/EventAnswersTests.cs`. `Event` is `neko-hoa/src/app/features/community/calendar/event-item.component.spec.ts`. On the screens, `List` is `neko-hoa/src/app/features/board/posts/posts-page.component.spec.ts`, `Form` is `neko-hoa/src/app/features/board/posts/post-page.component.spec.ts`, and `Calendar` is `neko-hoa/src/app/features/community/calendar/calendar.component.spec.ts`; their tests name the scenario.

| Scenario | Test |
|---|---|
| US1-AS1 | `Announcements.APublishedAnnouncement_IsSeenByThatCommunitysResidents_AndNobodyElses`; `Form` |
| US1-AS2 | `Announcements.AScheduledAnnouncement_AppearsAtItsTime_AndNotBefore`; `Form` |
| US1-AS3 | `Announcements.ADraft_IsNeverSeen_UntilItIsPublished`; `Form` |
| US1-AS4 | `Announcements.OnlyEditorsOfTheCommunity_MayListReadWriteOrRemove` and `Announcements.AnotherCommunitysPost_UnderMyOwnAddress_IsRefusedTheSameWay` |
| US1-AS5 | `Announcements.ChangingAPublishedAnnouncement_ShowsAtOnce_AndKeepsItsTimeAndAuthor`; `Form` |
| US1-AS6 | `Announcements.PinnedAnnouncementsComeFirst_ThenTheNewest`; `neko-hoa/src/app/features/community/announcements/announcements.component.spec.ts` |
| US1-AS7 | `Announcements.SavingAnOlderCopy_IsRefused_AndKeepsTheOtherChange` and `Announcements.TwoSavesAtOnce_KeepExactlyOne`; `Form`, which keeps what was typed |
| US1-AS8 | `Announcements.ARemovedPost_IsGoneForEveryone_AndKeptForTheRecord`; `List` and `Form`, which ask first |
| US1-AS9 | `Announcements.EachProblemIsNamedAtItsField_AndNothingIsSaved`; every rule in `PostRulesTests`; `Form` |
| US1-AS10 | `Announcements.TheList_ShowsBothKinds_WithStatusDatesAndCounts`, `Announcements.TheList_FiltersSearchesSortsAndPages` and `Announcements.TheList_Shows25AtATime`; `List` |
| US1-AS11 | `ArchivedCommunityWritesTheoryTests`, the "announcement" and "event" rows |
| US2-AS1 | `Events.APublishedEvent_IsOnItsCommunitysCalendar_AtTheTimeTyped_InThatCommunitysZone`; `Form` |
| US2-AS2 | `Events.ADraftOrScheduledEvent_IsNotThere_AndCantBeAnswered_UntilItsTime` |
| US2-AS3 | `Events.AnEventThatIsOver_OrPublishedTooLate_IsRefusedAtThatField` and `Events.AnEventThatIsOver_CanStillBeCorrected_ButNotMovedWithinThePast` |
| US2-AS4 | `Calendar`, "shows an event on its community day, at its community time"; `Events.TonightsEvent_StaysOnTheDashboard_AfterMidnightUtc` |
| US2-AS5 | `Calendar`, "the timeline lists every coming event under its own month and year" |
| US3-AS1 | `Mail.PublishingWithTheEmail_SendsEachResidentOne_AndNobodyElse` (the number); `Form`, which asks first; `List`, which shows the progress |
| US3-AS2 | `Mail.PublishingWithTheEmail_SendsEachResidentOne_AndNobodyElse` and `Mail.AnEventsEmail_SaysWhenAndWhere_InCommunityTime` |
| US3-AS3 | `Mail.AScheduledPost_IsEmailedOnce_ByTheFirstRunAfterItsTime`; its schedule in `SchedulerJobsTests`, "community_send_posts" |
| US3-AS4 | `Mail.NobodyIsEmailed_AboutAPostThatNeverCameOut` and `Mail.ArchivingACommunity_StopsEmailsThatAreWaiting` |
| US3-AS5 | `Mail.RemovingAPost_StopsTheEmailsThatHaventGoneOut` |
| US3-AS6 | `Mail.AResidentWhoDoesntWantThem_IsNeitherCountedNorEmailed` |
| US3-AS7 | `Mail.AnEleventhEmailedPostInADay_IsRefused_ButNotWithoutTheEmail`; `Form` |
| US3-AS8 | `Mail.TheJob_NeedsTheSchedulersSecret` |
| FR-011 | `Mail.OtherMail_DoesntWaitForPostMail_AndDoesntSendIt` |
| SC-003 | `Mail.PublishingTo500Residents_AnswersInUnderFiveSeconds` |
| US4-AS1 | `Answers.ResidentsAnswer_AndEditorsSeeWhoIsGoing_ByNameAndHome`; `Event` |
| US4-AS2 | `Answers.ResidentsAnswer_AndEditorsSeeWhoIsGoing_ByNameAndHome`; `neko-hoa/src/app/features/board/posts/event-going.component.spec.ts` |
| US4-AS3 | `Answers.AnswersAtTheSameMoment_CountEachPersonOnce` |
| US4-AS4 | `Answers.AnEventThatDoesntAsk_OrHasStarted_TakesNoAnswer`; `Event` |
| US4-AS5 | `Answers.MovingAnEvent_EmailsThePeopleWhoAreGoing_Once` and `Answers.ChangingOnlyTheDetails_EmailsNobody`; `Form`, which asks first |
| US4-AS6 | `Answers.RemovingAnEvent_TellsThePeopleWhoAreGoing`; `List`, which says so first |
| US4-AS7 | `Answers.SomeoneWhoIsNoLongerAResident_IsntCountedNamedOrEmailed` |
| US4-AS8 | `Answers.OnlyEditorsOfTheCommunity_SeeNames` |
| SC-001 | `neko-hoa/e2e/posts.spec.ts`, in the per-PR environment |
