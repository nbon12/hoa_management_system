export interface Step {
  /** `**bold**` marks a label exactly as the assistant shows it. */
  text: string;
  /** What to copy in this step. */
  copy?: 'address' | 'command';
  link?: { href: string; label: string };
}

export interface Assistant {
  key: string;
  label: string;
  steps: Step[];
  note?: string;
}

/** 034 US4: how to add a connector, in each assistant's own words. Sources are in the spec's quickstart. */
export const ASSISTANTS: readonly Assistant[] = [
  {
    key: 'claude', label: 'Claude',
    steps: [
      { text: 'Open the **Connectors** page in Claude.', link: { href: 'https://claude.ai/customize/connectors', label: 'Open Claude connectors' } },
      { text: 'Choose **Add**, then **Add custom connector**.' },
      { text: 'Paste this address and choose **Continue**.', copy: 'address' },
      { text: 'Keep the sign-in options Claude detected, and choose **Add**.' },
      { text: 'Choose **Connect**, sign in here if asked, then choose **Allow**.' },
    ],
    note: 'Claude at work or school? An owner of your organization adds the address once, in Organization settings › Connectors. Then you only need the last step.',
  },
  {
    key: 'chatgpt', label: 'ChatGPT',
    steps: [
      { text: 'In ChatGPT on the web, open **Settings**, then **Apps** (some accounts call it **Connectors**).' },
      { text: 'Open **Advanced settings** and turn on **Developer mode**.' },
      { text: 'Go back, choose **Create**, name it NekoHOA and paste this address.', copy: 'address' },
      { text: 'Keep **OAuth** as the sign-in method and save.' },
      { text: 'Sign in here if asked, then choose **Allow**.' },
    ],
    note: "If you don't see Developer mode, your plan or your workspace's admin doesn't offer it.",
  },
  {
    key: 'claude-code', label: 'Claude Code',
    steps: [
      { text: 'Run this command in your terminal.', copy: 'command' },
      { text: 'Start Claude Code, enter **/mcp**, choose **nekohoa** and sign in.' },
      { text: 'In the browser window that opens, choose **Allow**.' },
    ],
  },
  {
    key: 'other', label: 'Another app',
    steps: [
      { text: 'Find where your app adds a **remote MCP server**. Some apps call it a connector or an integration.' },
      { text: 'Paste this address. If the app asks for a type, choose **Streamable HTTP**.', copy: 'address' },
      { text: 'If it asks how to sign in, choose **OAuth** and leave the client ID and secret empty.' },
      { text: 'Sign in here if asked, then choose **Allow**.' },
    ],
  },
];

export const EXAMPLES: readonly string[] = [
  'Can I put up a fence, and who has to approve it?',
  'Who repairs a leaking roof: me or the association?',
  'What are the quiet hours? Tell me the page.',
];
