# Feature Specification: Document Knowledge Base

**Feature Branch**: `033-document-knowledge`
**Created**: 2026-12-22
**Status**: Draft
**Input**: Owner handoff "AI answers from HOA documents (MCP server + in-portal chat)", dated 2026-11-20, phases 1 and 2: the shared document model, retrieval with authorization, PDF conversion, and the review screen.

## Context

Owners, board members and managers want fast answers about their association's documents, each citing the document and page. Two front doors will offer that: the user's own AI over MCP (034) and a chat in the portal (035). Both read through one service, built here. The responsibility matrix (who maintains, pays for and insures what) follows in 036.

Today the portal lists documents and hands out download links. It has no way to add a document, no idea who may see it, and can't read what is inside one.

**Privacy rule.** This repository is public. Every association, document, vendor and amount in the seed, fixtures and tests is invented. No text, name, address or figure from a real association may be added.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Search inside the documents I may read (Priority: P1)

As an owner, board member or manager, I search the text of my association's documents and get the page that answers me, never a page from a document I'm not allowed to read.

**Independent Test**: With documents of each visibility in a community, its parent and an unrelated community, search as each role and see exactly the permitted documents.

**Acceptance Scenarios**:

1. **Given** documents visible to Owner, Board and Manager in one community, **When** each role searches, reads or lists them, **Then** a resident and an accountant get only Owner documents, a board member gets Owner and Board, and a community manager and a Company Administrator get all three.
2. **Given** a document I may not read, **When** I ask for it by its number, **Then** the answer is the same as for a document that doesn't exist.
3. **Given** a sub-association with a live parent, **When** a person with rights in the sub-association searches, **Then** they also get the parent's Owner documents, and never the parent's Board or Manager documents, whatever their role in the sub-association.
4. **Given** rights only in the parent, **When** I search, **Then** I get nothing from its sub-associations; and a grandparent's documents are never included.
5. **Given** a community of another management company, **When** a Company Administrator searches, **Then** none of its documents appear.
6. **Given** an ended membership or a removed resident link, **When** that person searches again, **Then** the community's documents are gone from the results on that request.
7. **Given** a page that says "fences", **When** I search "fence", **Then** the page is found; and **Given** the community's word group "clubhouse, amenity center", **When** I search "clubhouse", **Then** a page that says only "amenity center" is found.
8. **Given** two pages where one contains all my words and one contains only some, **When** I search, **Then** the page with all of them ranks first.
9. **Given** a search of only common words such as "the", **When** I submit it, **Then** I get no results and no error.
10. **Given** any catalog, search or read, **When** it completes, **Then** the log records who asked, which operation, which communities and which document numbers were returned, and never the query or any document text.

---

### User Story 2 - Add a document and have it converted (Priority: P1)

As a board member or manager, I upload a PDF and it becomes searchable page by page, with a draft title, summary and category I can correct.

**Independent Test**: Upload a PDF with a fake converter and see it go from Pending to Converted with one stored page per PDF page and a drafted summary.

**Acceptance Scenarios**:

1. **Given** I'm a board member, **When** I upload a PDF without choosing who can see it, **Then** it is stored with Board visibility and marked Draft.
2. **Given** a file that isn't a PDF, is over the size limit, is password-protected or has more pages than the limit, **When** I upload it, **Then** it is refused with a message that says why, and nothing is stored.
3. **Given** an uploaded document, **When** its conversion runs, **Then** each step converts the next group of pages and reports progress, and after the last step the document is Converted with exactly one page per PDF page, a drafted title, summary, authority and effective date where nobody has set them, and a suggested category.
4. **Given** a conversion that stopped halfway, **When** it is continued, **Then** it resumes at the first missing page and no finished page is converted again.
5. **Given** two requests to continue the same document at once, **When** both arrive, **Then** only one does the work.
6. **Given** the AI service declines or fails on a document, **When** the retry limit is reached, **Then** the document shows Failed with a plain reason and can be started again.
7. **Given** AI conversion is switched off or has no key, **When** I upload a PDF that has a text layer, **Then** its text is extracted without AI; and **When** the PDF is a scan, **Then** it shows Failed with the reason that scans need AI conversion.
8. **Given** a drafted suggestion, **When** conversion finishes, **Then** the document's visibility and category are unchanged; the suggestions are only shown.
9. **Given** documents waiting with nobody on the page, **When** the hourly job runs, **Then** it continues them.
10. **Given** a resident, an accountant or a board member of another community, **When** they call any document management endpoint, **Then** they get `403 FORBIDDEN`.

---

### User Story 3 - Check the conversion against the PDF (Priority: P1)

As a board member or manager, I see each PDF page beside its converted text, fix mistakes, choose who can see the document, and mark it reviewed.

**Independent Test**: Open a converted document, edit a page, set it to Owner, mark it Reviewed, and see residents find it with the edited text.

**Acceptance Scenarios**:

1. **Given** a converted document, **When** I open it, **Then** I see the PDF page and that page's text side by side, and moving to another page moves both.
2. **Given** I edit a page and save, **When** the save completes, **Then** search uses the new text, and the earlier text, my user ID and the time are kept in the page's history.
3. **Given** someone else saved the page after I opened it, **When** I save, **Then** I get `409 PAGE_CHANGED` and their text is not overwritten.
4. **Given** a Draft document, **When** I mark it Reviewed, **Then** my name and the time are recorded and the Draft label disappears; **When** I reopen it, **Then** it is Draft again.
5. **Given** I'm a board member, **When** I set a document's visibility to Manager, **Then** it is refused, because I couldn't read it afterwards.
6. **Given** a document that isn't fully converted, **When** I try to mark it Reviewed, **Then** it is refused.
7. **Given** a document set to Board, **When** a resident opens the Documents page or asks for its download link, **Then** the document isn't listed and the link is `404`.
8. **Given** documents that existed before this feature, **When** it is deployed, **Then** residents still see all of them.

---

### User Story 4 - Teach the search our words (Priority: P3)

As a board member or manager, I add groups of words that mean the same thing here, so searching one finds the others.

**Independent Test**: Add a word group and see a search for one word return a page containing only the other.

**Acceptance Scenarios**:

1. **Given** I add the group "pool, natatorium", **When** I search "pool", **Then** a page that says only "natatorium" is found, for this community's documents.
2. **Given** a group with fewer than two different words, **When** I save it, **Then** it is refused with a message on the field.

### Edge Cases

- A page with no text converts to an empty page and still counts, so page numbers always match the PDF. The review screen names such pages.
- If AI conversion is switched off partway through a scan, the conversion fails with the reason instead of storing the unread pages as empty.
- Details saved while the AI is drafting them are kept.
- Converting again from the start never reuses a page version, so an editor opened before it gets `409 PAGE_CHANGED`, also while the new conversion waits or runs. Each page keeps its earlier text until the new text replaces it, so a conversion that fails leaves a readable, searchable document that says why. A summary someone wrote is kept.
- The PDF can be paged through even when its conversion fails.
- Board mode keeps the community in the address (`?community=`), so a reload or a bookmark opens the same library for someone with several communities.
- A step that the hourly job has to stop at its own deadline doesn't count as a failed step.
- Section numbers ("3.2"), amounts and words joined by punctuation ("pool/spa") are found by their parts.
- A document replaced by a newer one stays readable; its header names the document that supersedes it.
- Search syntax typed by a user (`&`, `|`, `!`, quotes, `:*`) is treated as text and never causes an error.
- An archived community's documents aren't searchable and can't be changed.
- Deleting a document deletes its pages and its file.

## Requirements *(mandatory)*

- **FR-001**: Every document MUST have a visibility (Owner, Board or Manager), a review status (Draft or Reviewed), an authority, a summary, a page count, a conversion status and a short reference number used in citations, written `[D12 p.3]`.
- **FR-002**: One service MUST implement catalog, search and read for every front door, and MUST apply the caller's scope inside each database query, before ranking or counting.
- **FR-003**: The caller's identity decides which communities are readable. A community argument only narrows that set.
- **FR-004**: The scope MUST be computed from stored state on every call: effective memberships, live resident links in Active communities, live Company Administrator grants, and one step up to an Active parent for Owner documents.
- **FR-005**: Search MUST use Postgres full-text search with English stemming over one row per page, expanded with built-in word groups and the community's own.
- **FR-006**: Conversion MUST run in short, resumable steps with a lease, a per-deployment concurrency limit and a retry limit. A failed step waits longer before each retry (2, 10, then 50 minutes), so an outage of the AI service doesn't fail every waiting document. Upload size, page limit, step size, model and a kill switch are validated options.
- **FR-007**: Pages MUST be numbered from the PDF itself, not from what the model reports.
- **FR-008**: Document text, queries, summaries and file names MUST NOT appear in logs, traces or Sentry. Search is therefore a `POST`: an address is recorded by browser traces.
- **FR-009**: Management endpoints MUST authorize through the community-scope resolver, with board members, community managers and Company Administrators allowed. Writes MUST be rate limited. The steps an open page asks for by itself have a limit of their own, so they never use up the person's writes.
- **FR-010**: Resident document lists and download links MUST return Owner documents only.
- **FR-011**: List endpoints MUST be paged with `limit` and `offset`.

### Key Entities

- **HoaDocument** (extended), **DocumentPage** (one per PDF page, with a generated search vector), **DocumentPageRevision** (the text a human edit replaced), **KnowledgeAlias** (one group of equivalent words per row).

## Success Criteria *(mandatory)*

- **SC-001**: For every operation and every role, no test can obtain a document outside the caller's scope.
- **SC-002**: A search over 5,000 pages returns in under 300 ms at the database.
- **SC-003**: With no AI key configured, the app starts, residents can search the seeded documents, and text PDFs can still be added.

## Assumptions

Decisions made without asking, per the constitution's Autonomous Delivery section.

- **Parent documents (handoff D1)**: rights in a sub-association give read access to the immediate parent's Owner documents only. This is the one exception to "scope never crosses the parent link" (025). It lives in one class, `DocumentScopeResolver`, is read-only, goes up a single step, and is covered by tests. `CommunityScopeResolver` is unchanged in this respect.
- **Accountants (D2)** read Owner documents only.
- **Model (D3)**: `claude-opus-5-5`, configurable.
- **Default visibility (D6)**: Board for new uploads. Existing documents become Owner, because residents can see them all today.
- **Company Administrators** can read and manage documents of their company's communities. This is a new capability and doesn't extend to association financial data (030 FR-003).
- **Conversion in steps, not one call**: the handoff suggests one request per document. Cloud Run scales to zero and only runs during requests, so a long background call could be cut off. The server splits the PDF and converts a few pages per request; the open page drives the steps and an hourly job finishes anything left over.
- **Text extraction without AI** was added so the feature works before a key is configured. It produces plain text and a Draft document with no summary.
- **Existing documents** are not converted automatically, since that costs money. They show "Not searchable yet" with a button.
- **pgvector** is not used. The handoff asks for it only if a test question shows a miss that word groups can't fix.
- **Deleting** a document is allowed to anyone who may manage it and read it; the deletion is logged.

## Scenario → test map

| Scenario | Test |
| --- | --- |
| US1 Independent Test, US1-S1 | `KnowledgeScopeTests.EachRole_GetsExactlyItsVisibilities_FromEveryOperation` |
| US1-S2 | `KnowledgeScopeTests.HiddenDocument_AnswersExactlyLikeAMissingOne` |
| US1-S3 | `KnowledgeScopeTests.RightsInASubAssociation_ReachOnlyTheParentsOwnerDocuments`; `KnowledgeScopeTests.ParentThatIsNotActive_IsNotReached` |
| US1-S4 | `KnowledgeScopeTests.RightsInTheParent_GiveNothingInItsSubAssociations`; `KnowledgeScopeTests.RightsInASubAssociation_ReachOnlyTheParentsOwnerDocuments` |
| US1-S5 | `KnowledgeScopeTests.EachRole_GetsExactlyItsVisibilities_FromEveryOperation` (every case adds a matching document in another company); `KnowledgeScopeTests.CommunityArgument_CannotReachACommunityOutsideTheScope` |
| US1-S6 | `KnowledgeScopeTests.EndedMembership_AndRemovedHome_LoseAccessAtOnce` |
| US1-S7 | `KnowledgeSearchTests.Stemming_And_CommunityWordGroups_FindOtherForms`; `e2e/documents.spec.ts` › "a resident finds pages through the word group…" |
| US1-S8 | `KnowledgeSearchTests.PageWithEveryWord_RanksFirst` |
| US1-S9 | `KnowledgeSearchTests.OnlyCommonWords_ReturnNothing_WithoutAnError` |
| US1-S10 | `KnowledgeSearchTests.EveryRead_IsLogged_WithIdsAndWithoutContent` |
| US2 Independent Test, US2-S3 | `DocumentConversionTests.Steps_ConvertEveryPageOnce_ThenDraftTheDetails`; `library-page.component.spec.ts` › "converts waiting documents step by step and shows progress"; `document-review.component.spec.ts` › "converts while open, showing each finished page" |
| US2-S1 | `LibraryEndpointTests.Upload_DefaultsToBoardAndDraft_AndWaitsForConversion`; `library-page.component.spec.ts` › "adds a document, with Board preselected and only permitted levels" |
| US2-S2 | `LibraryEndpointTests.UnusableFile_IsRefusedWithTheReason_AndNothingIsStored`; `library-page.component.spec.ts` › "shows why an upload was refused" |
| US2-S4 | `DocumentConversionTests.InterruptedConversion_ResumesAtTheFirstMissingPage` |
| US2-S5 | `DocumentConversionTests.TwoStepsAtOnce_OnlyOneDoesTheWork` |
| US2-S6 | `DocumentConversionTests.RepeatedFailure_EndsFailed_WithAPlainReason_AndCanStartAgain`; `DocumentConversionTests.DeclinedDocument_FailsAtOnce_WithTheReason`; `document-review.component.spec.ts` › "gives the reason a conversion failed, and starts it again" |
| US2-S7 | `DocumentConversionTests.WithoutAi_TheTextLayerIsUsed`; `DocumentConversionTests.WithoutAi_AScanFails_AndSaysWhy` |
| US2-S8 | `DocumentConversionTests.Steps_ConvertEveryPageOnce_ThenDraftTheDetails`; `document-review.component.spec.ts` › "shows the suggested visibility without applying it…" |
| US2-S9 | `DocumentConversionTests.HourlyJob_ContinuesWaitingDocuments_AndNeedsTheSecret` |
| US2-S10 | `LibraryEndpointTests.ManagementEndpoints_RefuseEveryoneElse` |
| US3 Independent Test | `LibraryEndpointTests.EditingAPage_ChangesSearch_AndKeepsTheEarlierText`; `LibraryEndpointTests.Review_RecordsWhoAndWhen_AndCanBeReopened`; `LibraryEndpointTests.Residents_SeeADocument_OnlyOnceItIsOpenedToOwners` |
| US3-S1 | `document-review.component.spec.ts` › "shows the PDF page and its text, and moves both together"; `pdf-page.component.spec.ts` › "draws the requested page of a real PDF…"; `e2e/documents.spec.ts` › "a board member searches inside documents and reads the page beside its PDF" |
| US3-S2 | `LibraryEndpointTests.EditingAPage_ChangesSearch_AndKeepsTheEarlierText`; `document-review.component.spec.ts` › "saves an edited page" |
| US3-S3 | `LibraryEndpointTests.StaleEdit_Is409_AndOverwritesNothing`; `document-review.component.spec.ts` › "offers the other version when someone saved first…" |
| US3-S4 | `LibraryEndpointTests.Review_RecordsWhoAndWhen_AndCanBeReopened`; `document-review.component.spec.ts` › "marks reviewed, names the reviewer, and reopens" |
| US3-S5 | `LibraryEndpointTests.BoardMember_CannotChooseManagerVisibility` |
| US3-S6 | `LibraryEndpointTests.UnconvertedDocument_CannotBeMarkedReviewed` |
| US3-S7 | `LibraryEndpointTests.Residents_SeeADocument_OnlyOnceItIsOpenedToOwners` |
| US3-S8 | `DocumentKnowledgeMigrationTests.Upgrade_KeepsExistingDocumentsOpenToOwners_AndNumbersThem` |
| US4 Independent Test, US4-S1 | `LibraryEndpointTests.WordGroup_WidensSearch_UntilItIsDeleted` |
| US4-S2 | `LibraryEndpointTests.WordGroup_NeedsTwoDifferentWords`; `library-page.component.spec.ts` › "adds and removes word groups, and shows a refusal on the field (US4)" |
| SC-002 | `DocumentSearchPerformanceTests.Search_Over5000Pages_IsUnder300Ms` |
| SC-003 | `DocumentKnowledgeSeederTests.SeedsTwoSearchableAssociations_Once`; `DocumentConversionTests.WithoutAi_TheTextLayerIsUsed` |
