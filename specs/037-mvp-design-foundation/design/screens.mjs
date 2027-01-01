// 037: the MVP's screens. `npm run artboards -- ../specs/037-mvp-design-foundation/design`
// (from neko-hoa/) turns each one into design/artboards/<file>.html. All people, homes and
// communities are invented.

export default kit => {
  const { alert, button, card, choices, denied, dialog, empty, esc, facts, field, form, header, importPick,
    importReview, link, list, loadError, loading, muted, noMatch, pill, settings } = kit;

  const MANAGER = 'Community Manager';
  const brand = '<div class="shell__logo"><span class="logo-mark"></span><span class="hand" style="font-size:22px;font-weight:700">NekoHOA</span></div>';
  const primary = (label, name) => button(label, { kind: 'primary', name });
  /** The four states of a page that loads data. Pass `none` when the page can be empty. */
  const loads = (noun, none) => [
    ['loading', 'Loading', loading(noun)],
    ['error', "Couldn't load", loadError(noun)],
    ...(none ? [['empty', 'Nothing yet', none]] : []),
    ['denied', 'Not allowed', denied()],
  ];

  // ── M09 notification settings ──────────────────────────────────────────────
  const toggles = (legend, items) => card(legend, `<div class="dlg-form">${choices(`Email me about`, items, { type: 'checkbox' })}</div>`);

  /** Only a Company Administrator may change the status (030 FR-010). */
  const setupSteps = (canActivate = true) => `<ol class="ab-history ab-steps">
      <li><b>Appoint a manager</b> ${pill('Done', 'ok')}<span class="muted">Lena Brandt, since Dec 29, 2026</span></li>
      <li><b>Add homes</b> ${pill('Done', 'ok')}<span class="muted">88 homes</span></li>
      <li><b>Invite owners</b> ${pill('Next', 'rose')}<p>9 homes have an owner email and no invitation. Invitations are sent when the community is marked Active.</p>${primary('Invite owners')}</li>
      <li><b>Set dues and late fees</b> ${pill('To do')}<p>Dues are charged on each home's due day once the community is Active.</p>${button('Set dues and late fees')}</li>
      <li><b>Mark the community Active</b> ${pill('To do')}<p>Residents can sign in after this.</p>${canActivate ? button('Mark Active') : '<p class="muted">A Company Administrator must mark it Active.</p>'}</li></ol>`;

  return [
    // M03: drawn in specs/038-properties-and-owners/design/screens.mjs

    // M04: drawn in specs/039-assessments-and-charges/design/screens.mjs

    // M06: drawn in specs/040-community-publishing/design/screens.mjs

    // M07: drawn in specs/041-violations-management/design/screens.mjs
    // M08
    () => ({ file: 'forgot-password', title: 'Forgot your password', area: 'public', role: 'Anyone, signed out',
      main: `<div class="card">${brand}<h1 class="page-title">Forgot your password?</h1><p>Enter the email you sign in with. We'll send you a link to choose a new password.</p>${form({ submit: 'Send the link', cancel: '', fields: [field('Email', { type: 'email', value: 'maya@example.com', wide: true })] })}<p>${link('Back to sign in')}</p></div>`,
      states: [['sent', 'Sent (the same answer for every email)', `${alert('If maya@example.com has an account, a link is on its way. It works for 1 hour.', 'success')}<p>No email? Check your spam folder, or ${link('try again')}.</p>`],
        ['invalid', 'Something to fix', form({ submit: 'Send the link', cancel: '', errors: ['Enter a valid email address.'], fields: [field('Email', { type: 'email', value: 'maya@', wide: true, error: 'Enter a valid email address.' })] })],
        ['refused', 'Too many requests', alert('Too many requests. Wait a few minutes, then try again.')]] }),
    () => ({ file: 'reset-password', title: 'Choose a new password', area: 'public', role: 'Anyone with a link that works',
      main: `<div class="card">${brand}<h1 class="page-title">Choose a new password</h1>${form({ submit: 'Save new password', cancel: '', fields: [field('New password', { type: 'password', wide: true, help: 'At least 8 characters, with an uppercase letter, a lowercase letter, a number and a symbol.' }), field('New password again', { type: 'password', wide: true })] })}<p class="muted">You'll need to sign in again on every device.</p></div>`,
      states: [['saved', 'Saved', `${alert('Your password was changed.', 'success')}${primary('Sign in')}`],
        ['invalid', 'Something to fix', form({ submit: 'Save new password', cancel: '', errors: ["The passwords don't match."], fields: [field('New password again', { type: 'password', wide: true, error: "The passwords don't match." })] })],
        ['refused', "The link doesn't work", `<h3 class="section-title">This link doesn't work any more</h3><p>It was already used, or it is more than 1 hour old.</p>${primary('Send me a new link')}`]] }),
    () => ({ file: 'change-password', title: 'Change your password', area: 'resident', nav: '', role: 'Everyone who is signed in',
      main: `${header('Password', { intro: 'You sign in as maya@example.com.' })}${card('Change your password', form({ submit: 'Change password', cancel: '', fields: [field('Current password', { type: 'password', wide: true }), field('New password', { type: 'password', wide: true, help: 'At least 8 characters, with an uppercase letter, a lowercase letter, a number and a symbol.' }), field('New password again', { type: 'password', wide: true })] }) + muted("You'll stay signed in here and be signed out everywhere else."))}`,
      states: [['saved', 'Saved', alert('Your password was changed. Other devices were signed out.', 'success')],
        ['invalid', 'Something to fix', form({ submit: 'Change password', cancel: '', errors: ["That isn't your current password."], fields: [field('Current password', { type: 'password', wide: true, error: "That isn't your current password." })] })]] }),

    // M09
    () => ({ file: 'notification-settings', title: 'Notification settings', area: 'resident', nav: '', role: 'Everyone who is signed in; each person sees the groups for their roles',
      main: `${header('Notification settings', { intro: 'Emails go to maya@example.com. Changes save as you make them.' })}
        ${toggles('Your home', [['Payment receipts and failed payments', true], ['Announcements', true], ['New events', false]])}
        ${card('Always on', '<p>You always get emails about violations at your home and decisions on your architectural requests, because they need you to act or are official notices.</p>')}
        ${toggles('Willow Bend board', [['New applications to vote on', true], ['Review period ended without a decision', true], ['Owner replied to a question', false]])}
        ${card('Text messages', `<p>Payment alerts can also be sent by text.</p>${form({ submit: 'Turn on texts', cancel: '', fields: [field('Mobile number', { type: 'tel', help: 'I agree to receive SMS payment alerts from NekoHOA. Msg & data rates may apply. Reply STOP to opt out.' })] })}`)}`,
      states: [['saved', 'Saved', '<p role="status">✓ Announcements turned off. You won’t get the next one.</p>'], ['refused', "Couldn't save", alert("Couldn't save. New events is still off. Try again.")], ...loads('your settings')] }),

    // M10: drawn in specs/044-board-overview/design/screens.mjs

    // M11
    () => ({ file: 'portfolio', title: 'Portfolio', area: 'company', nav: 'Portfolio', role: 'Company Administrator',
      main: `${header('Portfolio', { intro: 'Every community your company manages.' })}${list({ title: 'Communities', noun: 'communities', search: 'Community or legal name', total: 3, actions: [primary('Add community')],
        filters: [['All', 3, true], ['Onboarding', 1], ['Active', 2], ['Archived', 0]],
        columns: [{ label: 'Community', sort: 'ascending' }, { label: 'Status', sort: 'none' }, { label: 'Manager' }, { label: 'Homes', num: true }, { label: 'Next step' }],
        rows: [[link('Cedar Point'), pill('Onboarding'), 'Lena Brandt', '88', link('Invite owners', 'Invite owners of Cedar Point')], [link('Harbor Row'), pill('Active', 'ok'), pill('No manager', 'warn'), '40', link('Appoint a manager', 'Appoint a manager for Harbor Row')], [link('Willow Bend'), pill('Active', 'ok'), 'Rosa Valdez', '142', '–']] })}`,
      states: [...loads('communities', empty('Your company has no communities yet.', '', [primary('Add community')])), ['no-match', 'Nothing matches', noMatch('communities')]] }),
    () => ({ file: 'community-setup', title: 'A community being set up', area: 'company', nav: 'Portfolio', role: 'Company Administrator; Community Manager, without the "Mark Active" button',
      main: settings('Profile', card('Set up Cedar Point', setupSteps()) + card('Profile', facts([['Legal name', 'Cedar Point Homeowners Association, Inc.'], ['County', 'Wake'], ['Formation date', 'Jun 3, 2004'], ['Managed since', 'Dec 29, 2026']])), { title: 'Cedar Point', status: 'Onboarding', crumbs: ['Portfolio', 'Cedar Point'] }),
      states: [['manager', 'As a Community Manager', card('Set up Cedar Point', setupSteps(false))],
        ['confirm', 'Mark it Active', dialog({ title: 'Mark Cedar Point Active?', confirm: 'Mark Active', happens: ['9 scheduled invitations are sent now.', 'Dues are charged from January 1, 2027.'], unchanged: ['You can still change homes, dues and people.'] })],
        ['refused', "It isn't ready", dialog({ title: 'Mark Cedar Point Active?', refusal: "Cedar Point can't be marked Active yet. It needs a Community Manager with no end date." })],
        ...loads('this community')] }),
  ];
};
