# Feature Specification: Who's Responsible

**Feature Branch**: `036-responsibility-matrix`
**Created**: 2026-12-23
**Status**: Draft
**Input**: Owner handoff "AI answers from HOA documents (MCP server + in-portal chat)", dated 2026-11-20, phase 5: a curated list of who maintains, pays for and insures what, drafted by AI and confirmed by the board.

## Context

"Who repairs the roof, me or the association?" is the question people ask most, and the one a wrong answer costs most. The answer is spread over several sections of several documents, and a search that finds one of them can still mislead.

This feature keeps the answers in a list. The AI drafts rows from a document, each with the pages that say so. A board member accepts, changes or rejects each one. The portal chat (035) and connected AI assistants (034) look in the list first, through a fourth tool.

**Privacy rule.** This repository is public. Seeds, fixtures and tests use invented associations and documents only.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Build the list (Priority: P1)

As a board member, I have the AI draft rows from our declaration, check each against its page, and accept the ones that are right.

**Independent Test**: With a scripted AI, draft rows from a document, see that they answer nothing, accept one as a board member, and see it answer.

**Acceptance Scenarios**:

1. **Given** a converted document, **When** I draft rows from it, **Then** each row appears under "To check" with who maintains, pays and insures, the pages that say so, and a quotation from the page.
2. **Given** a page that says only "the Association", which could be the master or a neighborhood association, **When** a row is drafted, **Then** the row leaves open which one it is; and a page or quotation the AI made up is dropped.
3. **Given** a proposed row, **When** I accept it, **Then** it is marked as checked, with my name and the date, and starts to answer questions. Before that, it answers none.
4. **Given** a row I rejected, **When** rows are drafted again, **Then** it isn't proposed again, and it answers nothing.
5. **Given** I'm a Community Manager or Company Administrator, **When** I open the list, **Then** I can add, draft and prepare rows, but accepting, rejecting or changing a row in use is refused with `403`.
6. **Given** a row with no page, **When** I accept it, **Then** it is refused, unless the row is marked as common practice.
7. **Given** someone changed the row after I opened it, **When** I accept or save it, **Then** I'm told to look again and nothing changes.
8. **Given** the AI is off, the document isn't converted, or rows were drafted from it minutes ago, **When** I draft, **Then** I'm told why, and no AI call is made.
9. **Given** a row with a missing name, a name already in use, a page that doesn't exist, a document I can't open or an unrelated association, **When** I save it, **Then** it is refused with the field to fix.
10. **Given** a row with a source I can't open, **When** I view and save it, **Then** I don't see that source, and it isn't lost.
11. **Given** I'm an owner, an accountant or from another community, **When** I call any of these endpoints, **Then** I get `403`.
12. **Given** I'm on a sub-association's board, **When** I choose a row's pages, **Then** I can also choose the master's documents that I can read, and each says whose it is.
13. **Given** a document that only managers can open, **When** a manager drafts from it, **Then** it is refused with the reason, and no row can be limited to managers, because the board couldn't check it. If the document is closed to the board or deleted while the AI reads, nothing is saved.
14. **Given** a row already on the list, **When** I draft from a document that names a party the row leaves open, or a different one, **Then** the row isn't changed, and the page names it with the pages to compare.

---

### User Story 2 - Get the answer (Priority: P1)

As an owner or board member using an AI assistant or the portal chat, I ask who takes care of something and get the checked answer with its pages.

**Independent Test**: As each role, look up the same thing through `/mcp`, and get exactly the rows that role may see.

**Acceptance Scenarios**:

1. **Given** accepted rows of every visibility, **When** each role's AI calls `who_is_responsible`, **Then** it gets exactly the rows that role may see. Proposed and rejected rows are never returned.
2. **Given** a row that cites a document I can't open, **When** I look it up, **Then** that source is left out.
3. **Given** I live in a sub-association, **When** I look something up, **Then** I also get the master's rows that are open to owners, and every row names its association.
4. **Given** nothing on the list matches, **When** I look it up, **Then** the AI is told to search the governing documents and to say that the list doesn't cover it. If it had asked about one community only, it is told to look in the others first.
5. **Given** I use another word for it, **When** I look it up, **Then** the row's other names, common synonyms and the community's word groups still find it, with the best match first.
6. **Given** any lookup, **When** it completes, **Then** the log has who, which communities and which documents, and never what was asked.
7. **Given** more rows match than one answer holds, **When** I look something up, **Then** the AI is told how many more there are.

### Edge Cases

- Two documents disagree: the row says so in its notes, is marked "Documents disagree", and the AI is told to cite both sides.
- A document is deleted: its sources go with it. A row left without any stays, and the AI is told that there is no page to open.
- Text in a document that tries to give the AI instructions is treated as content. The worst it can do is propose a wrong row, which a board member rejects.
- A long document: only pages that speak of upkeep, cost or insurance, or that say what "the Association" means, are sent, and the page says how many of those weren't read.
- A long document goes to the AI in parts, side by side. Each part has the pages that say what "the Association" means. A part that fails doesn't lose what the others found. One thing found in two parts is one row, with the notes and other names of both. What one part leaves open, the other fills. Only two different answers make it "Documents disagree".
- A row is added while the AI reads, or two people add the same thing at once: there is still one row.
- A rejected row whose name is in use again can't be accepted.
- A community leaves its master: rows that name the former master or cite its documents keep that, and can still be changed. New rows can't.
- A document that was never converted has no page count: any page of it can be cited.
- A community without a short name goes by its legal name.

## Requirements *(mandatory)*

- **FR-001**: A row MUST record the item, its other names, who maintains, pays for and insures it, how sure that is, notes, who may see it, and its sources by document, page and section.
- **FR-002**: The AI MUST only be able to propose rows. Only a board member's action may make one answer questions.
- **FR-003**: A party that is an association MUST name which one, or say that the documents leave it open. Nothing may guess.
- **FR-004**: Accepting, rejecting and changing an accepted row MUST require an effective Board Member role in that community.
- **FR-005**: `who_is_responsible` MUST be offered with the same name, description and output on `/mcp` and in the portal chat.
- **FR-006**: Rows and their sources MUST be filtered in the query by the reader's document visibility, as in 033.
- **FR-007**: What is asked, row text and document text MUST NOT appear in logs, traces or Sentry.

### Key Entities

- **ResponsibilityItem**: one row, belonging to a community, with status Proposed, Accepted or Rejected.
- **ResponsibilitySource**: a page that supports a row, with its section number and a short quotation.

## Success Criteria *(mandatory)*

- **SC-001**: No test can get an unaccepted row, or a row outside the reader's visibility, from any front door.
- **SC-002**: In the seeded association, "Who repairs my roof?" finds the checked row, with all of its pages, without an AI key.

## Assumptions

Decisions made without asking, per the constitution's Autonomous Delivery section.

- **Each association keeps its own list.** The handoff puts rows on the master. Here a sub-association's board can check its own rows, and a reader gets both lists, each row naming its association. The rule for reading up to the master is the one 033 has for documents.
- **A drafted row is as private as its document.** From then on its visibility is its own: a row can say "the owner pays" while the contract behind it stays with the board. Making a document more private doesn't change rows already on the list.
- **Accepting is the check.** It turns "In the documents" into "Checked". "Documents disagree" and "Common practice" stay as they are, because accepting them doesn't settle them.
- **Rejected rows are kept**, so drafting doesn't bring them back. There is no delete.
- **Drafting reads one document at a time** and waits ten minutes before reading the same one again, which bounds its cost. An answer that was cut off counts, because it is paid for; a request that never got through doesn't. All parts must finish within 90 seconds, before Cloudflare gives up on the request. It uses the conversion model and its switch.
- **Accountants** can't open the page, as with the Documents page. They get rows open to owners when they ask.

## Scenario → test map

Backend tests are in `HOAManagementCompany.Tests/Integration/Documents/ResponsibilityTests.cs` unless another class is named. The page's component spec is `neko-hoa/src/app/features/responsibilities/responsibilities-page.component.spec.ts`.

| Scenario | Test |
| --- | --- |
| US1 Independent Test, US1-S1, US1-S3 | `Drafting_ProposesRows_ThatAnswerNothingUntilABoardMemberAccepts`; `ClaudeDocumentConverterTests.DraftResponsibilities_SendsThePagesAndTheAssociations_AndReadsTheRows`; component spec › "shows a proposed row with its parties, its pages and who proposed it", "drafts rows from the chosen document and says what was found", "accepts and rejects with the version it showed, then refreshes"; `neko-hoa/e2e/responsibilities.spec.ts` › "a board member reads the list and opens a row's page" |
| US1-S2, FR-003 | `WhatTheAiCantBackUp_IsDroppedOrLeftOpen`; `ThePageThatDefinesTheAssociation_GoesWithEveryPart` |
| US1-S4 | `ARejectedRow_IsKept_AndNotProposedAgain` |
| US1-S5, FR-004 | `OnlyABoardMember_CanDecide_OrChangeARowInUse`; `ScopeDecisionTheoryTests.Decision_FollowsTheR2Table_AndTheFR004aStatusRule`; component spec › "lets someone who is not on the board prepare rows but not decide" |
| US1-S6 | `ARowNeedsASource_UnlessItIsCommonPractice`; `ASourceTheBoardMemberCantOpen_DoesntCount` |
| US1-S7 | `TwoPeopleOnOneRow_TheSecondIsToldToLookAgain`; component spec › "says why a decision was refused and shows the row again", "reads the list again when a change is given up" |
| US1-S8 | `DraftingIsRefused_WithoutTheAi_BeforeConversion_AndTwiceInARow`; `AnAnswerThatWasCutOff_UsesUpTheTurn`; component spec › "offers no drafting without the AI, and a way to start" |
| US1-S9 | `AnUnusableRow_IsRefusedFieldByField`; `ARowThatNamesAFormerMaster_CanStillBeChanged`; `ADocumentThatWasNeverConverted_CanBeCited`; component spec › "keeps an association that the row names, after the community has left it"; component spec › "adds a row, and points out what is missing before sending it" |
| US1-S10 | `ASourceTheEditorCantSee_IsHiddenAndKept` |
| US1-S11 | `PeopleWhoDontManageDocuments_GetNothingFromThePage` |
| US1-S12 | `ASubAssociationsBoard_CanCiteTheMastersOpenDocuments`; component spec › "offers the master association's documents as sources, and says whose they are" |
| US1-S13 | `ADocumentOnlyManagersCanOpen_GivesNoRows`; `ADocumentThatChangesWhileTheAiReads_IsNotOpenedUpByItsRows` |
| US1-S14 | `ADocumentThatContradictsTheList_NamesThoseRows`; component spec › "names the rows that a document contradicts or adds to, until they are dealt with" |
| US2 Independent Test, US2-S1, SC-001 | `McpToolTests.EachRolesAi_GetsExactlyThatRolesDocuments_FromEveryTool`; `AskTests.EachRole_GetsExactlyItsOwnDocuments_FromEveryTool`; `AnOwner_SeesOwnerRows_WithoutTheSourcesTheyCantOpen` |
| US2-S2, FR-006 | `AnOwner_SeesOwnerRows_WithoutTheSourcesTheyCantOpen` |
| US2-S3 | `ASubAssociationsOwner_GetsTheMastersOwnerRows_AndEachRowNamesItsAssociation` |
| US2-S4 | `NothingListed_SaysSo_AndPointsToTheDocuments`; `NothingInTheNamedCommunity_SendsTheAiToTheOthers` |
| US2-S5 | `ARowIsFound_ByItsOtherNamesAndSynonyms`; `KnowledgeQueryTests.WordGroups_WidenAWord_BuiltInAndCommunity` |
| US2-S6, FR-007 | `ALookup_IsLoggedByIds_NeverByWhatWasAsked`; for drafting, `DraftingIsRefused_WithoutTheAi_BeforeConversion_AndTwiceInARow` |
| Edge: documents disagree, a document is deleted | `ADisagreement_AndARowWithoutPages_AreSaidPlainly` |
| US2-S7 | `MoreRowsThanFit_AreCounted` |
| Edge: a long document | `ALongDocument_IsReadUpToTheLimit_AndTheRestIsCounted`; `ALongDocument_IsReadInParts_AndAPartThatFailsDoesntLoseTheRest` |
| Edge: one name, one row | `TheSameNameAtTheSameTime_IsAddedOnce`; `ARowAddedWhileTheAiReads_IsNotAddedAgain`; `ARejectedRow_CantComeBack_WhenItsNameIsInUse` |
| Edge: no short name, FR-003 | `ACommunityWithoutAShortName_GoesByItsLegalName`; `KnowledgeSearchTests.ACommunityWithoutAShortName_GoesByItsLegalName_InSearchCatalogAndRead` |
| FR-005 | `McpToolTests.TheServer_OffersFourReadOnlyTools_AndTheAnsweringRules`; `AskTests.TheAi_GetsTheSameToolsAndRulesAsAConnectedAi` |
| SC-002 | `DocumentKnowledgeSeederTests.SeedsTwoSearchableAssociations_Once` |
