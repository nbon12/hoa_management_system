// 037: the MVP's screens. `npm run artboards -- ../specs/037-mvp-design-foundation/design`
// (from neko-hoa/) turns each one into design/artboards/<file>.html. All people, homes and
// communities are invented.

export default kit => {
  const { alert, card, choices, denied, field, form, header, loadError, loading } = kit;

  /** The four states of a page that loads data. Pass `none` when the page can be empty. */
  const loads = (noun, none) => [
    ['loading', 'Loading', loading(noun)],
    ['error', "Couldn't load", loadError(noun)],
    ...(none ? [['empty', 'Nothing yet', none]] : []),
    ['denied', 'Not allowed', denied()],
  ];

  // ── M09 notification settings ──────────────────────────────────────────────
  const toggles = (legend, items) => card(legend, `<div class="dlg-form">${choices(`Email me about`, items, { type: 'checkbox' })}</div>`);

  return [
    // M03: drawn in specs/038-properties-and-owners/design/screens.mjs

    // M04: drawn in specs/039-assessments-and-charges/design/screens.mjs

    // M06: drawn in specs/040-community-publishing/design/screens.mjs

    // M07: drawn in specs/041-violations-management/design/screens.mjs
    // M08: drawn in specs/042-account-recovery/design/screens.mjs

    // M09
    () => ({ file: 'notification-settings', title: 'Notification settings', area: 'resident', nav: '', role: 'Everyone who is signed in; each person sees the groups for their roles',
      main: `${header('Notification settings', { intro: 'Emails go to maya@example.com. Changes save as you make them.' })}
        ${toggles('Your home', [['Payment receipts and failed payments', true], ['Announcements', true], ['New events', false]])}
        ${card('Always on', '<p>You always get emails about violations at your home and decisions on your architectural requests, because they need you to act or are official notices.</p>')}
        ${toggles('Willow Bend board', [['New applications to vote on', true], ['Review period ended without a decision', true], ['Owner replied to a question', false]])}
        ${card('Text messages', `<p>Payment alerts can also be sent by text.</p>${form({ submit: 'Turn on texts', cancel: '', fields: [field('Mobile number', { type: 'tel', help: 'I agree to receive SMS payment alerts from NekoHOA. Msg & data rates may apply. Reply STOP to opt out.' })] })}`)}`,
      states: [['saved', 'Saved', '<p role="status">✓ Announcements turned off. You won’t get the next one.</p>'], ['refused', "Couldn't save", alert("Couldn't save. New events is still off. Try again.")], ...loads('your settings')] }),

    // M10: drawn in specs/044-board-overview/design/screens.mjs

    // M11: drawn in specs/030-company-administration/design/screens.mjs
  ];
};
