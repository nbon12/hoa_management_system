// 040: announcements and events. `npm run artboards -- ../specs/040-community-publishing/design` (from
// neko-hoa/) turns each one into design/artboards/<file>.html. People and communities are invented.

export default kit => {
  const { alert, button, card, choices, cols, denied, dialog, empty, esc, facts, field, form, header, link, list, loadError, loading,
    muted, noMatch, pill, plainTable } = kit;

  const ROLES = 'Community Manager, Board Member';
  const PAGE = 'Announcements and events';
  const primary = (label, name) => button(label, { kind: 'primary', name });
  const loads = (noun, none) => [['loading', 'Loading', loading(noun)], ['error', "Couldn't load", loadError(noun)],
    ...(none ? [['empty', 'Nothing yet', none]] : []), ['denied', 'Not allowed', denied()]];

  // ── the list ───────────────────────────────────────────────────────────────
  const row = (title, kind, status, date, going = '–', extra = '') =>
    [`${link(title)}${extra}`, kind, status, date, going, button('Remove', { name: `Remove ${title}` })];
  const posts = {
    title: 'Posts', noun: 'posts', search: 'Title', total: 5,
    filters: [['All', 5, true], ['Published', 2], ['Scheduled', 2], ['Drafts', 1]],
    actions: [button('Add an event'), primary('Write an announcement')],
    columns: [{ label: 'Title', sort: 'none' }, { label: 'Type' }, { label: 'Status' }, { label: 'Date', sort: 'descending' }, { label: 'Going', num: true }, { label: 'Actions' }],
    rows: [
      row('Spring cleanup day', 'Event', `${pill('Scheduled')}<br><span class="muted">Residents see it Jan 15, 2027, 8:00 AM EST</span>`, 'Starts Mar 20, 2027, 9:00 AM EDT', '0'),
      row('Annual meeting', 'Event', pill('Published', 'ok'), 'Starts Jan 14, 2027, 7:00 PM EST', '32'),
      row('Gate code change', 'Announcement', `${pill('Scheduled')}<br><span class="muted">Residents see it Jan 2, 2027, 8:00 AM EST</span>`, 'Jan 2, 2027, 8:00 AM EST'),
      row('Pool opens Saturday', 'Announcement', pill('Published', 'ok'), 'Dec 28, 2026, 10:04 AM EST', '–', ` ${pill('Pinned', 'rose')}`),
      row('Landscaping schedule', 'Announcement', pill('Draft', 'warn'), 'Edited Dec 20, 2026, 3:15 PM EST'),
    ],
  };
  const removal = (title, noun, happens, unchanged = ["Emails already sent can't be called back."]) =>
    dialog({ title: `Remove “${title}”?`, confirm: `Remove ${noun}`, danger: true, happens, unchanged, note: ["You can't bring it back."] });

  // ── the forms ──────────────────────────────────────────────────────────────
  const when = (on = 'Now') => choices('When should residents see it?', [['Now', on === 'Now'], ['At a date and time', on !== 'Now', "Until then, residents can't see it."]]);
  const publishAt = (value, error = '') => field('Date and time', { type: 'datetime-local', value, help: 'Eastern time (New York).', error });
  const email = ticked => ['Also email it to residents', ticked, 'Goes to 131 residents.'];
  const pinIt = on => ['Pin it to the top', on, 'It stays first until you unpin it, and shows on the dashboard.'];
  const announcement = ({ title = 'Pool opens Saturday', body = 'The pool opens at 9:00 AM. Bring your key card.', errors = {} } = {}) => [
    field('Title', { value: title, wide: true, error: errors.title }),
    field('Message', { type: 'textarea', value: body, wide: true, help: 'Up to 5,000 characters.', error: errors.body }),
    field('Category', { type: 'select', value: 'Events', options: ['Board', 'Maintenance', 'Events', 'Emergencies'], help: 'Residents can filter by it.' })];
  const event = ({ starts = '2027-01-14T19:00', error = '' } = {}) => [
    field('Title', { value: 'Annual meeting', wide: true }),
    field('Starts', { type: 'datetime-local', value: starts, help: 'Eastern time (New York).', error }),
    field('Category', { type: 'select', value: 'Board', options: ['Board', 'Amenity', 'Social', 'Maintenance'], help: 'Residents can filter by it.' }),
    field('Place', { value: 'Clubhouse', wide: true }), field('Details', { type: 'textarea', value: 'We vote on the 2027 budget.', optional: true, wide: true })];
  const ask = on => ["Ask residents if they're coming", on, 'They answer on the calendar. You see who is going.'];
  const draft = button('Save as draft');
  const published = text => `<p>${pill('Published', 'ok')} <span class="muted">${esc(text)}</span></p>`;
  const changed = noun => `${alert(`Someone else changed this ${noun} after you opened it. Copy what you typed, then reload to see their version.`)}${button('Reload')}`;
  const crumbs = last => [PAGE, last];

  // ── the resident's calendar ────────────────────────────────────────────────
  const answer = (title, choice) => `<div role="group" aria-label="Are you going to ${esc(title)}?" style="display:flex;gap:8px;flex-wrap:wrap">
    ${['Going', 'Not going'].map(a => `<button type="button" class="btn${a === choice ? ' btn--primary' : ''}" aria-pressed="${a === choice}">${a === choice ? '✓ ' : ''}${a}</button>`).join('')}</div>`;
  const happening = (title, time, place, kind, { details = '', going = '', choice = null, asks = false } = {}) => `<li style="display:grid;gap:8px;padding:12px 0;border-bottom:1.5px dashed var(--line)">
    <h3 style="font-size:15px">${esc(title)} ${pill(kind)}</h3><p>${esc(time)} · ${esc(place)}</p>${details ? muted(details) : ''}
    ${asks ? `<p class="muted">${esc(going)}</p>${answer(title, choice)}` : ''}</li>`;
  const month = (label, ...items) => card(label, `<ul style="list-style:none;padding:0">${items.join('')}</ul>`);
  const comingEvents = choice => month('January 2027', happening('Annual meeting', 'Thu, Jan 14, 7:00 PM EST', 'Clubhouse', 'Board', { asks: true, going: choice === 'Going' ? '33 going, and you are one of them' : '32 going', choice, details: 'We vote on the 2027 budget.' }),
    happening('Tree trimming', 'Tue, Jan 26, 8:00 AM EST', 'Lantern Way', 'Maintenance'));
  const views = `<div role="group" aria-label="View" style="display:flex;gap:6px">${['Month', 'Timeline'].map(v => `<button type="button" class="tab${v === 'Timeline' ? ' tab--active' : ''}" aria-pressed="${v === 'Timeline'}">${v}</button>`).join('')}</div>`;

  return [
    () => ({ file: 'posts', title: PAGE, area: 'board', nav: PAGE, role: ROLES,
      main: `${header(PAGE, { intro: 'What residents see under Announcements and Calendar.' })}${list(posts)}`,
      states: [
        ...loads('posts', empty('Nothing has been posted yet.', 'Residents see announcements in their feed and events on their calendar.', [primary('Write an announcement'), button('Add an event')])),
        ['no-match', 'Nothing matches', noMatch('posts')],
        ['confirm', 'Remove an announcement', removal('Pool opens Saturday', 'announcement', ['Residents can no longer see it.', "Emails that haven't gone out yet are stopped."])],
        ['saved', 'Published with email', alert('“Pool opens Saturday” is published. Emailing residents: 50 of 131 sent. You can keep working.', 'success')],
        ['emailed', 'Emails sent', alert('“Pool opens Saturday” is published, and 131 residents were emailed.', 'success')],
      ] }),
    () => ({ file: 'announcement-form', title: 'Write an announcement', area: 'board', nav: PAGE, role: ROLES,
      main: `${header('Write an announcement', { crumbs: crumbs('Write an announcement') })}${form({ submit: 'Publish', extra: [draft], fields: [...announcement(), when(), choices('Options', [pinIt(true), email(false)], { type: 'checkbox' })] })}`,
      states: [
        ['schedule', 'At a date and time', form({ submit: 'Schedule', extra: [draft], fields: [when('at'), publishAt('2027-01-02T08:00'),
          choices('Options', [pinIt(false), ['Also email it to residents', true, 'Goes to everyone who is a resident then, 131 people today, within half an hour of that time.']], { type: 'checkbox' })] })],
        ['confirm', 'Publish with email', dialog({ title: 'Publish “Pool opens Saturday”?', confirm: 'Publish and email', happens: ['Residents see it now, at the top of Announcements.', '131 residents get an email with the whole message.'], note: ["Emails can't be called back."] })],
        ['edit', 'Change a published one', `${header('Pool opens Saturday', { crumbs: crumbs('Pool opens Saturday') })}${published('Since Dec 28, 2026, 10:04 AM EST, by Rosa Valdez. Emailed to 131 residents.')}${form({ submit: 'Save changes', fields: [...announcement(), choices('Options', [pinIt(true)], { type: 'checkbox' })] })}${muted("Residents see your changes at once. They aren't emailed again.")}<p>${button('Remove announcement', { kind: 'danger' })}</p>`],
        ['invalid', 'Something to fix', form({ submit: 'Schedule', extra: [draft], errors: ['Enter a title.', 'Choose a time in the future.'], fields: [...announcement({ title: '', errors: { title: 'Enter a title.' } }), when('at'), publishAt('2026-12-01T08:00', 'Choose a time in the future.')] })],
        ['refused', 'Someone else changed it', changed('announcement')],
        ['limit', 'Too many emails', alert('10 posts were already emailed to residents within a day. Publish this one without the email, or choose another day.')],
        ...loads('this announcement')] }),
    () => ({ file: 'event-form', title: 'Add an event', area: 'board', nav: PAGE, role: ROLES,
      main: `${header('Add an event', { crumbs: crumbs('Add an event') })}${form({ submit: 'Publish', extra: [draft], fields: [...event(), when(), choices('Options', [ask(true), email(false)], { type: 'checkbox' })] })}`,
      states: [
        ['edit', 'Change a published one', `${header('Annual meeting', { crumbs: crumbs('Annual meeting') })}${published('Since Dec 20, 2026, 9:00 AM EST, by Rosa Valdez. Not emailed.')}${cols(
          `<div>${form({ submit: 'Save changes', fields: [...event(), choices('Options', [ask(true)], { type: 'checkbox' })] })}${muted('The 32 people who are going get an email if you change the time or place.')}<p style="margin-top:14px">${button('Remove event', { kind: 'danger' })}</p></div>`,
          card('Who is coming', `${facts([['Going', '32']])}${plainTable(['Name', 'Home'], [['Maya Ortiz', '12 Lantern Way'], ['Theo Lindqvist', '14 Lantern Way'], ['Ana Lindqvist', '14 Lantern Way']])}<p style="margin-top:10px">${button('Show 25 more')}</p>`))}`],
        ['confirm-change', 'Change the time', dialog({ title: 'Change the time of “Annual meeting”?', confirm: 'Save and email 32 people', happens: ['The calendar shows Thu, Jan 21, 7:00 PM EST.', 'The 32 people who are going get an email with the new time and place.'], unchanged: ["They stay on the list until they change their answer."] })],
        ['confirm', 'Remove it', removal('Annual meeting', 'event', ["It leaves the residents' calendar.", "The 32 people who are going get an email that it won't take place."])],
        ['nobody', 'Nobody is coming yet', card('Who is coming', empty('Nobody has answered “Going” yet.', 'Residents answer on the calendar.'))],
        ['invalid', 'Something to fix', form({ submit: 'Publish', extra: [draft], errors: ['The event must start in the future.'], fields: event({ starts: '2026-01-14T19:00', error: 'The event must start in the future.' }) })],
        ['refused', 'Someone else changed it', changed('event')],
        ...loads('this event')] }),
    () => ({ file: 'resident-calendar', title: 'Calendar', area: 'resident', nav: 'Calendar', role: 'Resident',
      main: `${header('Community calendar', { actions: [views], intro: 'Times are Eastern (New York).' })}${comingEvents('Going')}${month('March 2027', happening('Spring cleanup day', 'Sat, Mar 20, 9:00 AM EDT', 'Main entrance', 'Social', { asks: true, going: 'Nobody has answered yet', choice: null }))}`,
      states: [['not-answered', 'Before answering', comingEvents(null)], ['answer-failed', "An answer couldn't be saved", `${alert("Your answer wasn't saved. Try again.")}${comingEvents(null)}`],
        ['closed', 'The event was changed', alert('This event no longer takes answers.')],
        ...loads('the calendar', empty('No events are coming up.', 'Events your community adds show here.'))] }),
  ];
};
