---
description: "Task list for 033-document-knowledge"
---

# Tasks: Document Knowledge Base

**Input**: `specs/033-document-knowledge/spec.md`, whose "Scenario → test map" lists every scenario's test.

## Backend

- [x] T001 Model, enums and migration `AddDocumentKnowledge`, with existing documents backfilled to Owner (FR-001, US3-S8)
- [x] T002 `DocumentScopeResolver`: visibility per community, one step up to the parent (FR-003, FR-004)
- [x] T003 `KnowledgeQuery`, `PageRanges`, `DocumentKnowledgeService`: catalog, search, read (FR-002, FR-005, FR-008)
- [x] T004 `ClaudeDocumentConverter`, `PdfFile`, `DocumentConversionService`: resumable steps, lease, retry limit, text-layer fallback (FR-006, FR-007)
- [x] T005 Search, link and hourly-job endpoints; library and word-group endpoints; `ViewDocuments` / `ManageDocuments` capabilities (FR-009, FR-011)
- [x] T006 Resident list and download limited to Owner documents (FR-010)
- [x] T007 Validated options, optional secret, Cloud Scheduler job (FR-006)
- [x] T008 Invented seed documents; `DocumentStorageInitializer` no longer overwrites stored files

## Frontend

- [x] T010 `LibraryService`, `app-markdown`, `app-pdf-page`, `app-document-search`
- [x] T011 Documents page, add dialog, word groups, conversion progress (design §1, §2)
- [x] T012 Review screen (design §3)
- [x] T013 Resident search inside documents (design §4)
- [x] T014 Board nav item, portfolio link, routes
- [x] T015 Karma specs, Storybook stories, Playwright tests

## Docs

- [x] T020 `quickstart.md`, design brief, patch notes
