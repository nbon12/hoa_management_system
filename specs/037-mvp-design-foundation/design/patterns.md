# Shared patterns

What every MVP screen has in common. The styles are in `neko-hoa/src/styles/_patterns.scss` and `neko-hoa/src/styles.scss`. Spec 030's [conventions](../../030-company-administration/design/00-conventions.md) §6 to §8 still hold (refusal wording, dialogs, dates, accessibility). This page adds to them.

## Pages

- One `h1`, which names the thing: "14 Lantern Way", not "Home details". Actions sit to its right, and at most one of them is primary.
- A page below a menu entry starts with a breadcrumb back to that entry.
- The main button says what it does: "Add home", "Record and email the owner". Never "Submit" or "OK".

## Lists

- One card holds the heading, actions, filters with counts, search, table and paging. The first column names the row and links to it.
- One filter at a time. 25 rows a page.
- In a narrow space each row becomes a block, with the column name beside each value, and a "Sort by" menu replaces the header buttons.
- Money is right-aligned with two decimals. A credit or payment starts with a minus sign (−).

## The five states

| State | Words | Next step |
|---|---|---|
| Loading | "Loading homes…", read aloud, with gray bars on screen | – |
| Couldn't load | "Couldn't load homes." | "Try again" |
| Nothing yet | What is missing, and what adding one does | The main action, if the person may take it |
| Nothing matches | "No homes match your search and filters." | "Clear search and filters" |
| Not allowed | "You don't have access to this." Never names what was asked for | A link to the person's start page |

A person who opens a whole page they may not use is still sent to their landing page with a message (spec 025 FR-028). "Not allowed" is for part of a page, or a page that is refused after it opened.

## Forms

- Labels are above their fields, in plain sentence case. Required is the default, and "(optional)" marks the rest.
- On save, a summary of the problems takes the focus at the top, and each field shows its own.
- A refusal from the server shows at the top. What was typed stays.
- Single settings save as they change ("✓ Saved"). Everything else has a button.

## Confirming

Confirm what can't be undone, what emails people and what moves money. The title asks about the named thing, "What happens" and "What doesn't change" list the effects, and the button repeats the verb. Ask for a reason when the record needs one.

## Importing a file

Template, choose, check, preview, save. All or nothing: one bad row saves nothing, and the row number, column, value and problem are listed.

## Colour

Text on `--rose` and `--violet` is `--on-accent` (dark ink), never white. Links are ink with a rose underline. Colour never carries the meaning alone.

## Components

In `neko-hoa/src/app/shared/patterns/`, with a Storybook story per state under "Patterns". None of them calls the server: the page loads and saves, and passes the result in.

| Component | Use it for |
|---|---|
| `app-list-table` with `appListCell` | Every list. Give it columns, rows, `state`, filters, sort and page; it asks for a new page of data through its outputs |
| `app-state-panel` | The five states, in anything that isn't a list |
| `app-edit-form`, `app-form-field`, `appFieldControl`, `app-choice-group` | Every create or edit form. Radio buttons and checkboxes go in a choice group. Pass problems back as `errors` and a server refusal as `refusal` |
| `app-confirm-dialog` | Confirming one change to one named thing, with a reason if the record needs one |
| `app-file-import` | Importing a CSV. The server checks the file and returns the preview or the row errors |

## Making artboards for your chunk

1. Write `design/screens.mjs` in your spec's folder. Copy the shape of [spec 044's](../../044-board-overview/design/screens.mjs). The helpers it receives are in `neko-hoa/scripts/artboards/kit.mjs`.
2. From `neko-hoa/`, build them and run the checks. The checks find your `design/artboards/` folder on their own.

```bash
npm run artboards -- ../specs/044-board-overview/design
npm run build-storybook
npm run test:design
```

3. When you add, move or redraw a screen, point [`design-map.json`](./design-map.json) at your artboard and update [`inventory.md`](./inventory.md).
