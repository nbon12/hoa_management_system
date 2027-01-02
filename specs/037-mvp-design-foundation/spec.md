# Feature Specification: MVP Design Foundation

**Feature Branch**: `037-mvp-design-foundation`
**Created**: 2026-12-31
**Status**: Draft
**Input**: MVP chunk M02, issue [#432](https://github.com/nbon12/hoa_management_system/issues/432): "MVP design foundation: flows, screen inventory and shared patterns". Plan: [`docs/mvp/plan.md`](../../docs/mvp/plan.md).

## Context

Several sessions build the MVP's screens in parallel. Without a shared starting point, each would invent its own table, form, dialog and wording, and put its page in a different place in the menu. This feature fixes those choices once:

- **where every MVP screen lives and who sees it**: [`design/inventory.md`](./design/inventory.md);
- **the path a person takes through each MVP journey**: [`design/flows.md`](./design/flows.md);
- **what each screen looks like**, drawn in the app's own styles: each screen's artboard is in the spec of the chunk that builds it, linked from the inventory;
- **the pieces the screens are built from**, and the rules every screen follows: [`design/patterns.md`](./design/patterns.md).

It extends the look already in `neko-hoa/`. It doesn't replace it, and it adds no page to the product by itself.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Find a screen's flow and artboard (Priority: P1)

As the session that builds an MVP chunk, I look the chunk up and find its screens, the address and menu entry of each one, the roles that may open it, the journey it belongs to and its artboard.

**Why this priority**: every other chunk with a screen waits for it.

**Independent Test**: read the chunk table in the MVP plan, and for each chunk follow the design map to a flow that exists and to artboards that render.

**Acceptance Scenarios**:

1. **Given** the chunks in the MVP plan's table, **When** the design map is read, **Then** every chunk is in it exactly once, either with at least one screen or with the reason it has none.
2. **Given** a chunk with screens, **When** I follow the map, **Then** each screen names an address, at least one role, a flow that is a heading in `design/flows.md` and an artboard file that exists.
3. **Given** an artboard, **When** it is opened at phone (390 px) and desktop (1360 px) width, **Then** it shows the states the map lists for it, doesn't scroll sideways, and an automated WCAG 2.1 AA check finds no violation.
4. **Given** a staff or resident screen that loads data, **When** its artboard is opened, **Then** it shows the loading, error and no-permission states, and the empty state wherever the screen can be empty.
5. **Given** a later chunk adds artboards to its own spec's `design/artboards` folder, **When** the design checks run, **Then** those artboards get the same width and accessibility checks, with no change to the checks.

---

### User Story 2 - Show a list the same way everywhere (Priority: P1)

As a manager, every list I open (homes, balances, posts, violations) searches, filters, sorts and pages the same way, and tells me plainly when there is nothing to show or something went wrong.

**Why this priority**: six of the eight chunks with screens start from a list.

**Independent Test**: render the shared list with sample homes in each state, at phone and desktop width.

**Acceptance Scenarios**:

1. **Given** a list with rows, **When** it is shown, **Then** it is a table named by its heading, each column header is a real header cell, and the footer reads "Showing 1–25 of 120".
2. **Given** filters with counts, **When** I choose one, **Then** it is marked as pressed, the others aren't, and the page is told which filter to load.
3. **Given** a sortable column, **When** I choose its header twice, **Then** the page is asked for ascending and then descending order, and the header says which order is in use.
4. **Given** I type in the search box, **When** I pause, **Then** the page is asked once for what I typed, not once per letter.
5. **Given** a list whose page is loading, failed to load, has nothing in it, has nothing that matches, or isn't mine to see, **When** it is shown, **Then** it says which of the five it is, in words that name the thing listed (except when it isn't mine to see, which never names what was asked for), and offers the next step: "Try again" after a failure, "Clear search and filters" when nothing matches.
6. **Given** a phone, **When** the list is shown, **Then** each row becomes a block with the column name beside each value, a "Sort by" menu replaces the header buttons, nothing scrolls sideways, and assistive technology still reads a table.

---

### User Story 3 - Fill in a form the same way everywhere (Priority: P1)

As a manager, every form I fill in labels its fields, says which are optional, and tells me what to fix without losing what I typed.

**Why this priority**: every chunk that creates something needs it.

**Independent Test**: render the shared form with a missing required field, save, and follow the error to the field.

**Acceptance Scenarios**:

1. **Given** a field, **When** it is shown, **Then** its visible label is tied to its control, an optional field says "(optional)", and its help text is read with it.
2. **Given** a form with errors, **When** I save, **Then** a summary lists each error, takes the focus, and choosing an error moves the focus to its field; each field also shows its own error and is marked invalid.
3. **Given** a form that is saving, **When** I press the button again, **Then** nothing is sent twice, and the button says it is saving.
4. **Given** the server refuses the change, **When** the answer arrives, **Then** the reason shows at the top of the form as an alert, and what I typed is still there.

---

### User Story 4 - Confirm before a change that matters (Priority: P2)

As a manager, before I retire a home, post a charge or remove a post, I'm told what will happen and what won't.

**Independent Test**: open the shared confirmation for a sample change, confirm it, refuse it from the server, and cancel it.

**Acceptance Scenarios**:

1. **Given** a change that needs confirming, **When** the dialog opens, **Then** its title asks about the named thing, it lists what happens and what doesn't change, and the confirm button repeats the verb.
2. **Given** a change that must record why, **When** I confirm without a reason, **Then** nothing is sent and the reason field shows an error; **When** I give one, **Then** it is sent with the change.
3. **Given** the change is being made, **When** I press confirm again or Esc, **Then** nothing is sent twice and the dialog stays open.
4. **Given** the server refuses, **When** I can't fix it in the dialog, **Then** the dialog shows why and the only button left is "Close".

---

### User Story 5 - Import a file and see what's wrong with each row (Priority: P2)

As a manager, I import homes from a spreadsheet, see what will be saved before it is, and when a row is wrong I'm told which row, which column and why, and nothing is saved.

**Independent Test**: take a sample file through the shared import with no errors, and with one bad row.

**Acceptance Scenarios**:

1. **Given** I haven't chosen a file, **When** the import opens, **Then** I can download a template and choose a file by keyboard or by mouse.
2. **Given** a file of the wrong type, an empty file or one over the size limit, **When** I choose it, **Then** I'm told which rule it breaks and it isn't sent.
3. **Given** a file with no errors, **When** it has been checked, **Then** I see how many rows will be added and a preview of them, and nothing is saved until I choose to.
4. **Given** a file with one bad row, **When** it has been checked, **Then** I'm told nothing was saved, the row number, column, value and problem are listed, and there is no button to save.
5. **Given** the file is being checked or saved, **When** I look at it, **Then** the page says so, and choosing a file or saving again isn't possible.

### Edge Cases

- A filter or search that returns nothing keeps the search box and filters on the page, so the person can undo it.
- A file with hundreds of errors lists the first 50 and says how many more there are.
- A list that reloads keeps its rows on the page and says it is busy, so the page doesn't jump.
- A long name, address or email wraps instead of widening the page.
- The no-permission state never names the community, home or person that was asked for.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: The inventory MUST list every MVP screen with its address, menu entry, roles and owning chunk, and MUST include a navigation map for residents, board members, Community Managers and Company Administrators.
- **FR-002**: The flows MUST cover seven journeys: set up a community, add homes, charge dues, collect a payment, post news and events, handle a violation, and recover an account. Each MUST say where the person comes from, what can go wrong and where they end up.
- **FR-003**: A machine-readable design map MUST tie each chunk in the MVP plan to its flows, screens, artboards and states, and an automated check MUST fail when any of them is missing.
- **FR-004**: Each artboard MUST be one self-contained HTML file in the app's own colours, type and classes, produced by a documented command that other chunks can use for theirs.
- **FR-005**: Shared components MUST exist for: a list with search, filters, sorting and paging; the loading, error, empty, no-match and no-permission states; a form with labelled fields and an error summary; a confirmation dialog; and a file import with row errors.
- **FR-006**: Each shared component MUST have unit tests and a Storybook story per state. Every artboard and every such story MUST pass an automated WCAG 2.1 AA check at 390 px and 1360 px, with the app's current styles. The checks MUST run on every pull request.
- **FR-007**: Text on the app's accent colours and links MUST reach a contrast of 4.5:1. Existing screens get this through the shared styles.
- **FR-008**: Shared components MUST NOT call the server or decide who may do what. The page that uses them does the first, and the server does the second.

### Constitution Requirements

- **Tenant boundary, API contract, Database/runtime, File storage, Observability**: Not applicable. No endpoint, stored data or server code changes.
- **Authorization**: The inventory records the intended roles. Each chunk enforces them on the server. The no-permission state is presentation only.
- **Security and abuse controls**: Artboards hold invented data only. The import component checks type and size as a convenience, and shows file content as text.
- **Accessibility**: WCAG 2.1 AA, checked by axe at both widths, with keyboard and focus behavior covered by unit tests.
- **Quality gates / Frontend testing**: Karma with Angular Testing Library for components; Playwright for stories and artboards; a Storybook story per state.
- **Executable & living spec**: Each acceptance scenario names its test in [`tasks.md`](./tasks.md).
- **Spec independence & parallelism**: This spec depends on no other. Chunks M03, M04 and M06 to M11 depend on it, as the MVP plan documents.
- **Autonomous delivery (no human steps)**: No step is assigned to a person. The design critique is done by an automated reviewer, and every check runs in CI.

## Success Criteria *(mandatory)*

- **SC-001**: All 13 MVP chunks are in the design map, and every chunk with a screen has at least one flow and one artboard.
- **SC-002**: No artboard or shared-component story has a WCAG 2.1 AA violation at 390 px or 1360 px.
- **SC-003**: A new list, form, confirmation or import screen needs no new styles for its standard states.

## Assumptions

- The product name in artboards is the app's own, and all people, homes and communities in them are invented.
- Homes and dues are sections of Community settings, because the plan puts homes there and a Company Administrator needs them before a community has a manager. Balances, posts and violations are everyday work, so they are pages in the board menu.
- Board members see balances and violations but don't change them. Community Managers do. Accountants see balances only. Each chunk's spec may refine this, and updates the inventory when it does.
- A person who opens a whole page they may not use is still sent to their landing page with a message (spec 025 FR-028). The no-permission state is for a part of a page, or a page that is refused after it opened.
- M05, M12, M13 and M14 add no screen. M05's changes show in the statement that already exists.
- M11 redesigns spec 030's existing screens and makes their detailed artboards itself. This spec draws the two that set its frame: the portfolio and a community's settings while it is being set up.
- Primary buttons and links change from white or rose text to dark ink, the pairing spec 025 FR-038 already requires for the board banner, because the old pairings measure well under 4.5:1.
- Categories in the artboards are the ones the app already stores. These parts of the drawings need new storage, which their chunk's spec plans: drafts and scheduled times (M06); rule cited, photos, replies and history of a violation (M07); a company as an owner, since an owner has a first and a last name today (M03); and one late fee rule per community, since the amount and grace days are stored on each home today (M04).
