# Tasks: Board home

**Spec**: [spec.md](./spec.md) · **Plan**: [plan.md](./plan.md) · **Contract**: [contracts/board-home.md](./contracts/board-home.md)

## Slice 1: spec and design

- [x] T001 Spec, plan, contract and tasks
- [x] T002 Artboards from `design/screens.mjs`; point 037's design map and inventory at them
- [x] T003 Independent critique of the rendered artboards, and fixes

## Slice 2: API (US1, US2, US3)

- [x] T004 `CommunityFigures` and the descriptors of every number (FR-002 to FR-006)
- [x] T005 `link` in the answer, and reasons for numbers that aren't available (FR-003, FR-006, FR-007)
- [x] T006 The overview endpoint (FR-008)
- [x] T007 A test per number with known records, and tests for roles, failures and refusals (SC-001 to SC-003)

## Slice 3: Community Home (US1, US2, US3)

- [x] T008 Tiles, tables and definitions, with a state for each way of having no numbers (FR-001, FR-006)
- [x] T009 The page with its overview, and the community in its address (FR-001, FR-009)
- [x] T010 `/app/board/metrics` leads to Community Home (FR-010)
- [x] T011 Stories per state, and screenshots next to the artboard

## Slice 4: My Communities (US4)

- [x] T012 The list from the shared table, with roles in words, paging and an error state (FR-011)
- [x] T013 End-to-end journey from My Communities to a waiting item (SC-004)

## Tests per scenario

Filled in as each slice lands. `Home` is `HOAManagementCompany.Tests/Integration/Board/Home/BoardHomeTests.cs`. `Page` is `neko-hoa/src/app/features/board/community-home/community-home.component.spec.ts`, whose tests name the scenario. `Mine` is `neko-hoa/src/app/features/board/communities/communities.component.spec.ts`, and `MyCommunitiesEndpointTests` is in `HOAManagementCompany.Tests/Integration/Board/`.

| Scenario | Test |
|---|---|
| US1-AS1 | `Home.NeedsAttention_CountsWhatIsWaitingInMyCommunity` and `Home.NeedsAttention_SaysWhereEachNumberLeads`; `Page` |
| US1-AS2 | `Home.AnAccountant_GetsNothingAboutViolationsOrApplications`; `Page` |
| US1-AS3 | `Home.NothingWaiting_IsZero_NotUnavailable`; `Page` |
| US1-AS4 | `Home.OnlySomeoneWhoServesInTheCommunity_GetsItsNumbersOrOverview` |
| US1-AS5 | `Page` |
| US2-AS1 | `Home.DuesCollected_IsTheShareOfEachMonthsDuesThatIsPaid`; `Page` |
| US2-AS2 | `Home.HomesLate_CountsChargesOlderThan30And60Days_OfCurrentHomes`; `Page` |
| US2-AS3 | `Home.AutopayAccountsAndOpenViolations_AreCountedForMyCommunitysCurrentHomes`; `Page` |
| US2-AS4 | `Home.DoneInTheLast30Days_CountsOnlyWhatHappenedInside_AndStillStands`; `Page` |
| US2-AS5 | `Home.ANumberThatMakesNoSenseYet_SaysWhy_AndTheOthersStillShow`; `Page` |
| US2-AS6 | `Home.OneNumberThatFails_SaysSo_IsLogged_AndStopsNoOther`; `Page` |
| US2-AS7 | `Page` |
| US2-AS8 | `Page`; `neko-hoa/src/app/features/board/metrics/glossary-panel.component.spec.ts` |
| US2-AS9 | `Home.HomesLate_CountsChargesOlderThan30And60Days_OfCurrentHomes` and `Home.AutopayAccountsAndOpenViolations_AreCountedForMyCommunitysCurrentHomes` |
| US2-AS10 | `Home.AnAccountant_GetsNothingAboutViolationsOrApplications`; `Page` |
| US3-AS1 | `Home.TheOverview_IsTheCommunitysOwnRecord`; `Page` |
| US3-AS2 | `Home.TheOverview_IsTheCommunitysOwnRecord`, its empty fields; `Page` |
| US3-AS3 | `Page` |
| US3-AS4 | `Home.TheOverview_IsTheCommunitysOwnRecord`; `Page` |
| US4-AS1 | `Mine`; `MyCommunitiesEndpointTests.TwoRolesInOneCommunity_AreOneRow_AndOnlyWhatIServeInIsListed`; `neko-hoa/e2e/board-home.spec.ts`, which lands on Community Home |
| US4-AS2 | `Mine`; `MyCommunitiesEndpointTests.TwoRolesInOneCommunity_AreOneRow_AndOnlyWhatIServeInIsListed` |
| US4-AS3 | `Mine`; `MyCommunitiesEndpointTests.Pagination_LimitAndOffset_AreHonoured` |
| US4-AS4 | `Mine` |
| US4-AS5 | `neko-hoa/src/app/core/services/board-navigation.service.spec.ts`, "omits My Communities at exactly 1 community" |

SC-004 is `neko-hoa/e2e/board-home.spec.ts`.

Edge cases: shares in `HOAManagementCompany.Tests/Unit/CommunityFiguresTests.cs`, the community's clock in `Home.TodayAndThisMonth_FollowTheCommunitysClock`, and an archived community in US1-AS4's test.
