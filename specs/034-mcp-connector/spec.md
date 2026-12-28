# Feature Specification: Connect Your Own AI (MCP Connector)

**Feature Branch**: `034-mcp-connector`
**Created**: 2026-12-22
**Status**: Draft
**Input**: Owner handoff "AI answers from HOA documents (MCP server + in-portal chat)", dated 2026-11-20, phase 3: a remote MCP server over the document knowledge base, OAuth, and a "Connect your AI" page.

## Context

Many owners and board members already pay for an AI assistant such as Claude or ChatGPT. This feature lets that assistant read the association's documents through the person's own portal account, so the answers cite our documents and the portal pays nothing for the reasoning.

It is a second front door to the service built in 033. It adds no new way to read a document: every tool calls `DocumentKnowledgeService`, which decides what the person may read on every call.

**Privacy rule.** This repository is public. Seeds, fixtures and tests use invented associations and documents only.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Connect my AI with my portal sign-in (Priority: P1)

As an owner, board member or manager, I paste one address into my AI, sign in to the portal, see what it will be able to read, and allow it.

**Independent Test**: Run the whole sign-in as an AI client would: discover the server, ask for access, approve as a resident, exchange the code, and call a tool.

**Acceptance Scenarios**:

1. **Given** an AI client with no token, **When** it calls `/mcp`, **Then** it gets `401` with a `WWW-Authenticate` header naming the protected-resource metadata, and following that metadata leads to an authorization server that offers S256 PKCE, Client ID Metadata Documents and dynamic registration.
2. **Given** I'm signed out, **When** my AI sends me to the consent page, **Then** I sign in on the normal page and come back to the same request.
3. **Given** a valid request, **When** the consent page opens, **Then** it shows the app's name, the site that will receive the access, every community whose documents it can read with how much of each, and that it can't change anything.
4. **Given** I choose Allow, **When** the client exchanges its code with the right PKCE verifier, **Then** it gets an access token that lasts an hour and a refresh token, and can call the tools.
5. **Given** I choose Don't allow, **When** I'm sent back, **Then** the client receives `access_denied` and no connection exists.
6. **Given** a request whose client is unknown, whose return address isn't registered to that client, which has no S256 challenge, or which asks for another resource, **When** the consent page opens, **Then** it explains that the request can't be used, offers no Allow button, and sends me nowhere.
7. **Given** an app that returns to this computer (`localhost`), **When** the consent page opens, **Then** it warns me to allow it only if I just started connecting an app here; and any port is accepted for that address.
8. **Given** a code, **When** it is used a second time, with a wrong verifier, by another client or after it expires, **Then** it is refused with `invalid_grant`; and a second use also ends the connection the first use created.

---

### User Story 2 - Ask questions from my AI (Priority: P1)

As a connected person, my AI can list, search and read the documents I may read, with a citation for each page.

**Independent Test**: Call each tool as each role and compare the documents returned with what that role can read in the portal.

**Acceptance Scenarios**:

1. **Given** documents of every visibility, **When** each role's AI calls `catalog`, `search` or `read_document`, **Then** it gets exactly the documents that role can read in the portal, and a document outside that is answered as if it didn't exist.
2. **Given** a connected AI, **When** it lists the tools, **Then** it finds `catalog`, `search`, `read_document` and, since 036, `who_is_responsible`, each marked read-only, and server instructions that require citations `[D12 p.3]` and naming the association.
3. **Given** a search with matches, **When** it completes, **Then** each hit reads `[D12 p.3] (community) title`, says when the document is a Draft, and has a snippet.
4. **Given** a document, **When** the AI reads pages "3-5", **Then** it gets a header with title, community, category, authority, effective date and review status, then the pages with `<!-- page N -->` markers.
5. **Given** bad input, such as an unknown category or an unreadable page list, **When** a tool is called, **Then** the AI gets a tool error that says what to send instead.
6. **Given** my board membership ends, **When** my AI calls a tool next, **Then** board documents are gone, without reconnecting.
7. **Given** any tool call, **When** it completes, **Then** the log has the same `KnowledgeRead` line as a portal read, marked as coming from MCP, and never the query or any document text.
8. **Given** more calls than the per-minute limit, **When** the AI calls again, **Then** it gets `429`, and other people aren't affected.

---

### User Story 3 - See and end connections (Priority: P1)

As a connected person, I see which AI apps can read my documents and disconnect any of them at once.

**Independent Test**: Connect two clients, disconnect one, and see its next call refused while the other still works.

**Acceptance Scenarios**:

1. **Given** connected apps, **When** I open Connect your AI, **Then** I see each app's name, where it runs, when I connected it and when it was last used.
2. **Given** a connected app, **When** I disconnect it, **Then** its very next call gets `401` and its refresh token gets `invalid_grant`.
3. **Given** another person's connection, **When** I try to disconnect it, **Then** I get `404` and it keeps working.
4. **Given** a connection, **When** its refresh token is used, **Then** a new one replaces it; and **When** an old one is replayed later, **Then** the whole connection ends.
5. **Given** a portal access token, **When** it is sent to `/mcp`, **Then** it is refused; and **Given** an AI access token, **When** it is sent to the portal's API, **Then** it is refused.

---

### User Story 4 - Follow steps for my assistant (Priority: P2)

As someone who has never done this, I get the exact steps for the assistant I use, with an address to copy.

**Independent Test**: Open the page, pick each assistant, copy the address, and see the steps for that assistant.

**Acceptance Scenarios**:

1. **Given** the page, **When** I choose Claude, ChatGPT, Claude Code or Another app, **Then** I see that assistant's numbered steps and the address to copy.
2. **Given** I press Copy, **When** it succeeds, **Then** the page says so in words that a screen reader announces.
3. **Given** AI connections are switched off, **When** I open the page, **Then** it says so and shows no steps, and `/mcp` and the sign-in endpoints answer `404`.

### Edge Cases

- The client's metadata document can't be fetched, is too large, redirects, names a different `client_id`, or lives at a private network address: the request is refused as an unknown client, and no private address is ever contacted.
- Two refreshes with the same token within seconds of each other are a client race, not theft: one succeeds, the other gets `invalid_grant`, and the connection lives on.
- A connection unused for 60 days expires.
- A token request whose form can't be read, or is larger than 32 KB, is refused with `invalid_request`. It isn't an error on our side, so nothing is logged as one.
- A document is described by the pages that have text, whatever its conversion is doing: one that is being converted again keeps its old text, and one that is partly converted says how many of its pages have text.
- A person with no readable community can't allow an app; the page says there is nothing to share yet.

## Requirements *(mandatory)*

- **FR-001**: `/mcp` MUST speak Streamable HTTP, statelessly, and accept only access tokens issued for it.
- **FR-002**: Every tool MUST go through `DocumentKnowledgeService` with the token's person. No tool may read document data any other way.
- **FR-003**: The portal MUST publish protected-resource metadata (RFC 9728) and authorization-server metadata (RFC 8414), and include `iss` in authorization responses (RFC 9207).
- **FR-004**: Clients MUST be public clients using PKCE S256, identified by a Client ID Metadata Document or by dynamic registration.
- **FR-005**: Metadata documents MUST be fetched over HTTPS from public addresses only, without following redirects, with size and time limits.
- **FR-006**: Return addresses MUST match a registered one exactly, except the port of a loopback address, and MUST be HTTPS or loopback.
- **FR-007**: Codes and refresh tokens MUST be single-use, stored only as hashes, and expire (2 minutes, 60 days). A made-up one MUST be refused without reading the database, so that a flood of them needs no rate limit that would also block connected apps.
- **FR-008**: Every `/mcp` request MUST check that its connection is still live.
- **FR-009**: Consent MUST be given each time a client asks; nothing is approved automatically.
- **FR-010**: Tokens, codes, queries and document text MUST NOT appear in logs, traces or Sentry. Connecting and disconnecting MUST be logged with the person, the connection and the client's host.
- **FR-011**: A validated kill switch MUST turn the whole feature off.

### Key Entities

- **AiConnection**: one approval by one person for one client: name, client ID, return address, when connected, last used, expiry, when ended.
- **AiConnectionSecret**: a hashed single-use authorization code or refresh token of a connection.

## Success Criteria *(mandatory)*

- **SC-001**: A standard MCP client library connects and calls a tool with no NekoHOA-specific code.
- **SC-002**: For every tool and every role, no test can obtain a document outside the person's scope.
- **SC-003**: A disconnected app is refused on its next request.

## Assumptions

Decisions made without asking, per the constitution's Autonomous Delivery section.

- **Both registration methods**: Claude and ChatGPT prefer Client ID Metadata Documents; dynamic registration is deprecated in the current MCP specification but some clients still need it. A dynamically registered `client_id` carries its own signed registration, so nothing is stored for apps that never connect.
- **Any app may ask.** The page can't vouch for an app, so it shows where the access goes and says that NekoHOA doesn't check apps. A list of approved apps would block people's own choices for little gain, since consent is always explicit and access is read-only.
- **The consent page is the portal's own page**, and the metadata points to it directly, so people sign in where they always do.
- **Access tokens** are signed, last an hour and are checked against the live connection on every request, so disconnecting works at once.
- **One scope**, `documents:read`. Refresh tokens are always issued; a client that also asks for `offline_access` is accepted.
- **`who_is_responsible`**, the fourth tool in the handoff, arrived with the responsibility matrix (036, PR #393).
- **There is no profile page yet**, so connections are managed on the Connect your AI page itself, which every signed-in person can open.
- **ChatGPT's own documentation** couldn't be opened from the build environment; its steps follow several published guides and avoid claims about plans.
- **Per-PR environments** share Dev's settings and so advertise Dev's address. Connecting an AI is tested in the automated suite and works in Dev.

## Scenario → test map

| Scenario | Test |
| --- | --- |
| US1 Independent Test, SC-001 | `ConnectFlowTests.AStandardClient_DiscoversRegistersConnectsAndCallsATool`; `e2e/connect-ai.spec.ts` › "a signed-out person signs in, comes back to the request, and allows it" |
| US1-S1 | `ConnectFlowTests.WithoutAToken_TheAnswerLeadsToTheAuthorizationServer` |
| US1-S2 | `auth.guard.spec.ts` › "keeps the request of an AI app through sign-in, and nothing else"; `login.component.spec.ts` › "returns to the request that needed the sign-in"; `e2e/connect-ai.spec.ts` › "a signed-out person signs in…" |
| US1-S3 | `ConnectFlowTests.TheConsentPage_ShowsTheAppItsDestinationAndEachCommunity`; `allow-access.component.spec.ts` › "shows who asks, where the access goes, what it covers and what it cannot do" |
| US1-S4 | `ConnectFlowTests.Allow_GivesTheClientOneCode_ForAnHourLongTokenAndARefreshToken`; `allow-access.component.spec.ts` › "\"Allow\" answers the request and goes back to the app" |
| US1-S5 | `ConnectFlowTests.DontAllow_ReturnsAccessDenied_AndCreatesNothing`; `e2e/connect-ai.spec.ts` › "refusing sends the app away empty-handed…" |
| US1-S6 | `ConnectFlowTests.AnUnusableRequest_IsRefused_BeforeAndAfterTheDecision`; `allow-access.component.spec.ts` › "explains a request that cannot be used, offers no Allow button and goes nowhere" |
| US1-S7 | `ConnectFlowTests.ALocalApp_IsFlagged_AndMayUseAnyPort`; `allow-access.component.spec.ts` › "warns about an app on this computer" |
| US1-S8 | `ConnectFlowTests.ACode_IsRefused_WithAWrongVerifierClientOrAddress_OrWhenLate`; `ConnectFlowTests.ASecondUseOfACode_IsRefused_AndEndsTheConnection`; `ConnectFlowTests.AFormThatCantBeRead_IsRefused_NotAnError` |
| US2 Independent Test, US2-S1, SC-002 | `McpToolTests.EachRolesAi_GetsExactlyThatRolesDocuments_FromEveryTool`; `McpToolTests.AHiddenDocument_AnswersLikeAMissingOne` |
| US2-S2 | `McpToolTests.TheServer_OffersFourReadOnlyTools_AndTheAnsweringRules` |
| US2-S3, US2-S4 | `McpToolTests.SearchAndRead_CarryCitationsCommunityAndDraftState`; `McpToolTests.APartlyConvertedDocument_SaysWhichPagesAreMissing`; `McpToolTests.ADocumentBeingConverted_IsDescribedByTheTextItHas` |
| US2-S5 | `McpToolTests.BadInput_TellsTheAiWhatToSend` |
| US2-S6 | `McpToolTests.EndedMembership_TakesBoardDocumentsAway_WithoutReconnecting` |
| US2-S7 | `McpToolTests.Calls_AreLoggedAsReadsFromMcp_WithoutContentOrSecrets` |
| US2-S8 | `McpRateLimitTests.TooManyCalls_AreRefusedForThatPersonOnly` |
| US3 Independent Test, US3-S2, SC-003 | `ManageConnectionsTests.Disconnecting_EndsOneApp_OnItsNextRequest`; `connect-ai-page.component.spec.ts` › "asks before disconnecting, then removes the app" |
| US3-S1 | `ManageConnectionsTests.TheList_ShowsMyConnectedApps_AndTheAddress`; `connect-ai-page.component.spec.ts` › "lists the connected apps" |
| US3-S3 | `ManageConnectionsTests.SomeoneElsesConnection_CantBeEnded` |
| US3-S4 | `ManageConnectionsTests.RefreshTokens_Rotate_AndAReplayEndsTheConnection` |
| US3-S5 | `ManageConnectionsTests.PortalAndAiTokens_AreNotInterchangeable` |
| US4 Independent Test, US4-S1 | `connect-ai-page.component.spec.ts` › "shows the steps and the address for the assistant that is chosen"; `e2e/connect-ai.spec.ts` › "the page shows the steps and address for the chosen assistant, and fits a phone" |
| US4-S2 | `connect-ai-page.component.spec.ts` › "copies the address and says so to a screen reader" |
| US4-S3 | `AiConnectionSwitchTests.SwitchedOff_EverythingAnswers404_AndThePageIsTold`; `connect-ai-page.component.spec.ts` › "says so, and shows no steps, when AI connections are switched off" |
| Edge: unknown client documents | `ConnectFlowTests.ABadMetadataDocument_MakesTheClientUnknown`, `AClientIdWithAnUnreadableHost_IsUnknown`; `OAuthClientsTests.TheRealFetch_NeverConnectsToThisMachine`; `OAuthClientsTests.InternalAddresses_AreNotPublic`; `OAuthClientsTests.ADeadAddress_IsSkippedForTheNextOne` |
| FR-007: a flood | `OAuthRateLimitTests.ManyRegistrations_AreRefused_WhileConnectedAppsKeepRefreshing` |
| Edge: simultaneous refreshes | `ManageConnectionsTests.SimultaneousRefreshes_SucceedOnce` |
| Edge: 60 idle days | `ManageConnectionsTests.AnIdleConnection_Expires` |
| Edge: nothing to share | `ConnectFlowTests.SomeoneWithNoCommunity_CantAllowAnApp`; `allow-access.component.spec.ts` › "cannot be allowed when there is nothing to share" |
