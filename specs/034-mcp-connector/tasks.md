---
description: "Task list for 034-mcp-connector"
---

# Tasks: Connect Your Own AI (MCP Connector)

**Input**: `specs/034-mcp-connector/spec.md`, whose "Scenario → test map" lists every scenario's test.

## Backend

- [x] T001 `AiConnection`, `AiConnectionSecret` and migration `AddAiConnections` (FR-007)
- [x] T002 `AiConnectionOptions` with validator, kill switch and public address (FR-011)
- [x] T003 `OAuthClients`: client metadata documents with a guarded fetch, signed dynamic registration, return addresses (FR-004, FR-005, FR-006)
- [x] T004 `AiConnectionService` and the OAuth endpoints: metadata, consent, code exchange, rotating refresh tokens (FR-003, FR-007, FR-009)
- [x] T005 `/mcp` with its own token audience and a live-connection check on every request (FR-001, FR-008)
- [x] T006 `KnowledgeTools` and `KnowledgeText` over `DocumentKnowledgeService` (FR-002)
- [x] T007 Rate limits per person, audit lines without content (FR-010)
- [x] T008 OpenTofu environment variables

## Frontend

- [x] T010 `AiConnectionService`, "Connect your AI" page, steps per assistant (design §1)
- [x] T011 "Allow access" page, sign-in that returns to the request (design §2)
- [x] T012 Menu entries for residents, board and company; sign-in page on phones
- [x] T013 Karma specs, Storybook stories, Playwright tests

## Docs

- [x] T020 `quickstart.md`, design brief, patch notes
