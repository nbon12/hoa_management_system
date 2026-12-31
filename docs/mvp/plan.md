# MVP plan

How Claude finishes the MVP without a person running it. Status lives on GitHub: [the MVP board](https://github.com/nbon12/hoa_management_system/issues/430) and its sub-issues. This file holds only what doesn't change from day to day.

## What the MVP is

**A management company can set up a real HOA and run it for a month with no engineer and no seed data.** It is done when the end-to-end suite of chunk M13 passes ([#443](https://github.com/nbon12/hoa_management_system/issues/443)).

On 2026-12-31, only seed code could create a home, charge dues, post an announcement or event, or record a violation, and a forgotten password couldn't be reset. Residents could see and pay, but nobody could run the community. Most of that had no issue, so closing every open issue would not have produced a usable product.

## Chunks

| Chunk | Issue | Starts after | Spec | Guarded areas |
|---|---|---|---|---|
| M02 Design foundation | [#432](https://github.com/nbon12/hoa_management_system/issues/432) | – | 037 | – |
| M03 Homes and owners | [#433](https://github.com/nbon12/hoa_management_system/issues/433) | M02 | 038 | Auth |
| M04 Dues and charges | [#434](https://github.com/nbon12/hoa_management_system/issues/434) | M02 | 039 | Payments |
| M05 Payments that finish | [#435](https://github.com/nbon12/hoa_management_system/issues/435) | – | amends 006 | Payments, `infra/` |
| M06 Announcements and events | [#436](https://github.com/nbon12/hoa_management_system/issues/436) | M02 | 040 | – |
| M07 Violations | [#437](https://github.com/nbon12/hoa_management_system/issues/437) | M02 | 041 | – |
| M08 Account recovery | [#438](https://github.com/nbon12/hoa_management_system/issues/438) | M02 | 042 | Auth |
| M09 Notification settings | [#439](https://github.com/nbon12/hoa_management_system/issues/439) | M02 | 043 | Payments |
| M10 Board home | [#440](https://github.com/nbon12/hoa_management_system/issues/440) | M02 | 044 | – |
| M11 Company screens design pass | [#441](https://github.com/nbon12/hoa_management_system/issues/441) | M02 | finishes 030 | Auth (shares screens with M03 and M08) |
| M12 Production safety | [#442](https://github.com/nbon12/hoa_management_system/issues/442) | – | amends several | Payments, `infra/` |
| M13 End-to-end proof | [#443](https://github.com/nbon12/hoa_management_system/issues/443) | M03–M08 | 045 | – |
| M14 Production environment | [#444](https://github.com/nbon12/hoa_management_system/issues/444) | M12, M13 | 046 | `infra/` |

Spec numbers are assigned here so that parallel sessions don't pick the same one. If the issue's "Depends on" line differs from this table, the issue wins.

Two chunks that share a guarded area don't run at the same time.

**After the MVP:** vendor management (#179), budget planner (#225), restricting resident rights (#252), bundle size (#239), poll authoring. AI chat (#224) looks delivered by spec 035.

## Who does what

- **Coordinator:** one long-lived session that follows `.routines/mvp-coordinator.md` a few times a day. It starts and nudges workers and never writes code.
- **Worker:** one session per chunk. It owns the chunk from spec to merge, then closes the issue.
- **Subagents:** short-lived helpers a worker starts for research, design critique, independent parts of the build and review.
- **Done story sweep:** still looks after everything that isn't labelled `mvp`, `mvp-board` or `mvp-planned`. The last one marks issues that a chunk covers or that wait until after the MVP.

## How workers keep their context small

- **GitHub is the memory, not the conversation.** Any session must be able to continue a chunk from its issue, spec and branch alone.
- After each step (spec, design, each merged PR), post a **handoff comment** on the chunk's issue: what is merged, what is in progress and on which branch, decisions made, and the next step.
- Give wide reading, long logs and test output to a subagent that returns the conclusion.
- **Several small PRs, not one.** Each PR is one reviewable slice that leaves `main` working, usually one user story, and under about 800 changed lines without specs, generated files and lock files. Merge a slice before you start the next.
- Post on the board only what another chunk needs to know. Read the board before you start a slice.
- Two open PRs with migrations collide on the EF model snapshot. Before you mark a PR ready, merge `main`, and if another migration landed, delete yours and generate it again. Copy any hand-written SQL into the new one, and compare the two before you push.

## How every screen gets designed

Claude designs the screens. No chunk waits for an outside design.

1. **Flow first.** Draw the steps a person takes, including where they come from, what can go wrong and where they end up.
2. **Artboards.** One self-contained HTML file per screen in the spec's `design/` folder, using the app's own colours, type and components. Cover empty, loading, error and no-permission states, and phone and desktop widths.
3. **Critique.** Render them with Playwright. A fresh subagent that sees only the images and the user story checks them for clarity, consistency with the M02 patterns, accessibility and plain wording. Fix what it finds.
4. **Build** from shared components, with a Storybook story per state.
5. **Compare.** Screenshot the built screen next to its artboard, fix the differences, and put both images in the PR.

## Limits

- **Two workers at a time**, because Claude usage limits have already stopped scheduled runs.
- **Cloud test spend:** the existing Google Cloud budget stays as it is: $25 a month for per-PR environments, with alert emails at 80% and 100%. It warns but doesn't stop spending. Automatic limits (M01, #431) were dropped on 2026-12-31.
- **Pause:** add `hold` to the board to stop everything, or to one chunk to stop that one. Workers check for it before each slice and each merge, and the coordinator interrupts running ones on its next run.
- **Drop a chunk:** close it as not planned.
- Merging follows `.routines/merge-policy.md`. Payments stay in Stripe test mode until M14, and production stays switched off.
