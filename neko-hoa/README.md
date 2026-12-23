# NekoHOA (Angular)

<!-- REPOWISE:START section=frontend-overview -->
Angular 21 resident, board and company portal. Core routes under `src/app/features/` (ai-connections, ask, auth, board, community, community-settings, company, dashboard, invitations, landing, library, payments, property, responsibilities). API base URL from `src/environments/` (development: backend at `http://localhost:5212`, `api/v1`). Run: `npm start` from this directory; E2E: `npx playwright test`.
<!-- REPOWISE:END -->

## Development server

Run `ng serve` for a dev server. Navigate to `http://localhost:4200/`.

## Build

Run `ng build` to build the project. Artifacts are stored in `dist/`.

## Tests

- Unit: `ng test`
- E2E: see `e2e/` and `playwright.config.ts`
