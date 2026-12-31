# Feature Specification: MVP Design Foundation

**Feature Branch**: `037-mvp-design-foundation`
**Created**: 2026-12-31
**Status**: Draft
**Input**: MVP chunk M02, issue [#432](https://github.com/nbon12/hoa_management_system/issues/432): "MVP design foundation: flows, screen inventory and shared patterns". Plan: [`docs/mvp/plan.md`](../../docs/mvp/plan.md).

## Context

Several sessions build the MVP's screens in parallel. Without a shared starting point, each would invent its own table, form, dialog and wording, and put its page in a different place in the menu. This feature fixes those choices once:

- **where every MVP screen lives and who sees it**: [`design/inventory.md`](./design/inventory.md);
- **the path a person takes through each MVP journey**: [`design/flows.md`](./design/flows.md);
- **what each screen looks like**, drawn in the app's own styles: [`design/artboards/`](./design/artboards/);
- **the rules every screen follows**: [`design/patterns.md`](./design/patterns.md).

The shared components (list, form, confirmation, file import) join this spec with the pull requests that build them.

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

### Edge Cases

- A long name, address or email wraps instead of widening the page.
- The no-permission state never names the community, home or person that was asked for.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: The inventory MUST list every MVP screen with its address, menu entry, roles and owning chunk, and MUST include a navigation map for residents, board members, Community Managers and Company Administrators.
- **FR-002**: The flows MUST cover seven journeys: set up a community, add homes, charge dues, collect a payment, post news and events, handle a violation, and recover an account. Each MUST say where the person comes from, what can go wrong and where they end up.
- **FR-003**: A machine-readable design map MUST tie each chunk in the MVP plan to its flows, screens, artboards and states, and an automated check MUST fail when any of them is missing.
- **FR-004**: Each artboard MUST be one self-contained HTML file in the app's own colours, type and classes, produced by a documented command that other chunks can use for theirs.
- **FR-006**: Every artboard MUST pass an automated WCAG 2.1 AA check at 390 px and 1360 px, with the app's current styles. The checks MUST run on every pull request.
- **FR-007**: Text on the app's accent colours and links MUST reach a contrast of 4.5:1. Existing screens get this through the shared styles.

### Constitution Requirements

- **Tenant boundary, API contract, Database/runtime, File storage, Observability**: Not applicable. No endpoint, stored data or server code changes.
- **Authorization**: The inventory records the intended roles. Each chunk enforces them on the server. The no-permission state is presentation only.
- **Security and abuse controls**: Not applicable. Artboards hold invented data only.
- **Accessibility**: WCAG 2.1 AA, checked by axe at both widths.
- **Quality gates / Frontend testing**: Playwright for the artboards and the design map.
- **Executable & living spec**: Each acceptance scenario names its test in [`tasks.md`](./tasks.md).
- **Spec independence & parallelism**: This spec depends on no other. Chunks M03, M04 and M06 to M11 depend on it, as the MVP plan documents.
- **Autonomous delivery (no human steps)**: No step is assigned to a person. The design critique is done by an automated reviewer, and every check runs in CI.

## Success Criteria *(mandatory)*

- **SC-001**: All 13 MVP chunks are in the design map, and every chunk with a screen has at least one flow and one artboard.
- **SC-002**: No artboard has a WCAG 2.1 AA violation at 390 px or 1360 px.

## Assumptions

- The product name in artboards is the app's own, and all people, homes and communities in them are invented.
- Homes and dues are sections of Community settings, because the plan puts homes there and a Company Administrator needs them before a community has a manager. Balances, posts and violations are everyday work, so they are pages in the board menu.
- Board members see balances and violations but don't change them. Community Managers do. Accountants see balances only. Each chunk's spec may refine this, and updates the inventory when it does.
- A person who opens a whole page they may not use is still sent to their landing page with a message (spec 025 FR-028). The no-permission state is for a part of a page, or a page that is refused after it opened.
- M05, M12, M13 and M14 add no screen. M05's changes show in the statement that already exists.
- M11 redesigns spec 030's existing screens and makes their detailed artboards itself. This spec draws the two that set its frame: the portfolio and a community's settings while it is being set up.
- Primary buttons and links change from white or rose text to dark ink, the pairing spec 025 FR-038 already requires for the board banner, because the old pairings measure well under 4.5:1.
- Categories in the artboards are the ones the app already stores. These parts of the drawings need new storage, which their chunk's spec plans: drafts and scheduled times (M06); rule cited, photos, replies and history of a violation (M07); a company as an owner, since an owner has a first and a last name today (M03); and one late fee rule per community, since the amount and grace days are stored on each home today (M04).
