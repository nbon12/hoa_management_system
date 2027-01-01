// 041: violations. `npm run artboards -- ../specs/041-violations-management/design` (from neko-hoa/)
// turns each one into design/artboards/<file>.html. People, homes and communities are invented.

export default kit => {
  const { alert, button, card, choices, cols, denied, dialog, empty, esc, facts, field, form, header, history, link, list, loadError, loading,
    muted, noMatch, pill } = kit;

  const MANAGER = 'Community Manager';
  const BOTH = 'Community Manager; Board Member can look but not change';
  const primary = (label, name) => button(label, { kind: 'primary', name });
  const loads = (noun, none) => [['loading', 'Loading', loading(noun)], ['error', "Couldn't load", loadError(noun)],
    ...(none ? [['empty', 'Nothing yet', none]] : []), ['denied', 'Not allowed', denied()]];
  const under = (main, note) => `${main}<br><span class="muted">${esc(note)}</span>`;

  // ── photos ─────────────────────────────────────────────────────────────────
  const picture = (n, by, failed = false) => `<li style="display:grid;gap:4px"><div class="ph" style="height:120px" ${failed ? '' : `role="img" aria-label="Photo ${n}, from ${esc(by)}"`}>${failed ? "This photo couldn't be loaded" : `photo ${n}`}</div>
    ${failed ? button('Try again', { name: `Try again: photo ${n}` }) : `<a class="link" href="#">Photo ${n}, from ${esc(by)}</a>`}${failed ? `<span class="muted">${esc(by)}</span>` : ''}</li>`;
  const photos = (...items) => card('Photos', `<ul style="list-style:none;padding:0;display:grid;gap:12px;grid-template-columns:repeat(auto-fill,minmax(130px,1fr))">${items.join('')}</ul>`);
  const chosen = names => `<div class="edit-form__wide"><p class="form-field__label">${names.length} photos added</p><ul style="list-style:none;padding:0;display:grid;gap:6px">${names.map(n =>
    `<li style="display:flex;gap:10px;align-items:center;flex-wrap:wrap"><span>${esc(n)}</span>${button('Remove', { name: `Remove ${n}` })}</li>`).join('')}</ul></div>`;
  const photoField = (error = '', help = 'JPG or PNG, up to 10 photos. The owner sees them.') => field('Photos', { type: 'file', optional: true, help, error, wide: true });

  // ── the record ─────────────────────────────────────────────────────────────
  const record = (status = pill('Open'), fixBy = 'Jan 15, 2027') => facts([['Status', status], ['Fix by', fixBy], ['Category', 'Maintenance'],
    ['Rule cited', 'Community rules (CC&amp;R) 7.3, Fences and walls'], ['Recorded', 'Dec 16, 2026']]) + `<p style="margin-top:10px"><b>What we saw</b></p><p>Two panels are down on the side that faces the sidewalk.</p>`;
  const replied = ['Juniper Holdings LLC replied', 'Dec 18, 2026, 4:12 PM EST', 'A contractor is booked for January 6. I will send a photo when it is done. (1 photo added)'];
  const moved = mail => ['Fix-by date changed from Jan 8 to Jan 15, 2027', `Rosa Valdez · Dec 19, 2026, 9:20 AM EST${mail}`, 'That works. You have another week.'];
  const first = mail => ['Violation recorded', `Rosa Valdez · Dec 16, 2026, 10:01 AM EST${mail}`, 'Fix by Jan 8, 2027. (1 photo added)'];
  const managerHistory = history([moved(' · Email sent to the owner'), replied, first(' · Email sent to the owner')]);
  const ownerHistory = history([moved(''), replied, first('')]);
  const both = photos(picture(1, 'Rosa Valdez, Dec 16, 2026'), picture(2, 'Juniper Holdings LLC, Dec 18, 2026'));
  const crumbs = last => ['Violations', last];
  const HOME = '3 Harbor Court, Unit B';
  const actions = [button('Send a message'), button('Change the date'), primary('Close violation')];
  const detail = (buttons, body) => `${header('Fence needs repair', { crumbs: crumbs('Fence needs repair'), intro: `${HOME} · Juniper Holdings LLC`, actions: buttons })}${body}`;
  /** Like alert(), for a message that holds a link. */
  const notice = (html, kind = 'error') => alert('@@', kind).replace('@@', html);
  const noEmail = `The owner wasn't emailed, because this home has no owner email. ${link('Add one under Homes')}`;
  const OPEN_FIXED = `${pill('Open')} ${pill('Owner says fixed', 'ok')}`;
  const saidFixed = ['Juniper Holdings LLC replied, and says it is fixed', 'Dec 30, 2026, 9:12 AM EST', 'Both panels are back up.'];

  // ── the managers' list ─────────────────────────────────────────────────────
  const violations = {
    title: 'Violations', noun: 'violations', search: 'Title, rule, address or owner', total: 4,
    filters: [['Open', 4, true], ['Overdue', 1], ['Owner says fixed', 1], ['Closed', 7], ['All', 11]],
    actions: [primary('Record a violation')],
    columns: [{ label: 'Violation', sort: 'none' }, { label: 'Home', sort: 'none' }, { label: 'Status' }, { label: 'Fix by', sort: 'ascending' }, { label: 'Last update' }],
    rows: [
      [link('Trash bins left out'), under('14 Lantern Way', 'Marisol Ortega'), `${pill('Open')} ${pill('Overdue', 'warn')}`, 'Dec 20, 2026', 'Owner replied Dec 19, 2026'],
      [link('Boat parked in driveway'), under('22 Harbor Court', 'Devon Achebe'), `${pill('Open')} ${pill('Owner says fixed', 'ok')}`, 'Jan 8, 2027', 'Owner replied Dec 30, 2026'],
      [link('Fence needs repair'), under(HOME, 'Juniper Holdings LLC'), pill('Open'), 'Jan 15, 2027', 'Date changed Dec 19, 2026'],
      [link('Loud music after 10 PM'), under('9 Lantern Way', 'Priya Raman'), pill('Open'), 'Jan 20, 2027', 'Recorded Dec 29, 2026'],
    ],
  };
  const entry = ({ errors = {}, files = true, home = HOME } = {}) => [
    field('Home', { value: errors.home ? '' : home, help: 'Type an address or an owner to search.', error: errors.home, wide: true }),
    field('Category', { type: 'select', value: 'Maintenance', options: ['Maintenance', 'Landscape', 'Architectural', 'Parking', 'Noise', 'Other'] }),
    field('Fix by', { type: 'date', value: errors.fixBy ? '2026-12-01' : '2027-01-08', error: errors.fixBy }),
    field('Title', { value: 'Fence needs repair', help: 'A few words the owner will recognize.', wide: true }),
    field('Rule cited', { value: 'Community rules (CC&R) 7.3, Fences and walls', wide: true }),
    field('What you saw', { type: 'textarea', value: 'Two panels are down on the side that faces the sidewalk.', help: 'The owner sees this.', wide: true }),
    photoField(errors.photos), ...(files ? [chosen(['fence-front.jpg', 'fence-side.jpg'])] : [])];
  const submit = 'Record and email the owner';

  // ── the residents' list and reply ──────────────────────────────────────────
  const mine = {
    title: 'At your home', noun: 'violations', total: 2,
    filters: [['Open', 2, true], ['Closed', 1], ['All', 3]],
    columns: [{ label: 'Violation' }, { label: 'Category' }, { label: 'Status' }, { label: 'Fix by' }],
    rows: [[link('Fence needs repair'), 'Maintenance', pill('Open'), 'Jan 15, 2027'],
      [link('Hedge over the sidewalk'), 'Landscape', `${pill('Open')} ${pill('Overdue', 'warn')}`, 'Dec 28, 2026']],
  };
  const PLACE = { place: `${HOME} · Willow Bend`, initials: 'JH' };
  const replyForm = ({ error = '', refusal = '' } = {}) => form({ submit: 'Send reply', cancel: '', refusal, errors: error ? [error] : [], fields: [
    field('Message', { type: 'textarea', wide: true, help: 'Your Community Manager gets an email with it. Board members can read it too.', error }),
    photoField('', 'JPG or PNG, up to 5 photos.').replace(' The owner sees them.', ''),
    choices('Is it fixed?', [['Not yet', true], ['Yes, it is fixed', false, 'Your Community Manager checks, then closes it.']])] });
  const owned = (body, intro = 'Please fix this by Jan 15, 2027.') => `${header('Fence needs repair', { crumbs: crumbs('Fence needs repair'), intro: `${HOME}. ${intro}` })}${body}`;

  return [
    () => ({ file: 'violations', title: 'Violations', area: 'board', nav: 'Violations', role: BOTH,
      main: `${header('Violations', { intro: 'Every violation recorded in Willow Bend.' })}${list(violations)}`,
      states: [
        ...loads('violations', empty('No violations have been recorded.', 'Record one to tell the owner what to fix and by when.', [primary('Record a violation')])),
        ['no-open', 'None open', empty('No violations are open.', 'Choose “Closed” or “All” to see earlier ones.')],
        ['no-match', 'Nothing matches', noMatch('violations')],
        ['board-member', 'As a Board Member', list({ ...violations, actions: [], rows: violations.rows.slice(0, 2), total: 2, filters: [['Open', 2, true], ['Overdue', 1], ['Owner says fixed', 1], ['Closed', 7], ['All', 9]] })],
        ['saved', 'After recording one', [alert('“Fence needs repair” is recorded, and the owner was emailed.', 'success'),
          notice(`“Loud music after 10 PM” is recorded. ${noEmail}`)].join('')],
        ['empty-board-member', 'Nothing yet, as a Board Member', empty('No violations have been recorded.', 'Your Community Manager records them here.')],
      ] }),
    () => ({ file: 'violation-form', title: 'Record a violation', area: 'board', nav: 'Violations', role: MANAGER,
      main: `${header('Record a violation', { crumbs: crumbs('Record a violation') })}${form({ submit, fields: entry() })}`,
      states: [
        ['invalid', 'Something to fix', form({ submit, errors: ['Choose a home.', 'Fix by must be today or later.', '“plan.pdf” isn’t a JPG or PNG photo.'],
          fields: entry({ files: false, errors: { home: 'Choose a home.', fixBy: 'Fix by must be today or later.', photos: '“plan.pdf” isn’t a JPG or PNG photo.' } }) })],
        ['no-email', 'A home without an owner email', form({ submit: 'Record violation', fields: [field('Home', { value: '9 Lantern Way', wide: true })] }).replace('<div class="edit-form__grid">', `${notice(`This home has no owner email, so the owner won't be emailed. ${link('Add one under Homes')}`)}<div class="edit-form__grid">`)],
        ['saving', 'Saving', form({ submit, saving: true, fields: [field('Title', { value: 'Fence needs repair', wide: true })] })],
        ['refused', 'Photos can’t be stored', form({ submit, refusal: "Photos can't be saved right now. Nothing was recorded. Try again in a few minutes.", fields: [field('Title', { value: 'Fence needs repair', wide: true })] })],
        ['denied', 'Not allowed', denied()],
      ] }),
    () => ({ file: 'violation-detail', title: 'A violation', area: 'board', nav: 'Violations', role: BOTH,
      main: detail(actions, `${card('Details', record())}${cols(card('History', managerHistory), both)}`),
      states: [
        ['message', 'Send a message', dialog({ title: 'Send a message about “Fence needs repair”?', confirm: 'Send message', happens: ['The owner gets it by email and can reply here.'], unchanged: ['The violation stays open, with the same date.'], body: field('Message', { type: 'textarea' }) })],
        ['date', 'Change the date', dialog({ title: 'Change the fix-by date for “Fence needs repair”?', confirm: 'Change date', happens: ['The owner gets an email with the old and the new date.'], unchanged: ['The violation stays open.'],
          body: field('New fix-by date', { type: 'date', value: '2027-01-22', help: 'The date is now Jan 15, 2027.' }) + field('Note to the owner', { type: 'textarea', optional: true }) })],
        ['confirm', 'Close it', dialog({ title: 'Close “Fence needs repair”?', confirm: 'Close violation', happens: ['The owner gets an email that it is closed.', "The owner can't reply to it any more."],
          unchanged: ['The history and photos stay.'], body: field('Note to the owner', { type: 'textarea', optional: true }) })],
        ['closed', 'Closed', `${detail([button('Reopen')], card('Details', record(pill('Closed', 'ok')) + muted('Closed Jan 9, 2027.')))}`],
        ['reopen', 'Open it again', dialog({ title: 'Reopen “Fence needs repair”?', confirm: 'Reopen violation', happens: ['The owner gets an email with your reason and the new date.', 'The owner can reply again.'],
          body: field('Reason', { type: 'textarea', help: 'The owner sees this.' }) + field('New fix-by date', { type: 'date', value: '2027-01-29' }) })],
        ['changed', 'Changed meanwhile', dialog({ title: 'Close “Fence needs repair”?', confirm: 'Show what is new', happens: [], body: alert("The violation wasn't closed: the owner replied, or someone changed it, after you opened it. Your note stays here.") + field('Note to the owner', { type: 'textarea', optional: true, value: 'Thank you for fixing it.' }) })],
        ['dialog-invalid', 'Something to fix in a dialog', `<div style="display:grid;gap:12px">${field('Message', { type: 'textarea', error: 'Write a message.' })}${field('New fix-by date', { type: 'date', value: '2026-12-01', error: 'Fix by must be today or later.' })}${field('Reason', { type: 'textarea', error: 'Say why you are reopening it.' })}</div>`],
        ['done', 'After each action', ['Your message was sent to the owner.', 'The fix-by date is now Jan 22, 2027, and the owner was emailed.', '“Fence needs repair” is closed, and the owner was emailed.', '“Fence needs repair” is open again, and the owner was emailed.'].map(x => alert(x, 'success')).join('')],
        ['signs', 'The owner says it is fixed', detail(actions, `${alert('The owner says this is fixed (Dec 30, 2026). Check it, then close it, or send a message if it isn’t fixed.', 'success')}${card('Details', record(OPEN_FIXED))}`)],
        ['board-member', 'As a Board Member', detail([], `${muted('Only a Community Manager can change this.')}${card('Details', record())}`)],
        ['not-emailed', 'Email problems', notice(`The owner didn't get your last email. ${link('Check the owner email under Homes')}`) + notice(noEmail) + history([['Message sent', "Rosa Valdez · Dec 20, 2026, 9:00 AM EST · The email couldn't be delivered", 'Any news on the contractor?'],
          ['Violation recorded', 'Rosa Valdez · Dec 16, 2026, 10:01 AM EST · Not emailed: this home has no owner email']])],
        ['no-history', 'From before this page existed', card('History', muted('No history was kept when this violation was recorded.'))],
        ['photo-error', "A photo that can't be loaded", photos(picture(1, 'Rosa Valdez, Dec 16, 2026', true))],
        ...loads('this violation'),
      ] }),
    () => ({ file: 'my-violations', title: 'Violations at my home', area: 'resident', nav: 'Violations', role: 'Resident of that home', ...PLACE,
      main: `${header('Violations', { intro: 'Open one to see what to fix, or to answer your Community Manager.' })}${list(mine)}`,
      states: [...loads('violations', empty('Your home has no violations.', 'If one is ever recorded, you get an email and see it here.')),
        ['no-open', 'None open', empty('Your home has no open violations.', 'Choose “Closed” or “All” to see earlier ones.')]] }),
    () => ({ file: 'my-violation', title: "A violation, as the home's owner", area: 'resident', nav: 'Violations', role: 'Resident of that home', ...PLACE,
      main: owned(`${card('Details', record())}${cols(card('Reply', replyForm()), card('History', ownerHistory), both)}`),
      states: [
        ['sent', 'Reply sent', alert('Your reply was sent to your Community Manager.', 'success')],
        ['invalid', 'Nothing to send', replyForm({ error: 'Write a message or add a photo.' })],
        ['overdue', 'Overdue', owned(`${alert('This was due by Dec 28, 2026. Please fix it, or reply to say when you will.')}${card('Details', record(`${pill('Open')} ${pill('Overdue', 'warn')}`, 'Dec 28, 2026'))}`, '')],
        ['said-fixed', 'After “Yes, it is fixed”', owned(`${alert('You said this is fixed. Your Community Manager checks it, then closes it. If it turns out it isn’t, reply again.', 'success')}${card('Details', record(OPEN_FIXED))}${card('History', history([saidFixed, moved(''), replied, first('')]))}`)],
        ['closed', 'Closed', owned(alert('This violation was closed on Jan 9, 2027. You have nothing more to do.', 'success'), 'Closed.')],
        ['closed-meanwhile', 'Closed while typing', alert("This violation was closed while you were writing, so your reply wasn't sent. You have nothing more to do. Copy your message if you want to keep it.") + '<blockquote style="margin:0;padding-left:10px;border-left:3px solid var(--lav-2)">Both panels are back up.</blockquote>'],
        ...loads('this violation'),
      ] }),
  ];
};
