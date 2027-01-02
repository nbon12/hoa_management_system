// 030: the company area, Community settings, invitations and sign-in.
// `npm run artboards -- ../specs/030-company-administration/design` (from neko-hoa/) writes one file
// per screen to design/artboards/. All people, homes and communities are invented.

export default kit => {
  const { alert, button, card, choices, denied, dialog, empty, esc, facts, field, form, header, link, list, loadError,
    loading, muted, noMatch, pill, settings } = kit;

  const ADMIN = 'Company Administrator';
  const BOTH = 'Company Administrator; Community Manager of this community';
  const primary = (label, name) => button(label, { kind: 'primary', name });
  const small = text => `<br><span class="muted">${esc(text)}</span>`;
  const row = (...buttons) => `<div class="edit-form__actions">${buttons.join('')}</div>`;
  const noAccess = () => denied('If you think you should, ask a Company Administrator.');
  const loads = noun => [['loading', 'Loading', loading(noun)], ['error', "Couldn't load", loadError(noun)], ['denied', 'Not allowed', noAccess()]];
  const readOnly = name => alert(`${name} is archived. Your company no longer manages it, and everything here is read-only. Nothing has been deleted.`, 'info');
  const crumbs = name => ['Portfolio', name];

  // ── a community being set up ────────────────────────────────────────────────
  const DONE = pill('Done', 'ok');
  const step = (title, state, detail, action = '') => `<li><b>${title}</b> ${state === 'done' ? DONE : state === 'next' ? pill('Next', 'rose') : pill('To do')}<p class="muted">${detail}</p>${action}</li>`;
  const steps = items => `<ol class="ab-history ab-steps">${items.join('')}</ol>`;
  const setUp = (name, items, intro = 'Residents see nothing until the community is Active.') => card(`Set up ${name}`, muted(intro) + steps(items));
  const halfway = (admin = true) => setUp('Cedar Point', [
    step('Appoint a manager', 'done', 'It has a Community Manager with no end date.'),
    step('Add homes', 'done', '88 homes.'),
    step('Invite residents', 'next', '9 owners have an email address and no invitation. Invitations are sent when the community is marked Active.', primary('Invite owners')),
    step('Check dues and late fees', 'done', '88 homes are charged $16,280.00 a month in total, from their first due day after the community is Active.', link('Dues and late fees')),
    step('Mark it Active', 'todo', admin ? 'Residents can sign in, and invitations are sent.' : 'A Company Administrator does this. They were emailed when the community was added.', admin ? button('Mark Active', { name: 'Mark Active, Cedar Point' }) : ''),
  ]);
  const justAdded = setUp('Cedar Point', [
    step('Appoint a manager', 'next', 'It needs a Community Manager with no end date before it can be marked Active.', primary('Appoint a manager')),
    step('Add homes', 'todo', 'Import them from a spreadsheet, or add them one at a time.', button('Add homes')),
    step('Invite residents', 'todo', 'Add homes first.'),
    step('Check dues and late fees', 'todo', "Each home's dues are set when you add it."),
    step('Mark it Active', 'todo', 'It needs a Community Manager with no end date first.', button('Mark Active', { disabled: true })),
  ]);

  // ── profile ─────────────────────────────────────────────────────────────────
  const profileFields = (over = {}) => `<div class="edit-form"><div class="edit-form__grid">
      ${field('Legal name', { value: 'Willow Bend Homeowners Association, Inc.', ...over.legal })}
      ${field('Community name', { value: 'Willow Bend', help: 'No other community of your company can have this name.', ...over.name })}
      ${field('County', { value: 'Wake', ...over.county })}
      ${field('Formation date', { type: 'date', value: '1998-06-09' })}
      ${field('Management start date', { type: 'date', value: '2016-07-01' })}
      ${field('Description', { type: 'textarea', optional: true, wide: true, help: '0 of 2,000 characters' })}</div></div>`;
  const place = (admin, status = 'Active', sentence = 'Residents can use their homes.') => card('Status and parent', facts([
    ['Status', `${pill(status, status === 'Active' ? 'ok' : '')} ${esc(sentence)}`],
    ['Parent association', `None ${admin ? button('Change parent') : ''}`],
    ...(admin ? [['Sub-associations', 'Harbor Row, Active']] : [])]) + (admin ? '' : muted('Only a Company Administrator can change these.')));

  // ── people ──────────────────────────────────────────────────────────────────
  const people = (title, noun, rows, action, state = null) => list({ title, noun, actions: action ? [action] : [], state,
    columns: [{ label: 'Name' }, { label: 'Role' }, { label: 'Term' }, { label: 'Actions' }], rows });
  const more = name => button('Actions', { name: `Actions for ${name}` });
  const managers = rows => `<div>${muted('A community needs at least one Community Manager with no end date.')}</div>` + list({ title: 'Managers', noun: 'managers', actions: [button('Appoint a manager')],
    columns: [{ label: 'Name' }, { label: 'Term' }, { label: 'Actions' }], rows });
  const invitations = list({ title: 'Invitations', noun: 'invitations', columns: [{ label: 'Email' }, { label: 'Role' }, { label: 'Sent' }, { label: 'Status' }, { label: 'Actions' }],
    rows: [['lee@example.com', 'Board Member', `Jan 1, 2027${small('by Rosa Valdez')}`, `${pill('Pending')}${small('until Jan 4, 2027, 10:30 AM EST')}`, `${button('Resend', { name: 'Resend invitation to lee@example.com' })} ${button('Revoke', { name: 'Revoke invitation to lee@example.com' })}`]] });
  const team = managers([['Rosa Valdez', 'No end date', more('Rosa Valdez')], ['Lena Brandt', `Ends Mar 31, 2027`, more('Lena Brandt')]])
    + people('Board members and accountants', 'board members and accountants', [['Maya Okafor', 'Board Member', 'Ends Dec 31, 2027', more('Maya Okafor')], ['Sam Ortiz', 'Accountant', 'No end date', more('Sam Ortiz')], ['Dana Fox', 'Board Member', `${pill('Ended')} Jun 30, 2026`, '<span class="muted">No actions</span>']], button('Appoint a board member or accountant'))
    + invitations;

  // ── residents ───────────────────────────────────────────────────────────────
  const residents = (over = {}) => list({ title: 'Homes and their residents', noun: 'residents', search: 'Address, name or email', total: 142, actions: [primary('Invite a resident')],
    filters: [['All', 142, true], ['No resident', 7], ['Invitation pending', 2], ['Invitation expired', 1]],
    columns: [{ label: 'Home' }, { label: 'Residents' }, { label: 'Invitations' }],
    rows: [[link('12 Lantern Way'), 'Maya Okafor, Ben Okafor', 'None'], [link('14 Lantern Way'), pill('No resident', 'warn'), pill('1 expired', 'warn')], [link('16 Lantern Way'), 'Priya Shah', pill('1 pending')], [link('18 Lantern Way'), 'Jane Alvarez', 'None']], ...over });
  const person = (name, lines, actions) => `<li><b>${esc(name)}</b>${lines.map(l => `<p class="muted">${esc(l)}</p>`).join('')}${actions}</li>`;
  const drawer = `<div class="ab-dialog"><div class="page-header"><h2 class="section-title">16 Lantern Way</h2><div class="page-header__actions">${button('Close')}</div></div>
      <h3 class="section-title">Residents</h3><ol class="ab-history">${person('Priya Shah', ['priya@example.com', 'Resident since Mar 2, 2024'], button('Remove', { name: 'Remove Priya Shah from 16 Lantern Way' }))}</ol>
      <h3 class="section-title">Invitations</h3><ol class="ab-history">${person('arun@example.com', ['Pending until Jan 4, 2027, 10:30 AM EST', 'Sent by Rosa Valdez, Jan 1, 2027, 10:30 AM EST'], `${button('Resend', { name: 'Resend invitation to arun@example.com' })} ${button('Revoke', { name: 'Revoke invitation to arun@example.com' })}`)}</ol>
      ${row(primary('Invite a resident'))}</div>`;

  // ── architectural rules ─────────────────────────────────────────────────────
  const STATEMENT = '“This is a formal disapproval of the plans as submitted under the community’s governing documents. You may revise and resubmit.”';
  const rules = (own = false) => facts([
    ['Review period', own ? `45 days ${pill('Differs from defaults')}${small('Company default: 30 days')}` : '30 days'], ['Reminder to the board', '7 days before the due date'],
    ['After the review period ends without a decision', 'No automatic action'], ['How a decision is reached', 'Majority of board members'], ['Time zone', 'Eastern Time (New York)'],
    ['Statement in every denial email', esc(STATEMENT)]]);
  const rulesForm = (submit, over = {}) => form({ submit, ...over, fields: [
    field('Review period (days)', { type: 'number', value: '30', help: '1 to 365 days.', ...over.period }), field('Reminder to the board (days before the due date)', { type: 'number', value: '7', help: '0 to 30 days. 0 turns it off.' }),
    choices('After the review period ends without a decision', [['No automatic action', true, 'The application is marked overdue.'], ['Approved automatically', false], ['Denied automatically', false]]),
    choices('How a decision is reached', [['Majority of board members', true], ['Majority of the votes cast', false]]),
    field('Time zone', { type: 'select', value: 'Eastern Time (New York)', options: ['Eastern Time (New York)', 'Central Time (Chicago)'] }),
    field('Statement in every denial email', { type: 'textarea', wide: true, value: STATEMENT.slice(1, -1), help: 'Up to 1,000 characters.' })] });

  // ── add a community ─────────────────────────────────────────────────────────
  const addForm = (over = {}) => form({ submit: 'Add community', ...over, fields: [
    field('Legal name', { value: over.legal ?? '', error: over.legalError }), field('Community name', { value: over.name ?? '', help: 'The name people see in the app.', error: over.nameError }),
    field('County', { value: over.county ?? '' }), field('Parent association', { optional: true, placeholder: 'None', help: 'For a community that is part of a larger association.' }),
    field('Formation date', { type: 'date', value: over.formed ?? '', error: over.formedError }), field('Management start date', { type: 'date', value: over.managed ?? '', help: 'The day your company starts managing it.' }),
    field('Description', { type: 'textarea', optional: true, wide: true, help: 'Up to 2,000 characters.' })] });

  // ── signed out ──────────────────────────────────────────────────────────────
  const auth = (title, body) => `<div class="card"><div style="display:flex;align-items:center;gap:8px"><span class="logo-mark"></span><span class="hand" style="font-size:22px;font-weight:700">NekoHOA</span></div><h1 class="page-title">${esc(title)}</h1>${body}</div>`;
  const authState = (title, body) => `<div class="card" style="max-width:420px;display:grid;gap:14px;padding:24px"><p class="page-title">${esc(title)}</p>${body}</div>`;
  const offer = (what, rows) => `<div class="card card--lav"><p class="section-title">${esc(what)}</p>${facts(rows)}</div>`;
  const managerOffer = offer('Harbor Row', [["You're invited as", 'Community Manager'], ['Sent by', 'Robin Hale'], ['For', 'pat@example.com'], ['Expires', 'Jan 4, 2027, 10:30 AM EST']]);
  const password = field('Password', { type: 'password', help: 'At least 8 characters, with an uppercase letter, a lowercase letter, a number and a symbol.' });
  const column = (...fields) => `<div class="edit-form">${fields.join('')}</div>`;

  const mail = (subject, paragraphs) => card(subject, paragraphs.map(p => `<p>${p}</p>`).join(''));

  return [
    () => ({ file: 'portfolio', title: 'Portfolio', area: 'company', initials: 'RH', nav: 'Portfolio', role: ADMIN,
      main: `${header('Portfolio', { intro: 'Every community your company manages, including archived ones.' })}${list({ title: 'Communities', noun: 'communities', search: 'Community or legal name', total: 4, actions: [primary('Add community')],
        filters: [['All', 4, true], ['Onboarding', 1], ['Active', 2], ['Archived', 1], ['No manager', 1]],
        columns: [{ label: 'Community', sort: 'ascending' }, { label: 'Status', sort: 'none' }, { label: 'Parent', sort: 'none' }, { label: 'Managers' }, { label: 'Homes', num: true }, { label: 'Architectural review' }, { label: 'Next step' }],
        rows: [
          [link('Cedar Point') + small('Cedar Point Homeowners Association, Inc.'), pill('Onboarding'), 'None', 'Lena Brandt', '88', 'Company defaults', link('Invite residents', 'Invite residents of Cedar Point')],
          [link('Harbor Row') + small('Harbor Row Association, Inc.'), pill('Active', 'ok'), 'Willow Bend', `${pill('No manager', 'warn')}${small('pat@example.com, invitation pending')}`, '40', 'Company defaults', link('Appoint a manager', 'Appoint a manager for Harbor Row')],
          [link('Old Mill Commons') + small('Old Mill Commons Association, Inc.'), pill('Archived'), 'None', 'Morgan Ellis', '61', 'Company defaults', 'None'],
          [link('Willow Bend') + small('Willow Bend Homeowners Association, Inc.'), pill('Active', 'ok'), 'None', 'Rosa Valdez, Lena Brandt', '142', pill('Differs from defaults'), 'None']] })}`,
      states: [['loading', 'Loading', loading('communities')], ['error', "Couldn't load", loadError('communities')], ['empty', 'Nothing yet', empty('Your company has no communities yet.', 'Add the first one to start setting it up.', [primary('Add community')])],
        ['no-match', 'Nothing matches', noMatch('communities')], ['denied', 'Not allowed', noAccess()]] }),

    () => ({ file: 'add-community', title: 'Add community', area: 'company', initials: 'RH', nav: 'Add community', role: 'Company Administrator; Community Manager, in board mode',
      main: header('Add community', { crumbs: ['Portfolio', 'Add community'], intro: 'It starts as Onboarding: residents see nothing until it is marked Active. Next, you appoint its manager and add its homes.' }) + addForm(),
      states: [['manager', 'As a Community Manager', alert("You'll be its Community Manager. We'll email the Company Administrators, because one of them has to mark it Active.", 'info')],
        ['invalid', 'Not filled in', addForm({ name: 'Cedar Point', county: 'Wake', managed: '2026-12-29', errors: ['Enter the legal name.', 'Enter the formation date.'], legalError: 'Enter the legal name.', formedError: 'Enter the formation date.' })],
        ['refused', 'The name is taken', addForm({ legal: 'Willow Bend Townhomes, Inc.', name: 'Willow Bend', county: 'Wake', formed: '2004-06-03', managed: '2026-12-29', errors: ['Another community is already called Willow Bend.'], nameError: 'Another community is already called Willow Bend.' })],
        ['saving', 'Saving', row(button('Saving…', { kind: 'primary', disabled: true }))], ['denied', 'Not allowed', noAccess()]] }),

    () => ({ file: 'community-setup', title: 'A community being set up', area: 'company', initials: 'RH', nav: 'Portfolio', role: 'Company Administrator; Community Manager, without "Mark Active"',
      main: settings('Profile', halfway() + card('Details', muted('Changes save when you leave a field.') + profileFields({ legal: { value: 'Cedar Point Homeowners Association, Inc.' }, name: { value: 'Cedar Point' } })), { title: 'Cedar Point', status: 'Onboarding', crumbs: crumbs('Cedar Point'), actions: [button('Documents'), button('Archive')] }),
      states: [['just-added', 'Just added', justAdded], ['manager', 'As a Community Manager', halfway(false)],
        ['confirm', 'Mark it Active', dialog({ title: 'Mark Cedar Point Active?', confirm: 'Mark community Active', happens: ['Residents can sign in and use their homes.', '9 scheduled resident invitations are sent now.', "88 homes are charged dues from each one's next due day."], unchanged: ['You can still change homes, dues and people.'] })],
        ['invite', 'Invite the owners', dialog({ title: 'Invite 9 owners of Cedar Point?', confirm: 'Invite 9 owners', happens: ['9 invitations are saved. They are emailed when Cedar Point is marked Active.'], unchanged: ['Owners without an email address are not invited.'] })],
        ['refused', "It isn't ready", dialog({ title: 'Mark Cedar Point Active?', refusal: "Cedar Point can't be marked Active yet. It needs a Community Manager with no end date.", body: link('Appoint a manager') })],
        ...loads('this community')] }),

    () => ({ file: 'community-profile', title: 'Community settings: Profile', area: 'company', initials: 'RH', nav: 'Portfolio', role: BOTH,
      main: settings('Profile', card('Details', muted('Changes save when you leave a field.') + profileFields()) + place(true), { crumbs: crumbs('Willow Bend'), actions: [button('Documents'), button('Archive')] }),
      states: [['manager', 'As a Community Manager', place(false)],
        ['saved', 'Saved', '<p role="status">✓ Saved. County is now Wake.</p>'],
        ['missing', 'Something is missing', alert('1 required field is empty: County. It was added before the county was asked for. Add it when you have it.', 'info') + field('County')],
        ['invalid', 'Not saved', field('Community name', { value: 'W', error: 'Community name must be 2 to 80 characters.' })],
        ['change-parent', 'Change parent', dialog({ title: "Change Willow Bend's parent association", confirm: 'Change parent', body: field('Parent association', { value: 'None', help: "A parent doesn't give anyone access to this community." }) })],
        ['archive', 'Archive', dialog({ title: 'Archive Willow Bend?', confirm: 'Archive community', danger: true, happens: ['Your company stops managing it. Everything becomes read-only.', '3 autopay schedules are cancelled.', '186 residents are emailed once. They can still read their payment history.', '3 invitations are revoked.', '4 people keep their roles, but the roles give no access: Rosa Valdez, Lena Brandt, Maya Okafor and Sam Ortiz.'], unchanged: ['Nothing is deleted.', 'Refunds, bank returns and disputes still go through.', "You can restore it later. Autopay and revoked invitations don't come back."] })],
        ['archive-refused', "It can't be archived yet", dialog({ title: 'Archive Willow Bend?', refusal: "Willow Bend can't be archived yet. It has 2 open architectural applications and 1 open violation." })],
        ['archived', 'Archived', readOnly('Willow Bend') + card('Details', facts([['Legal name', 'Willow Bend Homeowners Association, Inc.'], ['Community name', 'Willow Bend'], ['County', 'Wake'], ['Formation date', 'Jun 9, 1998'], ['Management start date', 'Jul 1, 2016'], ['Description', 'None']])) + row(primary('Restore', 'Restore Willow Bend'))],
        ['restore', 'Restore', dialog({ title: 'Restore Willow Bend?', confirm: 'Restore community', happens: ['It is Active again, because it has a Community Manager with no end date.', 'These people get access again: Rosa Valdez and Lena Brandt (Community Managers), Maya Okafor (Board Member) and Sam Ortiz (Accountant).'], unchanged: ['Autopay stays off until each resident turns it on again.', 'Revoked invitations stay revoked.'], note: ['To keep someone out, end their role in Managers and memberships first.'] })],
        ...loads('this community')] }),

    () => ({ file: 'managers-and-memberships', title: 'Community settings: Managers and memberships', area: 'company', initials: 'RH', nav: 'Portfolio', role: BOTH,
      main: settings('Managers and memberships', team, { crumbs: crumbs('Willow Bend'), actions: [button('Documents'), button('Archive')] }),
      states: [['empty', 'No manager yet', empty('Cedar Point has no Community Manager yet.', "It can't be marked Active until it has one with no end date.", [primary('Appoint a manager')])],
        ['appoint', 'Appoint someone', dialog({ title: 'Appoint a Community Manager', confirm: 'Appoint', body: choices('Who is it?', [['Someone already in Willow Bend', true, 'They have a role or a home here. It takes effect now.'], ['Someone else, by email', false, 'They get an invitation that works for 72 hours.']]) + field('Person', { placeholder: 'Search by name' }) + field('End date', { type: 'date', optional: true, help: 'Leave it empty for no end date.' }) })],
        ['actions', 'What "Actions" offers', `<div class="ab-dialog">${row(button('Change end date'), button('End membership'), button('Make Board Member'))}</div>`],
        ['end', 'End a membership', dialog({ title: "End Maya Okafor's Board Member membership?", confirm: 'End membership', danger: true, happens: ['They lose the Board Member role in Willow Bend now.'], unchanged: ['They keep their account, their home and their other roles.'] })],
        ['last-manager', 'The last manager', dialog({ title: 'Replace Rosa Valdez as Community Manager?', confirm: 'Replace manager', happens: ['Willow Bend needs a Community Manager with no end date, so choose who takes over.', 'The person you choose becomes Community Manager now.', 'Rosa Valdez stops being Community Manager now.'], unchanged: ['Rosa Valdez keeps their account, home and other roles.'], body: field('New Community Manager', { placeholder: 'Search by name', help: 'To choose someone who has no role or home here, invite them first.' }) })],
        ['revoke', 'Revoke an invitation', dialog({ title: 'Revoke the invitation to lee@example.com?', confirm: 'Revoke invitation', danger: true, happens: ['The link in their email stops working.'], unchanged: ['You can invite them again.'] })],
        ['archived', 'Archived', readOnly('Willow Bend') + list({ title: 'Managers', noun: 'managers', columns: [{ label: 'Name' }, { label: 'Term' }, { label: 'Actions' }], rows: [['Rosa Valdez', 'No end date', button('End membership', { name: "End membership, Rosa Valdez, Community Manager" })]] })],
        ...loads('managers')] }),

    () => ({ file: 'residents', title: 'Community settings: Residents', area: 'company', initials: 'RH', nav: 'Portfolio', role: BOTH,
      main: settings('Residents', `${muted('Who can sign in for each home. Choose a home to invite or remove someone.')}${residents()}`, { crumbs: crumbs('Willow Bend'), actions: [button('Documents'), button('Archive')] }),
      states: [['drawer', 'A home is open', drawer],
        ['onboarding', 'During set-up', alert('Cedar Point is being set up. Invitations are saved as Scheduled and sent when it is marked Active.', 'info')],
        ['invite', 'Invite a resident', dialog({ title: 'Invite a resident', confirm: 'Send invitation', body: field('Home', { value: '16 Lantern Way' }) + field('Email', { type: 'email', help: 'They get a link that works for 72 hours.' }) })],
        ['remove', 'Remove a resident', dialog({ title: 'Remove Priya Shah from 16 Lantern Way?', confirm: 'Remove resident', danger: true, happens: ['They lose access to this home now, and we email them.', 'The autopay they set up for it is cancelled.'], unchanged: ["The home's owner, balance and history.", 'Their account and their other homes.'] })],
        ['empty', 'No homes yet', empty('Cedar Point has no homes yet.', 'Add its homes first, then invite the people who live there.', [primary('Add homes')])],
        ['no-match', 'Nothing matches', noMatch('residents')],
        ['archived', 'Archived', readOnly('Willow Bend')], ...loads('residents')] }),

    () => ({ file: 'architectural-review', title: 'Community settings: Architectural review', area: 'company', initials: 'RH', nav: 'Portfolio', role: BOTH,
      main: settings('Architectural review', `${muted('Set these to match your governing documents. Changes apply to applications received from now on.')}${card('Review rules', `${rules(true)}${row(button('Edit architectural review'), button('Reset architectural review to company defaults'))}<p>${link('See the company defaults')}</p>`)}`, { crumbs: crumbs('Willow Bend'), actions: [button('Documents'), button('Archive')] }),
      states: [['edit', 'Edit', card('Review rules', rulesForm('Save architectural review', { period: { value: '45', help: '1 to 365 days. Company default: 30.' } }))],
        ['invalid', 'Not valid', rulesForm('Save architectural review', { errors: ['Review period must be 1 to 365 days.'], period: { value: '0', error: 'Review period must be 1 to 365 days.' } })],
        ['reset', 'Reset', dialog({ title: "Reset Willow Bend's architectural review to the company defaults?", confirm: 'Reset architectural review', happens: ['Review period: 45 days becomes 30 days.'], unchanged: ['Applications already received keep their rules.', 'Application numbers carry on as before.'] })],
        ['matches', 'Nothing to reset', muted('These settings already match the company defaults.')],
        ['archived', 'Archived', readOnly('Willow Bend')], ...loads('the architectural review settings')] }),

    () => ({ file: 'company-defaults', title: 'Company defaults', area: 'company', initials: 'RH', nav: 'Company defaults', role: 'Company Administrator; Community Manager, to read only',
      main: header('Company defaults', { intro: 'New communities start with these rules. Communities you already have keep their own, and so do applications already received.' }) + card('Architectural review', rules() + row(button('Edit company defaults'))),
      states: [['edit', 'Edit', card('Architectural review', rulesForm('Save company defaults'))],
        ['confirm', 'Before saving', dialog({ title: 'Save the company defaults?', confirm: 'Save company defaults', happens: ['Review period: 30 days becomes 45 days.', 'Communities added from now on start with this.'], unchanged: ['Communities you already have keep their own rules.', 'Applications already received keep their rules.'] })],
        ['look-only', 'As a Community Manager', card('Architectural review', muted('Only a Company Administrator can change these.') + rules())],
        ...loads('the company defaults')] }),

    () => ({ file: 'company-administrators', title: 'Company administrators', area: 'company', initials: 'RH', nav: 'Company administrators', role: ADMIN,
      main: header('Company administrators', { intro: "They add communities, appoint managers and set the company defaults. The role gives no vote in any community, and doesn't show applications or what a home owes. Your company always needs at least one." })
        + list({ title: 'Administrators', noun: 'administrators', actions: [primary('Invite an administrator')], columns: [{ label: 'Name' }, { label: 'Email' }, { label: 'Since' }, { label: 'Actions' }],
          rows: [['Robin Hale (you)', 'robin@example.com', `Oct 1, 2026${small('when the company was set up')}`, button('Revoke role', { name: 'Revoke role, you' })], ['Casey Novak', 'casey@example.com', `Oct 2, 2026${small('by Robin Hale')}`, button('Revoke role', { name: 'Revoke role, Casey Novak' })]] })
        + list({ title: 'Invitations', noun: 'invitations', columns: [{ label: 'Email' }, { label: 'Sent' }, { label: 'Status' }, { label: 'Actions' }],
          rows: [['ops@example.com', `Jan 1, 2027${small('by Robin Hale')}`, `${pill('Pending')}${small('until Jan 4, 2027, 10:30 AM EST')}`, `${button('Resend', { name: 'Resend invitation to ops@example.com' })} ${button('Revoke', { name: 'Revoke invitation to ops@example.com' })}`]] }),
      states: [['last', 'The only administrator', muted("You are the only administrator, so your role can't be revoked. Invite another one first.")],
        ['invite', 'Invite', dialog({ title: 'Invite a Company Administrator', confirm: 'Send invitation', body: field('Email', { type: 'email', help: 'They get a link that works for 72 hours.' }) })],
        ['confirm', 'Revoke', dialog({ title: "Revoke Casey Novak's Company Administrator role?", confirm: 'Revoke role', danger: true, happens: ["They can't open the company area any more.", 'Invitations they sent that only an administrator can send are revoked.'], unchanged: ['They keep their account and their roles in communities.'] })],
        ['none', 'No invitations', empty('No open invitations.')], ...loads('administrators')] }),

    () => ({ file: 'invitation', title: 'An invitation', area: 'public', role: 'Anyone with the link from an invitation email',
      main: auth("You're invited", `${managerOffer}${button('Create an account', { kind: 'primary' })}${button('Sign in to accept')}`),
      states: [['resident', 'To a home', authState("You're invited", offer('16 Lantern Way', [['Community', 'Willow Bend'], ["You're invited as", 'Resident of this home'], ['Sent by', 'Rosa Valdez'], ['For', 'arun@example.com'], ['Expires', 'Jan 4, 2027, 10:30 AM EST']]) + button('Create an account', { kind: 'primary' }) + button('Sign in to accept'))],
        ['create', 'Create an account', authState('Create your account', muted('Community Manager of Harbor Row, for pat@example.com. Creating the account accepts the invitation.') + column(field('First name'), field('Last name'), password) + button('Create account and accept', { kind: 'primary' }) + link('Already have an account? Sign in to accept'))],
        ['sign-in', 'Sign in', authState('Sign in to accept', muted('Use the account for pat@example.com.') + column(field('Email', { type: 'email', value: 'pat@example.com' }), field('Password', { type: 'password' })) + button('Sign in', { kind: 'primary' }) + link('Forgot password'))],
        ['confirm', 'Accept', authState('Accept this invitation?', "<p>You're signed in as pat@example.com.</p>" + managerOffer + button('Accept invitation', { kind: 'primary' }) + button('Not now'))],
        ['expired', 'Too late', authState('This invitation has expired', '<p>Ask the person who sent it to send a new one.</p>' + link('Go to sign in'))],
        ['invalid', 'Not valid', authState("This invitation link isn't valid", '<p>It may have been used or replaced by a newer one. Look for a later email, or ask the person who sent it.</p>' + link('Go to sign in'))],
        ['mismatch', 'Wrong account', authState('This invitation is for another email address', '<p>Sign out and open the link again, then use the address the email was sent to.</p>' + button('Sign out', { kind: 'primary' }))],
        ['loading', 'Loading', loading('your invitation')], ['error', "Couldn't load", loadError('your invitation')]] }),

    () => ({ file: 'company-sign-in', title: 'Company sign-in', area: 'public', role: 'Company Administrators, before they sign in',
      main: auth('Company sign-in', `${muted('For Company Administrators. You can bookmark this page.')}${column(field('Email', { type: 'email' }), field('Password', { type: 'password' }))}${button('Sign in', { kind: 'primary' })}${link('Forgot password')}<p>Community Manager, board member or resident? ${link('Use the usual sign-in')}</p>`),
      states: [['refused', 'Wrong email or password', alert('The email or password is wrong.')], ['saving', 'Signing in', button('Signing in…', { kind: 'primary', disabled: true })],
        ['not-admin', "Signed in, but it isn't an administrator", alert("This account isn't a Company Administrator, so we opened your usual start page.", 'info')]] }),

    () => ({ file: 'no-home', title: 'Signed in without a home', area: 'public', role: 'Someone who is signed in and has no home and no role',
      main: auth('No home linked to this account', `<p>You're signed in as dana@example.com, but this account isn't linked to a home.</p><p>If you received an invitation, open the link in that email.</p><p>Otherwise, contact your community manager.</p>${button('Sign out')}`),
      states: [['not-live', "Their community isn't live", authState("Your community isn't live yet", "<p>Your management company is still setting up your community. You'll see your home here once it's live.</p><p>There's nothing you need to do now.</p>" + button('Sign out'))],
        ['removed', 'Just removed from a home', alert('You no longer have access to that home.', 'info')]] }),

    () => ({ file: 'emails', title: 'Emails about communities and roles', area: 'public', role: 'The person each email is sent to. The emails are plain text',
      main: auth('Cedar Point was added and is waiting to be marked Active', `<p>Lena Brandt added Cedar Point. It is in Onboarding and hidden from residents until a Company Administrator marks it Active.</p><p>Open its Community settings: ${link('Cedar Point, Community settings')}</p>`),
      states: [['archived', 'To each resident, when a community is archived', mail('Juniper Row no longer manages Willow Bend', ['Your home: 12 Lantern Way', 'Your payment history stays readable.', 'Autopay for 12 Lantern Way has ended.'])],
        ['removed', 'To a resident who was removed', mail('You were removed from 12 Lantern Way', ['You are no longer a resident of 12 Lantern Way in Willow Bend.', 'Autopay you set up for this home has ended.', 'Contact your community manager if this is a mistake.'])],
        ['autopay', 'To the other residents of that home', mail('Autopay for 12 Lantern Way has ended', ['Autopay for 12 Lantern Way has ended. You can set it up again from Payments if you want it.'])]] }),
  ];
};
