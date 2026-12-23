# Feature Specification: Ask About Your Documents (Portal Chat)

**Feature Branch**: `035-document-chat`
**Created**: 2026-12-23
**Status**: Draft
**Input**: Owner handoff "AI answers from HOA documents (MCP server + in-portal chat)", dated 2026-11-20, phases 4 and 6: a chat in the portal over the same document service, with cost controls, and a setting that opens it to owners.

## Context

Not everyone has an AI assistant to connect (034). This feature puts the same answers inside the portal. The portal pays for them, so use is limited and counted.

It is the third caller of the service built in 033. The AI gets the same tools and the same answering rules as a connected AI, and reads exactly what the person asking may read.

**Privacy rule.** This repository is public. Seeds, fixtures and tests use invented associations and documents only.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Ask a question and check the answer (Priority: P1)

As a board member, manager or accountant, I ask a question in my own words and get a short answer that names the document and page, which I can open.

**Independent Test**: With a scripted AI, ask a question, watch the answer arrive in pieces with a citation, and open the cited page.

**Acceptance Scenarios**:

1. **Given** I may use the chat, **When** I ask a question, **Then** the page shows what the AI is doing, the answer appears as it is written, and its citations are links.
2. **Given** an answer with `[D12 p.3]`, **When** I choose the citation, **Then** the PDF opens at page 3.
3. **Given** documents of every visibility, **When** each role asks, **Then** the AI's tools return exactly what that role can read, and a request for anything else is answered as if it didn't exist.
4. **Given** an earlier answer, **When** I ask a follow-up, **Then** the AI receives the conversation so far; and **When** I start a new conversation, **Then** it receives none of it.
5. **Given** the AI service fails, declines or is too slow, **When** I'm waiting, **Then** I get a plain message, keep my question, and can try again.
6. **Given** an answer in progress, **When** I press Stop or leave, **Then** the work stops on the server too.
7. **Given** any question, **When** it completes, **Then** no log, trace or database row holds the question or the answer.

---

### User Story 2 - Keep the cost under control (Priority: P1)

As the portal's owner, I can be sure that the chat can't run up an unexpected bill.

**Independent Test**: Lower the limits, reach each one, and see the next question refused before any AI call.

**Acceptance Scenarios**:

1. **Given** I've asked my questions for today, **When** I ask another, **Then** it is refused with the time it resets, and no AI call is made.
2. **Given** a community has used its month, **When** anyone there asks, **Then** it is refused in words that say so, and other communities aren't affected.
3. **Given** several questions sent at the same moment with one left, **When** they arrive, **Then** exactly one is answered.
4. **Given** a question whose AI call failed before it produced anything, **When** the limits are counted, **Then** it doesn't count.
5. **Given** each answered question, **When** it completes, **Then** one usage record has the community, person, model and token counts.
6. **Given** a question that keeps leading to more lookups, **When** the lookup limit is reached, **Then** the AI must answer with what it has.
7. **Given** the switch is off or there is no AI key, **When** I open the page, **Then** it says the chat isn't available, and asking is refused.

---

### User Story 3 - Open the chat to owners (Priority: P2)

As a board member or manager, I decide whether owners may ask too, and see how much of the month is used.

**Independent Test**: As an owner, see the chat refused; as a board member, turn it on; as the owner, ask a question.

**Acceptance Scenarios**:

1. **Given** a community that hasn't turned it on, **When** an owner opens the page or asks, **Then** it says the board hasn't opened the chat to owners and points to Connect your AI, and the question is refused with `403`.
2. **Given** I may manage documents, **When** I turn on "Owners can ask too", **Then** owners of that community, and only that one, can ask.
3. **Given** I may manage documents, **When** I open the page, **Then** I see how many of this month's questions are used.
4. **Given** I'm an accountant or an owner, **When** I try to change the setting, **Then** I get `403`.

### Edge Cases

- A very long conversation: the oldest turns are left out, and the page says so.
- The person's access ends while they are chatting: the next tool call or question sees the new access.
- Text in a document that tries to give the AI instructions is treated as content. The tools are read-only and can't reach beyond the person's documents.
- An archived community: its documents can't be read, so the page and the server say that it is archived.
- A page left open after a limit was reached lets the person ask again once the limit resets.
- A long silence while the AI thinks doesn't end the connection.
- A citation the person can't open, or that the AI made up, gives a plain message.

## Requirements *(mandatory)*

- **FR-001**: The chat MUST read documents only through `DocumentKnowledgeService` with the asking person, using the same tool names, descriptions and output as `/mcp`.
- **FR-002**: Asking MUST require a Board Member, Community Manager, Accountant or Company Administrator role in the community, or a home there when its board has opened the chat to owners.
- **FR-003**: Answers MUST stream, and a request MUST end within the platform's request limit.
- **FR-004**: Limits per person per day and per community per month, lookups per question, length of question, answer and history, model, and a kill switch MUST be validated options.
- **FR-005**: A question MUST be counted before the AI is called, in one step that two requests can't both pass.
- **FR-006**: Questions, answers and document text MUST NOT be stored or appear in logs, traces or Sentry.
- **FR-007**: The page MUST say that answers can be wrong and aren't legal advice.

### Key Entities

- **DocumentChatUsage**: one question: community, person, time, model, token counts, lookups, outcome. No text.
- **Community.OwnerChatEnabled**: whether owners may use the chat. Off by default.

## Success Criteria *(mandatory)*

- **SC-001**: For every tool and every role, no test can obtain a document outside the person's scope through the chat.
- **SC-002**: No sequence of requests makes more AI calls than the limits allow.
- **SC-003**: Every question in the test set finds its source page among the first eight search results, checked on every build. The full test with a real AI runs on demand, because it costs money.

## Assumptions

Decisions made without asking, per the constitution's Autonomous Delivery section.

- **Conversations aren't stored.** The browser holds the conversation and sends it with each question, so there is nothing to keep, expire or hand over. The handoff's `AiConversation` and `AiMessage` tables aren't needed. Closing the page ends the conversation.
- **A question counts toward the community it is asked in.** The AI can still read all of the person's documents, so a sub-association question can be checked against the master's rules.
- **Defaults**: 30 questions per person per day and 500 per community per month, both in UTC, at most eight lookups for each. These are starting points; the usage records show whether they fit.
- **The month's limit counts questions, not dollars.** Prices change and a question's cost is bounded by its lookups and lengths; the records keep the token counts for a real cost report.
- **Model**: `claude-opus-5-5`, as the handoff asks, set by configuration. If it declines, even partway through an answer, the API carries on with another model. The record then names the model that answered and counts the tokens of both.
- **Accountants** can ask, and read Owner documents only, as in 033.
- **`who_is_responsible`** arrived with the responsibility matrix (036, PR #393).

## Scenario → test map

Backend tests are in `HOAManagementCompany.Tests/Integration/DocumentChat`. The page's component spec is `neko-hoa/src/app/features/ask/ask-page.component.spec.ts`; browser tests are in `neko-hoa/e2e/ask.spec.ts`.

| Scenario | Test |
| --- | --- |
| US1 Independent Test, US1-S1 | `AskTests.AQuestion_ShowsTheLookups_ThenStreamsTheAnswer`; `ask-page.component.spec.ts` › "shows what the AI is doing, then the answer as it is written, with its citations as links"; `document-chat.service.spec.ts` › "emits each event once, as soon as it is complete"; `e2e/ask.spec.ts` › "a board member asks, reads the answer and opens the cited page" |
| US1-S2 | `ask-page.component.spec.ts` › "opens the PDF at the cited page"; `e2e/ask.spec.ts` › "a board member asks…" |
| US1-S3, SC-001 | `AskTests.EachRole_GetsExactlyItsOwnDocuments_FromEveryTool`; `AskTests.AHiddenDocument_AnswersLikeAMissingOne` |
| US1-S4 | `AskTests.AFollowUp_CarriesTheConversation_AndANewOneDoesNot`; `ask-page.component.spec.ts` › "sends the conversation with a follow-up, and none of it after New conversation" |
| US1-S5 | `AskTests.WhenTheAiCannotAnswer_ThePageIsToldPlainly`; `ask-page.component.spec.ts` › "keeps the question and says what happened when …" |
| US1-S6 | `AskTests.StoppingAnAnswer_StopsTheAiCall`; `ask-page.component.spec.ts` › "stops the request on Stop and when the page is left" |
| US1-S7, FR-006 | `AskTests.NothingSaid_IsLoggedTracedOrStored` |
| US2 Independent Test, US2-S1 | `ChatLimitTests.ThePersonsDay_EndsAtTheLimit_AndStartsAgainAtMidnight`; `ask-page.component.spec.ts` › "says when asking resumes after PersonLimit, and keeps the question" |
| US2-S2 | `ChatLimitTests.TheCommunitysMonth_EndsForEveryoneThere_AndNobodyElse`; `ask-page.component.spec.ts` › "says when asking resumes after CommunityLimit, and keeps the question" |
| US2-S3, SC-002 | `ChatLimitTests.SimultaneousQuestions_CannotShareTheLastOne` |
| US2-S4 | `ChatLimitTests.AQuestionTheAiNeverStarted_DoesNotCount_ButOneItStartedDoes`; `AskTests.AFailedQuestion_IsRecordedBeforeThePageHearsOfIt` |
| US2-S5 | `ChatLimitTests.AnAnsweredQuestion_LeavesOneRecordOfItsCost`; `ChatLimitTests.WhenAnotherModelTakesOver_TheAnswerGoesOn_AndBothAreCounted` |
| US2-S6 | `ChatLimitTests.AtTheLookupLimit_TheAiMustAnswer` |
| US2-S7 | `ChatLimitTests.SwitchedOffOrWithoutAKey_ItSaysSo_AndRefuses`; `ask-page.component.spec.ts` › "points to search and Connect your AI when the chat is off" |
| US3 Independent Test, US3-S1, US3-S2, US3-S3 | `ChatLimitTests.Owners_AreLeftOut_UntilTheirOwnBoardLetsThemIn`; `ask-page.component.spec.ts` › "tells an owner the board has not opened it, and offers Connect your AI" and "lets a board member open it to owners and see the month"; "doesn't show one community's setting in another, when the person moves on before it is saved" |
| US3-S4 | `ChatLimitTests.AccountantsAndOwners_CannotChangeTheSetting` |
| Edge: long conversation | `AskTests.ALongConversation_LosesItsOldestTurns_AndSaysSo` |
| Edge: access ends | `AskTests.AccessThatEnds_IsGoneAtTheNextLookup` |
| Edge: archived community | `ChatLimitTests.AnArchivedCommunity_SaysSo_ToItsStaffAndOwners`; `ask-page.component.spec.ts` › "says so in an archived community, without offering to try again" |
| Edge: a page left open | `ask-page.component.spec.ts` › "unblocks a page left open when the limit resets" and "asks the server when the limit resets after the last question" |
| Edge: a long silence, FR-003 | `AskTests.WhileTheAiThinks_TheConnectionIsKeptOpen`; `document-chat.service.spec.ts` › "emits each event once, as soon as it is complete" |
| Edge: a citation that can't be opened | `ask-page.component.spec.ts` › "says so when the cited document cannot be opened" |
| FR-001 | `AskTests.TheAi_GetsTheSameToolsAndRulesAsAConnectedAi` |
| FR-002 | `ChatLimitTests.AStranger_LearnsNothing` |
| FR-004 | `DocumentChatOptionsValidatorTests` |
| FR-007 | `ask-page.component.spec.ts` › "sends an example, makes a new line on Shift+Enter, and warns about relying on answers" |
| SC-003 | `QuestionSetTests.EveryQuestion_FindsItsPages_AndNothingHidden`; on demand, `AnswerEvalTests.ARealAi_AnswersTheQuestionSet` |
