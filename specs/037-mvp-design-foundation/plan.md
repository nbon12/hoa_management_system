# Implementation Plan: MVP Design Foundation

**Branch**: `037-mvp-design-foundation` | **Date**: 2026-12-31 | **Spec**: [spec.md](./spec.md)

## Summary

Documents (inventory, flows, patterns), generated artboards, five shared Angular components, and design checks that run in CI over both the artboards and the Storybook stories.

## Technical Context

- **Language**: TypeScript, Angular 21 (`neko-hoa`); Node ES modules for the artboard builder.
- **New dev dependency**: `@axe-core/playwright`. Nothing new ships to users.
- **Testing**: Karma and Angular Testing Library for components; Playwright for artboards and stories.
- **No backend, database or infrastructure change.**

## Constitution Check

- Technology fit, tenancy, API, migrations, storage: not applicable (frontend and documents only).
- Section 6: phone and desktop widths, WCAG 2.1 AA and keyboard access are tested.
- Section 9: Jasmine/Karma, Angular Testing Library, Playwright and Storybook, as required.
- Section 11: every scenario maps to a test in `tasks.md`.
- Section 14: no human step or gate.

## Decisions

| Decision | Why | Rejected |
|---|---|---|
| Pattern styles are global classes in `src/styles/_patterns.scss` | Artboards and components use the same CSS, so a drawing shows what is built. The checks load the app's current styles into each artboard, so a style change is tested even before the files are rebuilt | Component-scoped styles, copied into each artboard |
| Artboards are generated from `design/screens.mjs` by `npm run artboards` | One frame and one set of helpers. Every file is still self-contained | Hand-written HTML with some 20 KB of CSS pasted into each |
| Lists stack into blocks when their **container** is narrow | It also works in a drawer or a settings section, where the window is wide but the list isn't | A media query on the window |
| Table roles are written out | Changing `display` on table elements removes their meaning in browsers | Two copies of the markup |
| Checks discover `specs/*/design/artboards/*.html` and stories titled `Patterns/…` | Later chunks are covered without editing the checks | A fixed file list |
| Dark ink on the accent colours | Reaches AA with no new hue | A darker rose, which changes the look |

## Slices

1. Spec, documents, artboards, design checks and contrast fix. It touches `.github/`, so it gets the independent review.
2. The list and the state panel.
3. Form, confirmation and file import.
