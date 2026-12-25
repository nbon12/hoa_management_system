---
description: "Task list for 036-responsibility-matrix"
---

# Tasks: Who's Responsible

**Input**: `specs/036-responsibility-matrix/spec.md`, whose "Scenario → test map" lists every scenario's test.

## Backend

- [x] T001 `ResponsibilityItem`, `ResponsibilitySource` and migration `AddResponsibilities` (FR-001)
- [x] T002 Capability `ConfirmResponsibilities`, board members only (FR-004)
- [x] T003 `ResponsibilityService` and its endpoints: list, add, change, decide (US1)
- [x] T004 Drafting with Claude, and the checks on what it returns (FR-002, FR-003)
- [x] T005 `who_is_responsible` in `KnowledgeToolbox`, `/mcp` and the chat (US2, FR-005, FR-006)
- [x] T006 Seeded rows for the two invented associations (SC-002)

## Frontend

- [x] T010 "Who's responsible" page and its two dialogs (design §1, §2)
- [x] T011 Link from the Documents page; the chat's "Looking up who's responsible" line
- [x] T012 Karma specs, Storybook stories, Playwright test

## Docs

- [x] T020 `quickstart.md`, design brief, patch notes; 034's spec names the fourth tool
