# Design brief — Connect your own AI (034)

Existing tokens and components only. WCAG 2.1 AA, no state shown by color alone.

## 1. Connect your AI (`/app/connect-ai`)

For someone who has never heard of MCP. The word doesn't appear outside the "Another app" steps.

- **Header**: "Connect your *AI*". One sentence: use the assistant you already have to ask about your association's documents.
- **What it can do**: three short lines with a mark each: reads the documents you can already see; can't change anything or see payments; you can disconnect it here at any time.
- **Steps card**: a choice of assistant (Claude, ChatGPT, Claude Code, Another app) as a radio group styled as pills. Below it, numbered steps with the exact labels that assistant uses. The step that needs the address contains it, in monospace, with a **Copy** button that changes to "Copied" and announces it. Claude Code shows the full command instead.
- **Try asking**: three example questions, so the first message isn't a blank box.
- **Connected apps**: a list, one row per app: name, the site it connects through ("claude.ai", or "An app on your computer"), connected date, last used. **Disconnect** opens a confirmation that says what stops working.
- **Empty state**: "Nothing is connected yet."
- **Footnote**: answers come from the assistant, can be wrong, and aren't legal advice; check the cited page.
- **Phone**: one column, the address wraps, buttons are at least 44 px high.

## 2. Allow access (`/connect`)

Outside the app shell, one centred card, like the invitation page. The decision must be answerable from the card alone.

- **Title**: "Allow *Claude* to read your documents?" with the app's name.
- **Where it goes**: "Access will be sent to **claude.ai**." This line is never smaller than body text. For a loopback address: a warning box, "This app runs on your computer. Allow it only if you just started connecting an app there."
- **It can read**: one row per community with "Owner documents", "Owner and board documents" or "All documents".
- **It can't**: change anything, see payments or see other people's information.
- **Signed in as** the email, with **Use another account**.
- **Buttons**: **Allow** (primary) and **Don't allow**, same size.
- **Fine print**: NekoHOA doesn't check who makes this app. You can disconnect it at any time under Connect your AI.
- **Unusable request**: a plain explanation and a link to Connect your AI. No Allow button and no redirect.
- After Allow: "Taking you back to claude.ai…", in case the browser is slow.
