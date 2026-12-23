---
description: "Task list for 035-document-chat"
---

# Tasks: Ask About Your Documents (Portal Chat)

**Input**: `specs/035-document-chat/spec.md`, whose "Scenario → test map" lists every scenario's test.

## Backend

- [x] T001 `DocumentChatUsage`, `Community.OwnerChatEnabled` and migration `AddDocumentChat`
- [x] T002 `DocumentChatOptions` with validator and kill switch (FR-004)
- [x] T003 `KnowledgeToolbox`: one definition of the tools for `/mcp` and the chat (FR-001)
- [x] T004 `ChatAccess`: who may ask, and the two limits counted under a lock (FR-002, FR-005)
- [x] T005 `DocumentChatService`: the AI loop, prompt caching, streaming, time limit (FR-003, FR-006)
- [x] T006 Endpoints: state, owner setting, ask
- [x] T007 Question set over the seeded documents, with the on-demand run against a real AI (SC-003)

## Frontend

- [x] T010 `DocumentChatService`: reads the answer's event stream through `HttpClient`
- [x] T011 "Ask your documents" page for owners, board mode and the company area (design §1, §2, §3)
- [x] T012 Menu entries, and "Ask a question" on the Documents page
- [x] T013 Karma specs, Storybook stories, Playwright tests

## Docs

- [x] T020 `quickstart.md`, design brief, patch notes
