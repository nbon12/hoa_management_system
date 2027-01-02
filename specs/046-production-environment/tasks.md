# Tasks: Production environment, ready but switched off

**Spec**: [spec.md](./spec.md) · **Plan**: [plan.md](./plan.md)

## Slice 1: spec, and the application in Production (US3)

- [x] T001 Spec, plan and tasks
- [x] T002 Seeding and test tools are off in Production whatever the settings say, and migrations are on (FR-012)
- [x] T003 Refuse a live Stripe key outside Production, and mixed keys (FR-014)
- [x] T004 The Production build of the web app takes the Stripe publishable key and fails without it (US3-AS6)

## Slice 2: infrastructure (US1, US3, US5)

- [x] T005 `infra/environments/prod`, with a sign-in rule for `main` and the `prod` Environment (FR-002)
- [x] T006 Module inputs for database history, email settings and the setup job (FR-013, FR-015)
- [x] T007 The edge rule by reference, in place of the zone's ruleset (FR-021)
- [x] T008 Validate and test the Production root on pull requests, without credentials

## Slice 3: backup and restore (US4)

- [x] T009 Backup, restore and compare scripts (FR-016, FR-019, FR-020)
- [x] T010 The rehearsal in CI on seeded data, up to a running API (FR-018)
- [x] T011 The daily backup with its own rehearsal, and the bucket's rules (FR-017, FR-018)

## Slice 4: promotion (US1, US2)

- [x] T012 Choose the commit, and report once (FR-003 to FR-005)
- [x] T013 Deploy, check, watch and go back (FR-007 to FR-011)
- [x] T014 The workflow, and the check that no other way into Production exists (FR-001, FR-006)
- [x] T015 Runbook, and spec 010's sketch replaced by what was built

## Tests per scenario

| Scenario | Test |
|---|---|
| US1-AS1 | `.github/scripts/assert-prod-guarded.py` on every pull request; `test_the_repository_is_guarded` and `test_each_way_around_the_gate_fails` in `.github/scripts/test_prod_guarded.py` |
| US1-AS2 | `scripts/tests/prod-promote-decide.test.sh`, the case US1-AS2; `test_each_way_around_the_gate_fails` |
| US1-AS3 | `scripts/tests/prod-promote-decide.test.sh` and `scripts/tests/ops-log.test.sh`, the cases US1-AS3 |
| US1-AS4 | `only_main_in_the_prod_environment_can_sign_in` in `infra/environments/prod/tests/production.tftest.hcl` |
| US2-AS1 to US2-AS3 | `scripts/tests/prod-promote-decide.test.sh`, the cases that name them |
| US2-AS4 | `test_the_plan_passes_the_gate_before_exactly_that_plan_is_applied` in `.github/scripts/test_prod_guarded.py`; the `plan` cases of `scripts/tests/prod-promotion-gate.test.sh` |
| US2-AS5 | `scripts/tests/prod-deploy.test.sh`, the case US2-AS5; `test_a_commit_that_is_live_or_was_rejected_changes_nothing`; `scripts/tests/prod-report.test.sh` |
| US2-AS6 | `scripts/tests/prod-deploy.test.sh` and `scripts/tests/prod-promote-decide.test.sh`, the cases US2-AS6; `test_the_steps_are_in_order` |
| US2-AS7 | `scripts/tests/prod-deploy.test.sh`, the cases US2-AS7; `scripts/tests/db-rehearsal.test.sh`, the same check against the real API |
| US2-AS8 | `scripts/tests/prod-deploy.test.sh`, the cases US2-AS8; `test_only_a_bad_watch_rejects_a_commit_and_anything_but_a_good_one_goes_back`; `scripts/tests/prod-report.test.sh` |
| US2-AS9 | `scripts/tests/prod-deploy.test.sh`, the case US2-AS9; `test_the_watch_looks_at_what_got_the_traffic`; `test_the_web_app_is_the_same_commit_and_built_without_credentials`; `scripts/tests/prod-report.test.sh` |
| US3-AS1 | `ProductionStartTests.AnEmptyDatabase_GetsItsTables_AndNothingElse` |
| US3-AS2 | `ProductionStartTests.SettingsThatAskForDevelopmentTools_AreIgnored`, `StartupConfigTests.Production_ForcesSeedAndSwaggerOff_EvenIfConfigEnablesThem` |
| US3-AS3 | `scripts/tests/prod-deploy.test.sh`, the case US3-AS3; `the_api_is_production_and_can_send_email` in `infra/environments/prod/tests/production.tftest.hcl`; `SetupStepTests.NoAdministrator_AndNoAccount_SendsAnInvitationFromTheSetupStep` |
| US3-AS4 | `SetupStepTests.ASecondRun_ChangesNothing` |
| US3-AS5 | `StripeOptionsValidatorTests.ALiveKeyOutsideProduction_Fails_WithoutShowingIt`, `StripeOptionsValidatorTests.KeysOfDifferentModes_Fail`, `StartupValidationTests.ALiveStripeKeyOutsideProduction_AbortsStartup`, `ProductionStartTests.ABadSetting_StopsTheStart_BeforeTheDatabaseIsTouched` |
| US3-AS6 | `neko-hoa/scripts/stripe-key.test.mjs` |
| US4-AS1 to US4-AS4 | `scripts/tests/db-rehearsal.test.sh`, the cases that name them, run by `.github/workflows/db-restore-rehearsal.yml` |
| US4-AS5 | `scripts/tests/prod-backup.test.sh`; `backups_are_private_and_kept` in `infra/environments/prod/tests/production.tftest.hcl` |
| US4-AS6 | `scripts/tests/prod-promotion-gate.test.sh`, the case for `backups`; `test_the_backup_gate` in `.github/scripts/test_prod_guarded.py` |
| US5-AS1 | `scripts/tests/edge-rule.test.sh`, the three cases named US5-AS1 |
| US5-AS2 | `scripts/tests/edge-rule.test.sh`, the case named US5-AS2; `cloudflare_sends_the_secret_the_api_expects` in `infra/modules/environment/tests/trusted_edge.tftest.hcl` |
| US5-AS3 | `scripts/tests/edge-rule.test.sh`, the case named US5-AS3 |
