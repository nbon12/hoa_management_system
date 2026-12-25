# Design Brief: Ask About Your Documents

One page, "Ask your documents", in the resident, board and company areas. It reads like a conversation, and the source is always one click away.

## §1 The conversation

- Title, one line under it: "Answers come from the documents you can read, with the page to check."
- Before the first question: three example questions as buttons. They fill in and send.
- A question is a lavender bubble on the right. An answer is plain text on the page's own background, full width, because it can hold tables and lists. Citations are small violet links.
- While waiting: one quiet line under the question that changes with the work, such as "Searching for “fence height”" and "Reading D12". No spinner. It disappears when the answer starts.
- Below each answer: "Copy".
- The question box stays at the bottom, grows to six lines, and sends with Enter; Shift+Enter makes a new line. While an answer is coming, the Send button is Stop.
- Under the box, small: "Answers can be wrong and aren't legal advice. Check the page it cites." Then what is left today, only when it is five or fewer.
- "New conversation" at the top right once there is one.

## §2 When it can't be used

- Owners not included: "Your board hasn't opened this to owners." with a button to Connect your AI.
- Off or no key: "Asking questions isn't available right now." with links to search and Connect your AI.
- A limit reached: said in place of the answer, with when it resets. The question stays in the box.

## §3 For people who manage documents

A dashed card under the conversation: a checkbox "Owners can ask too" with one line on what that means, and "42 of 500 questions used this month".

## Accessibility

- The conversation is a `log` region, so finished answers are announced; the status line is a polite `status`. Streaming text isn't announced word by word: the answer is marked busy until it is complete.
- Everything works by keyboard; focus stays in the question box after sending.
- On a phone the box sits above the keyboard and nothing scrolls sideways.
