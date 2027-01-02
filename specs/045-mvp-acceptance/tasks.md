# Tasks: MVP acceptance

**Spec**: [spec.md](./spec.md) · **Plan**: [plan.md](./plan.md)

- [x] T001 Spec, plan and tasks
- [x] T002 `helpers/stripe.ts` and `postDues`, shared with the older payment tests
- [x] T003 The journey (US1 to US4)
- [x] T004 The cleanup leaves people whom a kept record names (FR-006)
- [x] T005 `npm run e2e:mvp`, and the step before promotion on Dev (FR-004)
- [x] T006 Bring the specs 012 and 014 up to date, and the patch notes
- [x] T007 Fix what it found: card payments and auto-pay set-up submit Stripe's form before confirming

## Tests per scenario

`Journey` is `neko-hoa/e2e/mvp-journey.spec.ts`. Its tests start with the scenario's number.

| Scenario | Test |
|---|---|
| US1-AS1, US1-AS2 | `Journey` |
| US2-AS1, US2-AS2, US2-AS3, US2-AS4 | `Journey` |
| US3-AS1, US3-AS2 | `Journey` |
| US4-AS1 | `Journey` |
| US5-AS1 | The check "E2E against the PR preview", which runs `npm run e2e:playwright-dev` |
| US5-AS2 | The step "MVP journey (vs Dev preview)" of the job "Deploy to Dev" in `.github/workflows/test.yml` |
| US5-AS3 | `E2ECleanupKeepsAuthorsTests.ATestUserWhomAKeptRecordNames_Stays_AndTheOthersGo` and `.TheCleanup_KnowsEveryTableThatKeepsItsUser` in `HOAManagementCompany.Tests/Integration/DevTools/E2ECleanupEndpointTests.cs` |

The independent tests of US1 to US4 are the chapters of their story, run after the ones before them.
