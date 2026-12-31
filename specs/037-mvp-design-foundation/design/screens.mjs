// 037: the MVP's screens. `npm run artboards -- ../specs/037-mvp-design-foundation/design`
// (from neko-hoa/) turns each one into design/artboards/<file>.html. All people, homes and
// communities are invented.

export default kit => {
  const { alert, button, card, choices, cols, denied, dialog, empty, esc, facts, field, form, header, history, importPick,
    importReview, link, list, loadError, loading, muted, noMatch, pill, plainTable, settings } = kit;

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

  // ── M03 homes and owners ───────────────────────────────────────────────────
  const homeCols = [{ label: 'Address', sort: 'ascending' }, { label: 'Owner', sort: 'none' }, { label: 'Monthly dues', num: true }, { label: 'Due day', num: true }, { label: 'Resident access' }, { label: 'Actions' }];
  const home = (address, owner, dues, day, access, kind) => [link(address), esc(owner), dues, day, pill(access, kind), button('Actions', { name: `Actions for ${address}` })];
  const homes = {
    title: 'Homes', noun: 'homes', search: 'Address, owner or email', columns: homeCols, total: 142,
    filters: [['All', 142, true], ['No resident', 9], ['Invited', 21], ['Retired', 3]],
    actions: [button('Import homes'), primary('Add a home')],
    rows: [
      home('12 Lantern Way', 'Maya Ortiz', '$185.00', '1', 'Has access', 'ok'),
      home('14 Lantern Way', 'Theo and Ana Lindqvist', '$185.00', '1', 'Invited'),
      home('16 Lantern Way', 'Priya Raman', '$185.00', '1', 'No resident', 'warn'),
      home('3 Harbor Court, Unit B', 'Juniper Holdings LLC', '$240.00', '15', 'Has access', 'ok'),
    ],
  };
  const homeFields = (bad = false) => [
    field('Street address', { value: bad ? '' : '18 Lantern Way', error: bad ? 'Enter the street address.' : '' }), field('Unit', { optional: true }),
    field('City', { value: 'Fairmont' }), field('State', { value: 'NC' }), field('ZIP code', { value: '27513' }),
    field('Owner', { value: 'Samuel Okafor', wide: true, help: 'A person, or a company such as Juniper Holdings LLC.' }), field('Second owner', { optional: true, wide: true }),
    field('Owner email', { type: 'email', optional: true, value: bad ? 'samuel@' : 'samuel@example.com', help: "Used to invite the owner. They aren't emailed until you invite them.", error: bad ? 'Enter a valid email address.' : '', wide: true }),
    field('Monthly dues', { value: '185.00', help: 'In dollars.' }),
    field('Due day', { type: 'number', value: '1', help: 'Day of the month, 1 to 28.' }),
  ];

  // ── M04 dues and charges ───────────────────────────────────────────────────
  const ledger = {
    title: 'Ledger', noun: 'entries', total: 6,
    columns: [{ label: 'Entry' }, { label: 'Date' }, { label: 'Entered by' }, { label: 'Amount', num: true }, { label: 'Balance', num: true }],
    rows: [
      ['Late fee', 'Dec 16, 2026', 'Automatic', '$25.00', '$235.00'],
      ['December dues', 'Dec 1, 2026', 'Automatic', '$185.00', '$210.00'],
      ['Lost gate key', 'Nov 16, 2026', 'Rosa Valdez', '$25.00', '$25.00'],
      ['Credit: pool closed', 'Nov 10, 2026', 'Rosa Valdez', '−$20.00', '$0.00'],
      ['Check 1042', 'Nov 9, 2026', 'Rosa Valdez', '−$165.00', '$20.00'],
      ['November dues', 'Nov 1, 2026', 'Automatic', '$185.00', '$185.00'],
    ],
  };

  // ── M06 announcements and events ───────────────────────────────────────────
  const posts = {
    title: 'Posts', noun: 'posts', search: 'Title', total: 4,
    filters: [['All', 4, true], ['Published', 2], ['Scheduled', 1], ['Drafts', 1]],
    actions: [button('Add an event'), primary('Write an announcement')],
    columns: [{ label: 'Title', sort: 'none' }, { label: 'Type' }, { label: 'Status' }, { label: 'Date', sort: 'descending' }, { label: 'Going', num: true }, { label: 'Actions' }],
    rows: [
      [`${link('Pool opens Saturday')} ${pill('Pinned', 'rose')}`, 'Announcement', pill('Published', 'ok'), 'Dec 28, 2026', '–', button('Actions', { name: 'Actions for Pool opens Saturday' })],
      [link('Annual meeting'), 'Event', pill('Published', 'ok'), 'Jan 14, 2027, 7:00 PM EST', '32', button('Actions', { name: 'Actions for Annual meeting' })],
      [link('Gate code change'), 'Announcement', pill('Scheduled'), 'Jan 2, 2027, 8:00 AM EST', '–', button('Actions', { name: 'Actions for Gate code change' })],
      [link('Landscaping schedule'), 'Announcement', pill('Draft', 'warn'), 'Edited Dec 20, 2026', '–', button('Actions', { name: 'Actions for Landscaping schedule' })],
    ],
  };
  const publishChoices = choices('When should residents see it?', [['Now', true], ['At a date and time', false, "Until then, residents can't see it."]]);

  const eventFields = () => [
    field('Title', { value: 'Annual meeting', wide: true }), field('Starts', { type: 'datetime-local', value: '2027-01-14T19:00', help: 'Eastern time.' }),
    field('Category', { type: 'select', value: 'Board', options: ['Board', 'Amenity', 'Social', 'Maintenance'], help: 'Residents can filter by it.' }), field('Place', { value: 'Clubhouse', wide: true }), field('Details', { type: 'textarea', optional: true, wide: true })];

  // ── M07 violations ─────────────────────────────────────────────────────────
  const violations = {
    title: 'Violations', noun: 'violations', search: 'Address, owner or rule', total: 4,
    filters: [['Open', 4, true], ['Overdue', 1], ['Closed', 7], ['All', 11]],
    actions: [primary('Record a violation')],
    columns: [{ label: 'Violation', sort: 'none' }, { label: 'Home', sort: 'none' }, { label: 'Status' }, { label: 'Fix by', sort: 'ascending' }, { label: 'Last update' }],
    rows: [
      [link('Trash bins left out'), '14 Lantern Way', `${pill('Open')} ${pill('Overdue', 'warn')}`, 'Dec 20, 2026', 'Owner replied Dec 19, 2026'],
      [link('Boat parked in driveway'), '22 Harbor Court', `${pill('Open')} ${pill('Owner says fixed', 'ok')}`, 'Jan 8, 2027', 'Owner replied Dec 30, 2026'],
      [link('Fence needs repair'), '3 Harbor Court, Unit B', pill('Open'), 'Jan 15, 2027', 'Owner replied Dec 18, 2026'],
      [link('Loud music after 10 PM'), '9 Lantern Way', pill('Open'), 'Jan 20, 2027', 'Recorded Dec 29, 2026'],
    ],
  };
  const violationFacts = facts([['Category', 'Maintenance'], ['Rule cited', 'Community rules (CC&R) 7.3, Fences and walls'], ['Fix by', 'Jan 15, 2027'], ['Status', pill('Open')]]);
  const violationHistory = history([
    ['Owner replied', 'Juniper Holdings LLC · Dec 18, 2026, 4:12 PM EST', 'A contractor is booked for January 6. I will send a photo when it is done.'],
    ['Owner emailed', 'Automatic · Dec 16, 2026, 10:02 AM EST'],
    ['Violation recorded', 'Rosa Valdez · Dec 16, 2026, 10:01 AM EST', 'Two panels are down on the side that faces the sidewalk.'],
  ]);
  const photos = card('Photos', '<div class="ph" style="height:110px" role="img" aria-label="Photo 1: fence with two panels down">photo 1</div>');

  // ── M09 notification settings ──────────────────────────────────────────────
  const toggles = (legend, items) => card(legend, `<div class="dlg-form">${choices(`Email me about`, items, { type: 'checkbox' })}</div>`);

  // ── M10 board home ─────────────────────────────────────────────────────────
  const tile = (label, value, note, action) => `<div class="card"><p>${esc(label)}</p><b>${esc(value)}</b><p class="muted">${esc(note)}</p>${action ? link(action) : ''}</div>`;
  const tiles = (...t) => `<div class="ab-tiles">${t.join('')}</div>`;

  /** Only a Company Administrator may change the status (030 FR-010). */
  const setupSteps = (canActivate = true) => `<ol class="ab-history ab-steps">
      <li><b>Appoint a manager</b> ${pill('Done', 'ok')}<span class="muted">Lena Brandt, since Dec 29, 2026</span></li>
      <li><b>Add homes</b> ${pill('Done', 'ok')}<span class="muted">88 homes</span></li>
      <li><b>Invite owners</b> ${pill('Next', 'rose')}<p>9 homes have an owner email and no invitation. Invitations are sent when the community is marked Active.</p>${primary('Invite owners')}</li>
      <li><b>Set dues and late fees</b> ${pill('To do')}<p>Dues are charged on each home's due day once the community is Active.</p>${button('Set dues and late fees')}</li>
      <li><b>Mark the community Active</b> ${pill('To do')}<p>Residents can sign in after this.</p>${canActivate ? button('Mark Active') : '<p class="muted">A Company Administrator must mark it Active.</p>'}</li></ol>`;

  return [
    // M03
    () => ({ file: 'homes', title: 'Homes and owners', area: 'board', nav: 'Community settings', role: 'Community Manager, Company Administrator',
      main: settings('Homes', list(homes)),
      states: [
        ...loads('homes', empty('Willow Bend has no homes yet.', 'Import them from a spreadsheet, or add them one at a time.', [primary('Import homes'), button('Add a home')])),
        ['no-match', 'Nothing matches', list({ ...homes, rows: null, searchValue: 'Lantren', actions: [], state: noMatch('homes') })],
        ['confirm', 'Retire a home', dialog({ title: 'Retire 16 Lantern Way?', confirm: 'Retire home', danger: true,
          happens: ['No more dues are charged to it.'],
          unchanged: ['It still owes $20.00.', 'Its ledger and payment history stay.', 'You can bring it back later.'] })],
      ] }),
    () => ({ file: 'home-form', title: 'Add or edit a home', area: 'board', nav: 'Community settings', role: 'Community Manager, Company Administrator',
      main: `${header('Add a home', { crumbs: ['Community settings', 'Homes', 'Add a home'] })}${form({ fields: homeFields(), submit: 'Add home' })}`,
      states: [
        ['invalid', 'Something to fix', form({ fields: homeFields(true), submit: 'Add home', errors: ['Enter the street address.', 'Enter a valid email address.'] })],
        ['refused', 'The server refuses', form({ fields: homeFields(), submit: 'Add home', refusal: '18 Lantern Way is already a home in Willow Bend.' })],
        ['saving', 'Saving', form({ fields: homeFields(), submit: 'Add home', saving: true })],
        ...loads('this home'),
      ] }),
    () => ({ file: 'homes-import', title: 'Import homes', area: 'board', nav: 'Community settings', role: 'Community Manager, Company Administrator',
      main: `${header('Import homes', { crumbs: ['Community settings', 'Homes', 'Import homes'] })}${importPick({ noun: 'home' })}<p>${button('Cancel', { kind: 'ghost' })}</p>`,
      states: [
        ['checking', 'Checking the file', importPick({ noun: 'home', busy: 'Checking willow-bend-homes.csv…' })],
        ['review', 'Ready to save', importReview({ file: 'willow-bend-homes.csv', summary: '142 homes are ready to add. Nothing is saved yet.', save: 'Add 142 homes',
          table: [['Row', 'Address', 'Owner', 'Monthly dues', 'Due day'], [['Row 2', '12 Lantern Way', 'Maya Ortiz', '$185.00', '1'], ['Row 3', '14 Lantern Way', 'Theo Lindqvist', '$185.00', '1'], ['Row 4', '16 Lantern Way', 'Priya Raman', '$185.00', '1']]] })],
        ['row-errors', 'Rows to fix', importReview({ file: 'willow-bend-homes.csv', errors: true, summary: 'Nothing was saved. Fix 2 problems in your file, then choose it again.',
          table: [['Row', 'Column', 'Value', 'Problem'], [['Row 17', 'Due day', '31', 'Due day must be 1 to 28.'], ['Row 58', 'Address', '12 Lantern Way', 'This address is also in row 2.']]] })],
        ['saved', 'Saved', `${alert('142 homes were added to Willow Bend.', 'success')}${primary('Invite owners')}`],
        ['denied', 'Not allowed', denied()],
        ['error', "Couldn't check the file", loadError('the preview')],
      ] }),

    // M04
    () => ({ file: 'balances', title: 'Balances', area: 'board', nav: 'Balances', role: 'Community Manager; Board Member and Accountant can look but not change',
      main: `${header('Balances', { intro: 'What each home owes today.' })}${list({ title: 'Homes', noun: 'homes', search: 'Address or owner', total: 3,
        filters: [['Owes money', 3, true], ['Paid up', 135], ['In credit', 4], ['All', 142]],
        columns: [{ label: 'Home', sort: 'none' }, { label: 'Owner' }, { label: 'Last payment' }, { label: 'Oldest unpaid' }, { label: 'Balance', num: true, sort: 'descending' }],
        rows: [[link('3 Harbor Court, Unit B'), 'Juniper Holdings LLC', 'Sep 15, 2026', 'Oct 15, 2026', '$770.00'], [link('14 Lantern Way'), 'Theo and Ana Lindqvist', 'Nov 9, 2026', 'Nov 16, 2026', '$235.00'], [link('16 Lantern Way'), 'Priya Raman', 'Dec 2, 2026', 'Dec 1, 2026', '$20.00']] })}`,
      states: [...loads('balances', empty('No homes to show balances for yet.', 'Add homes first. Each one starts at $0.00.', [button('Go to homes')])),
        ['no-match', 'Nothing matches', noMatch('homes')]] }),
    () => ({ file: 'home-ledger', title: "A home's ledger", area: 'board', nav: 'Balances', role: 'Community Manager; Board Member and Accountant can look but not change',
      main: `${header('14 Lantern Way', { crumbs: ['Balances', '14 Lantern Way'], intro: 'Theo and Ana Lindqvist · owes $235.00', actions: [button('Record a check'), button('Add a credit'), primary('Add a charge')] })}${list(ledger)}`,
      states: [
        ['confirm', 'Add a charge', dialog({ title: 'Add a charge to 14 Lantern Way?', confirm: 'Add charge',
          happens: ['The balance goes up by the amount you enter.', "It shows on the owner's statement with this description."], note: ["Entries can't be edited or deleted. To correct one, add a credit."],
          body: field('Amount', { value: '75.00', help: 'In dollars.' }) + field('Description', { value: 'Replacement gate key', help: 'The owner sees this.' }) + field('Reason', { type: 'textarea', help: "For the record. The owner doesn't see it.", error: 'Enter a reason.' }) })],
        ['saved', 'Added', alert('A $75.00 charge was added to 14 Lantern Way. It now owes $310.00.', 'success')],
        ['record-check', 'Record a check', dialog({ title: 'Record a check for 14 Lantern Way?', confirm: 'Record check', happens: ['The balance goes down by the amount of the check.'],
          body: field('Amount', { value: '235.00', help: 'In dollars.' }) + field('Check number', { value: '1043' }) + field('Date received', { type: 'date', value: '2026-12-30' }) })],
        ['refused', 'The server refuses', dialog({ title: 'Add a charge to 14 Lantern Way?', refusal: "This home was retired, so it can't be charged." })],
        ...loads('this ledger', empty('Nothing has been charged or paid yet.', 'The first dues are charged on January 1, 2027.')),
      ] }),
    () => ({ file: 'dues-settings', title: 'Dues and late fees', area: 'board', nav: 'Community settings', role: 'Community Manager, Company Administrator',
      main: settings('Dues and late fees', card('Late fees', form({ submit: 'Save', cancel: '', fields: [
        choices('Charge a late fee?', [['No', false], ['Yes', true, "Added to a home that hasn't paid its dues in time."]]),
        field('Days after the due day', { type: 'number', value: '15', help: '1 to 60 days.' }), field('Late fee', { value: '25.00', help: 'In dollars, once for each missed month.' })] }))
        + card('Monthly dues', `<p>142 homes are charged $26,765.00 a month in total, each on its own due day.</p><p>${link('Change dues for a home')}</p>`)),
      states: [['saved', 'Saved', alert('Late fees saved. The next one can be charged on January 16, 2027.', 'success')],
        ['invalid', 'Something to fix', form({ submit: 'Save', cancel: '', errors: ['Days must be 1 to 60.'], fields: [field('Days after the due day', { type: 'number', value: '90', error: 'Days must be 1 to 60.' })] })],
        ...loads('dues and late fees')] }),

    // M06
    () => ({ file: 'posts', title: 'Announcements and events', area: 'board', nav: 'Announcements and events', role: 'Community Manager, Board Member',
      main: `${header('Announcements and events', { intro: 'What residents see under Announcements and Calendar.' })}${list(posts)}`,
      states: [
        ...loads('posts', empty('Nothing has been posted yet.', 'Residents see announcements on their dashboard and events in the calendar.', [primary('Write an announcement'), button('Add an event')])),
        ['no-match', 'Nothing matches', noMatch('posts')],
        ['confirm', 'Remove a post', dialog({ title: 'Remove “Pool opens Saturday”?', confirm: 'Remove announcement', danger: true, happens: ['Residents can no longer see it.'], unchanged: ["Emails already sent can't be called back."] })],
      ] }),
    () => ({ file: 'announcement-form', title: 'Write an announcement', area: 'board', nav: 'Announcements and events', role: 'Community Manager, Board Member',
      main: `${header('Write an announcement', { crumbs: ['Announcements and events', 'Write an announcement'] })}${form({ submit: 'Publish', extra: [button('Save as draft')], fields: [
        field('Title', { value: 'Pool opens Saturday', wide: true }), field('Message', { type: 'textarea', value: 'The pool opens at 9:00 AM. Bring your key card.', wide: true, help: 'Up to 5,000 characters.' }),
        field('Category', { type: 'select', value: 'Events', options: ['Board', 'Maintenance', 'Events', 'Emergencies'], help: 'Residents can filter by it.' }),
        publishChoices, choices('Options', [['Pin it to the top', true], ['Also email it to residents', false, 'Goes to 131 residents who get announcement emails.']], { type: 'checkbox' })] })}`,
      states: [['invalid', 'Something to fix', form({ submit: 'Publish', errors: ['Enter a title.'], fields: [field('Title', { error: 'Enter a title.', wide: true })] })],
        ['schedule', 'At a date and time', form({ submit: 'Schedule', extra: [button('Save as draft')], fields: [choices('When should residents see it?', [['Now', false], ['At a date and time', true, "Until then, residents can't see it."]]), field('Date and time', { type: 'datetime-local', value: '2027-01-02T08:00', help: 'Eastern time.' })] })],
        ['confirm', 'Publish with email', dialog({ title: 'Publish “Pool opens Saturday”?', confirm: 'Publish announcement', happens: ['131 residents get an email now.', 'It shows at the top of Announcements.'] })],
        ['refused', 'The server refuses', alert('Someone else changed this announcement after you opened it. Reload it to see their changes.')],
        ...loads('this announcement')] }),
    () => ({ file: 'event-form', title: 'Add an event', area: 'board', nav: 'Announcements and events', role: 'Community Manager, Board Member',
      main: `${header('Add an event', { crumbs: ['Announcements and events', 'Add an event'] })}${form({ submit: 'Publish', extra: [button('Save as draft')], fields: [...eventFields(), publishChoices,
        choices('Options', [["Ask residents if they're coming", true], ['Also email it to residents', false, 'Goes to 131 residents who get event emails.']], { type: 'checkbox' })] })}`,
      states: [['edit', 'Change an event', cols(`<div>${form({ submit: 'Save changes', fields: eventFields() })}${muted('People who said they are going get an email if the time or place changes.')}<p style="margin-top:14px">${button('Remove event', { kind: 'danger' })}</p></div>`,
        card('Who is coming', `${facts([['Going', '32']])}<p style="margin-top:10px">${link('See names')}</p>`))],
        ['confirm', 'Remove it', dialog({ title: 'Remove “Annual meeting”?', confirm: 'Remove event', danger: true, happens: ["It leaves the residents' calendar.", 'The 32 people who said they are going get an email.'] })],
        ['invalid', 'Something to fix', form({ submit: 'Publish', errors: ['The event must start in the future.'], fields: [field('Starts', { type: 'datetime-local', value: '2026-01-14T19:00', error: 'The event must start in the future.' })] })],
        ...loads('this event', empty('Nobody has answered yet.', 'Residents answer from the calendar.'))] }),

    // M07
    () => ({ file: 'violations', title: 'Violations', area: 'board', nav: 'Violations', role: 'Community Manager; Board Member can look but not change',
      main: `${header('Violations', { intro: 'Every violation recorded in Willow Bend.' })}${list(violations)}`,
      states: [...loads('violations', empty('No violations have been recorded.', '', [primary('Record a violation')])), ['no-match', 'Nothing matches', noMatch('violations')]] }),
    () => ({ file: 'violation-form', title: 'Record a violation', area: 'board', nav: 'Violations', role: MANAGER,
      main: `${header('Record a violation', { crumbs: ['Violations', 'Record a violation'] })}${form({ submit: 'Record and email the owner', fields: [
        field('Home', { value: '3 Harbor Court, Unit B', help: 'Type an address or an owner to search.', wide: true }),
        field('Category', { type: 'select', value: 'Maintenance', options: ['Maintenance', 'Landscape', 'Architectural', 'Parking', 'Noise', 'Other'] }), field('Fix by', { type: 'date', value: '2027-01-15' }),
        field('Title', { value: 'Fence needs repair', wide: true }), field('Rule cited', { value: 'Community rules (CC&R) 7.3, Fences and walls', wide: true }),
        field('What you saw', { type: 'textarea', value: 'Two panels are down on the side that faces the sidewalk.', help: 'The owner sees this.', wide: true }),
        field('Photos', { type: 'file', optional: true, help: 'Up to 10 photos, 10 MB each.', wide: true })] })}`,
      states: [['invalid', 'Something to fix', form({ submit: 'Record and email the owner', errors: ['Choose a home.', 'Fix by must be today or later.'], fields: [field('Home', { error: 'Choose a home.', wide: true }), field('Fix by', { type: 'date', value: '2026-12-01', error: 'Fix by must be today or later.' })] })],
        ['saving', 'Saving', form({ submit: 'Record and email the owner', saving: true, fields: [field('Title', { value: 'Fence needs repair', wide: true })] })], ['denied', 'Not allowed', denied()]] }),
    () => ({ file: 'violation-detail', title: 'A violation', area: 'board', nav: 'Violations', role: 'Community Manager; Board Member can look but not change',
      main: `${header('Fence needs repair', { crumbs: ['Violations', 'Fence needs repair'], intro: '3 Harbor Court, Unit B · Juniper Holdings LLC', actions: [button('Send a message'), button('Change the date'), primary('Close violation')] })}
        ${card('Details', violationFacts)}${cols(card('History', violationHistory), photos)}`,
      states: [['confirm', 'Close it', dialog({ title: 'Close “Fence needs repair”?', confirm: 'Close violation', happens: ['The owner gets an email that it is closed.', "The owner can't reply to it any more."], unchanged: ['The history and photos stay.'], body: field('Note to the owner', { type: 'textarea', optional: true }) })],
        ...loads('this violation')] }),
    () => ({ file: 'my-violation', title: "A violation, as the home's owner", area: 'resident', nav: 'Violations', role: "Resident of that home", place: '3 Harbor Court, Unit B · Willow Bend', initials: 'JH',
      main: `${header('Fence needs repair', { crumbs: ['Violations', 'Fence needs repair'], intro: 'Please fix this by Jan 15, 2027.' })}${card('Details', violationFacts)}
        ${cols(card('Reply', form({ submit: 'Send reply', cancel: '', fields: [field('Message', { type: 'textarea', wide: true }), field('Photo', { type: 'file', optional: true, wide: true, help: 'Up to 10 MB.' }), choices('Is it fixed?', [['Not yet', true], ['Yes, it is fixed', false]])] })), card('History', violationHistory), photos)}`,
      states: [['closed', 'Closed', alert('This violation was closed on Jan 9, 2027. You have nothing more to do.', 'success')], ['sent', 'Reply sent', alert('Your reply was sent to your Community Manager.', 'success')],
        ...loads('this violation', empty('Your home has no violations.'))] }),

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

    // M10
    () => ({ file: 'board-home', title: 'Community home', area: 'board', nav: 'Community Home', role: 'Community Manager, Board Member, Accountant',
      main: `${header('Willow Bend', { intro: '142 homes · managed since March 2021' })}
        ${card('Needs attention', tiles(tile('Overdue violations', '1', 'Fix-by date has passed', 'See violations'), tile('Applications to vote on', '2', 'Oldest is due Jan 5, 2027', 'See applications'), tile('Homes that owe money', '3', '$1,025.00 in total', 'See balances')))}
        ${card('Community numbers', plainTable(['Measure', 'Now', 'Last month'], [['Dues collected', '96%', '94%'], ['Homes with a resident account', '112 of 142', '104 of 142'], ['Open violations', '4', '6']]) + `<p class="muted">Updated Dec 31, 2026, 9:15 AM EST</p>`)}`,
      states: [...loads('community numbers', empty('Willow Bend has no numbers yet.', 'They appear once homes are added and dues are charged.', [button('Go to homes')])),
        ['partial', "One number can't be worked out", plainTable(['Measure', 'Now', 'Last month'], [['Dues collected', 'Not available: no dues were charged this month', '94%'], ['Open violations', '4', '6']])]] }),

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
