# MVP flows

The path a person takes through each MVP journey. The heading's anchor is the flow's name in [`design-map.json`](./design-map.json). Screen names match [`inventory.md`](./inventory.md), and the drawings are in [`artboards/`](./artboards/).

In each picture a box is a screen or a step, a rounded box is where the journey ends, and a dashed line is something going wrong.

## Set up a community

**Who:** Company Administrator, then the Community Manager. **From:** signing in to the company area, or "Add community" in the menu.

```mermaid
flowchart LR
  A[Portfolio] --> B[Add community]
  B --> C[Community being set up]
  C --> D[Appoint a manager]
  D --> E[Add homes]
  E --> F[Set dues and late fees]
  F --> G[Mark Active]
  G --> H([Residents can sign in])
  B -.name taken.-> B
  G -.no manager.-> D
```

| What can go wrong | What the person sees | Where they end up |
|---|---|---|
| The community name is in use | The reason under the name field | On the form, with everything they typed |
| Nobody manages the community | "It needs a Community Manager with no end date" | On the community, with "Appoint a manager" |
| They leave halfway | The set-up list shows what is done and what is next | On the community, from "Next step" in the portfolio |

**Ends:** the community is Active, scheduled invitations have been sent, and dues start on each home's next due day.

## Add homes

**Who:** Community Manager or Company Administrator. **From:** the set-up list, or Community settings › Homes.

```mermaid
flowchart LR
  A[Homes] --> B[Import homes]
  A --> C[Add a home]
  B --> D[Choose a file]
  D --> E{Any bad rows?}
  E -->|no| F[Preview]
  E -.yes, nothing saved.-> G[Rows to fix]
  G --> D
  F --> H[Saved]
  C --> H
  H --> I[Invite owners]
  I --> J([Owners get an email])
```

| What can go wrong | What the person sees | Where they end up |
|---|---|---|
| Wrong file type, empty, or too large | Which rule the file breaks | Choosing a file again |
| One bad row or more | Row, column, value and problem. Nothing is saved | Choosing the corrected file |
| The address is already a home | The reason at the top of the form | On the form |
| One owner can't be invited | Which home, and why. The others are still invited | On the list |
| An owner has no email | "No resident" beside the home | On the list, filtered to those homes |

**Ends:** the homes are listed, and each owner is invited or shown as "No resident". In a community that isn't Active, invitations wait until it is.

## Charge dues

**Who:** nobody, for monthly dues: a job posts them. The Community Manager handles the exceptions. **From:** Balances in the board menu, or "Homes that owe money" on Community Home.

```mermaid
flowchart LR
  S[Dues and late fees] --> J[Monthly job]
  J --> L[A home's ledger]
  H[Community Home] --> B[Balances]
  B --> L
  L --> C[Add a charge or credit]
  L --> K[Record a check]
  L --> U[Undo an entry]
  C --> Z([The resident's statement shows it])
  K --> Z
  U --> Z
  C -.no reason given.-> C
```

| What can go wrong | What the person sees | Where they end up |
|---|---|---|
| An entry was wrong | Entries can't be edited. "To correct one, undo it" | On the ledger |
| The check is already recorded | The reason, and only "Close" | On the ledger |
| No reason given | "Enter a reason" under the field | In the dialog |
| The home was retired meanwhile | The reason, and only "Close" | On the ledger, up to date |

**Ends:** the entry is on the ledger with who made it and why, and on the resident's statement.

## Collect a payment

**Who:** Resident. **From:** Dashboard, Statement or a payment email. These screens exist (spec 006). M05 finishes what happens behind them.

```mermaid
flowchart LR
  A[Statement] --> B[One-time payment]
  A --> R[Recurring]
  B --> C{Card or bank}
  C -->|card| D([Paid, receipt emailed])
  C -->|bank| E[Pending on the statement]
  R --> E
  E --> D
  E -.returned by the bank.-> F[Failed, with the reason]
  F --> B
```

| What can go wrong | What the person sees | Where they end up |
|---|---|---|
| The card is declined | The reason, beside the payment form | On the form, to try another way |
| A bank payment is still clearing | "Pending", never "Failed" | On the statement |
| Auto-pay fails | An email with a link to pay now | On One-time |

**Ends:** the balance goes down once, and one receipt is emailed.

## Post news and events

**Who:** Community Manager or Board Member. **From:** Announcements and events in the board menu.

```mermaid
flowchart LR
  A[Announcements and events] --> B[Write an announcement]
  A --> C[Add an event]
  B --> D{When?}
  C --> D
  D -->|now| E([Residents see it])
  D -->|later| F[Scheduled]
  F --> E
  B --> G[Draft]
  G --> B
  E --> H[Email, if chosen]
  H --> N[Notification settings]
  E --> G2[Residents answer an event]
  G2 --> W[Who is coming]
  C -.starts in the past.-> C
```

| What can go wrong | What the person sees | Where they end up |
|---|---|---|
| Someone else edited it | "Someone else changed this announcement" | On the form, with a way to reload |
| An event moves or is called off | The people who are going are named in the confirmation, and get an email | On the list |
| It was posted by mistake | "Remove", with a warning that sent emails can't be called back | On the list |
| A resident doesn't want the email | A link in it that turns that kind off, and one to the notification settings | On a page that says it is off, or on their settings |

**Ends:** residents of that community see the post, and those who get that email received it. Events collect who is going.

## Handle a violation

**Who:** Community Manager, then the home's owner. **From:** Violations in the board menu. The owner comes from an email or their dashboard.

```mermaid
flowchart LR
  A[Violations] --> B[Record a violation]
  B --> C[Owner is emailed]
  C --> D[The owner's view]
  D --> E[Reply with a message or photo]
  E --> F[The manager's view]
  F --> G[Send a message or change the date]
  G --> C
  F --> H([Closed, owner emailed])
  H -.not fixed after all.-> R[Reopened with a new date]
  R --> C
  C -.date passes.-> O[Overdue]
  O --> F
```

| What can go wrong | What the person sees | Where they end up |
|---|---|---|
| No home chosen, or a date in the past | The problem under each field | On the form |
| The home has no owner email | That the owner wasn't emailed, and where to add one | On the violation |
| The owner replied while the manager was closing it | That it changed, and to reload | On the violation |
| The owner doesn't answer | "Overdue" in the list and on Community Home | On the violation |
| Someone opens another home's violation | The no-permission state, which names nothing | Their home page |

**Ends:** the violation is closed, and its history shows who did what and when.

## Recover an account

**Who:** anyone who can't sign in. **From:** "Forgot password" on either sign-in page.

```mermaid
flowchart LR
  A[Sign in] --> B[Forgot your password]
  B --> C[Same answer for every email]
  C --> D[Email with a link]
  D --> E[Choose a new password]
  E --> F([Sign in with it])
  D -.used or older than 1 hour.-> G[Link doesn't work]
  G --> B
  P[Password, while signed in] --> F2([Other devices signed out])
```

| What can go wrong | What the person sees | Where they end up |
|---|---|---|
| No account has that email | The same answer as for one that does | Checking their email, or trying again |
| The link was used or is too old | "This link doesn't work any more", and why | Asking for a new one |
| The new password breaks a rule, or the two don't match | The problem under the field | On the form, and the link still works |
| The current password is wrong too often | To wait 30 minutes, or get a link by email | On the form |
| Too many tries | "Too many requests. Wait a few minutes, then try again." | On the form |

**Ends:** they can sign in, every other session is signed out, and connected AI apps are disconnected.
