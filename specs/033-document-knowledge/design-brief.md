# Design brief — Document knowledge base (033)

Built from the existing tokens and components: pill buttons with an ink border, dashed separators, lavender table heads, a hand-lettered accent word in page titles. Light theme, WCAG 2.1 AA, and no state shown by color alone.

## 1. Board ▸ Documents (`/app/board/documents`, and per community in the company area)

- **Header**: "Documents *library*", with **Add a document** as the primary action.
- **Search inside documents**: a full-width field above the table. It searches this community's documents only. Results replace the table while a search is active: citation chip (`D12 p.3`), document title, and a snippet with matches in bold. Each result opens the review screen at that page. "Clear" returns to the table.
- **Table**: document (title, `D12`, page count), category, who can see it, status. The status is always words: "Converting · 6 of 24 pages" with a progress bar, "Draft", "Reviewed", "Failed — reason", "Not searchable yet".
- **Filters**: All, Needs review, Failed, as tabs with counts.
- **Empty state**: one sentence on what adding a document does, and the button.
- **Words that mean the same thing**: a card under the table with each group as a row of pills, and an inline form to add one.

## 2. Add a document (dialog)

File picker, title (filled from the file name), category, and **Who can see it** as three radio options, each with one line saying exactly who that includes. "Board" is preselected, with the hint "You can open it to owners after checking it." An option the person couldn't read themselves isn't offered.

## 3. Review screen (`…/documents/:id`)

- **Header**: back link, title, `D12`, status in words, and **Mark reviewed** (or **Reopen**). Delete sits apart, in the danger style.
- **Two panes**, PDF page left and text right, equal width. One page control drives both: Previous, a page number field, "of 24", Next. Below 900 px the panes stack, with the PDF first.
- **Text pane**: rendered text with an **Edit** button. Editing swaps in a monospace text area with Save and Cancel. If someone else saved first, a notice offers their version.
- **Details card**: title, category, authority, effective date, who can see it, replaces, summary. The AI's suggested visibility appears as a hint next to the choice, never applied.
- **While converting**: the panes show finished pages; a banner shows progress and says the page can be left.

## 4. Resident ▸ Documents

The existing page, plus the same "search inside documents" field, which also covers the parent association's owner documents and names the community of each result. Results open the PDF at the cited page in a new tab.
