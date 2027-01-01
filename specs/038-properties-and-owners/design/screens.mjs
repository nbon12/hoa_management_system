// 038: homes and owners. `npm run artboards -- ../specs/038-properties-and-owners/design` (from
// neko-hoa/) turns each one into design/artboards/<file>.html. Homes and people are invented.

export default kit => {
  const { alert, button, card, cols, denied, dialog, empty, esc, facts, field, form, header, importPick, importReview, link, list,
    loadError, loading, muted, noMatch, pill, settings } = kit;

  const ROLES = 'Community Manager, Company Administrator';
  const primary = (label, name) => button(label, { kind: 'primary', name });

  // ── the list ───────────────────────────────────────────────────────────────
  const columns = [{ label: 'Address', sort: 'ascending' }, { label: 'Owner', sort: 'none' }, { label: 'Monthly dues', num: true },
    { label: 'Due day', num: true }, { label: 'Resident access' }, { label: 'Actions' }];
  const invite = address => button('Invite owner', { name: `Invite owner of ${address}` });
  const home = (address, owner, email, dues, day, access, kind, action = '') =>
    [link(address), `${esc(owner)}<br><span class="muted">${esc(email)}</span>`, dues, day, pill(access, kind), action];
  const homes = {
    title: 'Homes', noun: 'homes', search: 'Address, owner or email', columns, total: 142,
    filters: [['Current', 142, true], ['No resident', 9], ['Invited', 21], ['Retired', 3]],
    actions: [button('Import homes'), button('Invite owners'), primary('Add a home')],
    rows: [
      home('12 Lantern Way', 'Maya Ortiz', 'maya@example.com', '$185.00', '1', 'Has access', 'ok'),
      home('14 Lantern Way', 'Theo and Ana Lindqvist', 'theo@example.com', '$185.00', '1', 'Invited'),
      home('16 Lantern Way', 'Priya Raman', 'priya@example.com', '$185.00', '1', 'No resident', 'warn', invite('16 Lantern Way')),
      home('18 Lantern Way', 'Samuel Okafor', 'No email', '$185.00', '1', 'No resident', 'warn', `<a class="link" href="#" aria-label="Add email for 18 Lantern Way">Add email</a>`),
      home('22 Lantern Way', 'Grace Adeyemi', 'grace@example.com', '$185.00', '1', 'Invitation expired', 'warn', button('Invite again', { name: 'Invite again, owner of 22 Lantern Way' })),
      home('3 Harbor Court, Unit B', 'Juniper Holdings LLC', 'office@juniper.example.com', '$240.00', '15', 'Has access', 'ok'),
    ],
  };
  const retiredRow = [link('20 Lantern Way'), `${esc('Lee Novak')}<br><span class="muted">lee@example.com</span>`, '$185.00', '1', pill('Retired'), button('Bring back', { name: 'Bring back 20 Lantern Way' })];

  // ── the form ───────────────────────────────────────────────────────────────
  const fields = (bad = false) => [
    field('Street address', { value: bad ? '' : '18 Lantern Way', wide: true, help: 'Include the unit, such as 3 Harbor Court, Unit B.', error: bad ? 'Enter the street address.' : '' }),
    field('City', { value: 'Fairmont' }), field('State', { value: 'NC', help: 'Two letters.' }), field('ZIP code', { value: '27513' }),
    field('Owner', { value: 'Samuel Okafor', wide: true, help: 'A person, or a company such as Juniper Holdings LLC.' }),
    field('Second owner', { optional: true, wide: true }),
    field('Owner email', { type: 'email', optional: true, wide: true, value: bad ? 'samuel@' : 'samuel@example.com', help: "Used to invite the owner. They aren't emailed until you invite them.", error: bad ? 'Enter a valid email address.' : '' }),
    field('Monthly dues', { value: '185.00', help: 'In dollars.' }),
    field('Due day', { value: '1', help: 'Day of the month, 1 to 28.' }),
  ];
  const crumbs = last => ['Community settings', 'Homes', last];

  const pages = ['Address, City, State, ZIP', 'Where the home is. Put the unit in Address. State is two letters.'];
  const columnHelp = card('What goes in each column', facts([
    [pages[0], esc(pages[1])],
    ['Owner, Second owner', 'A person or a company. Second owner can be empty.'],
    ['Owner email', 'Used to invite the owner. Can be empty.'],
    ['Monthly dues, Due day', 'Dollars, such as 185.00, and a day from 1 to 28.'],
  ]));

  return [
    () => ({ file: 'homes', title: 'Homes and owners', area: 'board', nav: 'Community settings', role: ROLES,
      main: settings('Homes', list(homes)),
      states: [
        ['loading', 'Loading', loading('homes')],
        ['error', "Couldn't load", loadError('homes')],
        ['empty', 'Nothing yet', list({ ...homes, rows: null, filters: [], search: '', actions: [], state: empty('Willow Bend has no homes yet.', 'Import them from a spreadsheet, or add them one at a time.', [primary('Import homes'), button('Add a home')]) })],
        ['no-match', 'Nothing matches', list({ ...homes, rows: null, searchValue: 'Lantren', state: noMatch('homes') })],
        ['retired', 'Retired homes', list({ ...homes, total: 3, filters: [['Current', 142], ['No resident', 9], ['Invited', 21], ['Retired', 3, true]], rows: [retiredRow, [link('24 Lantern Way'), ...retiredRow.slice(1, 5), button('Bring back', { name: 'Bring back 24 Lantern Way' })], [link('26 Lantern Way'), ...retiredRow.slice(1, 5), button('Bring back', { name: 'Bring back 26 Lantern Way' })]] })],
        ['invite-one', 'Invite one owner', dialog({ title: 'Invite the owner of 16 Lantern Way?', confirm: 'Invite owner',
          happens: ['Priya Raman gets an email at priya@example.com.', 'The link in it works for 72 hours.'], unchanged: ["They can't see the home until they accept."] })],
        ['confirm', 'Invite all owners', dialog({ title: 'Invite 7 owners?', confirm: 'Invite owners',
          happens: ['The owners of 7 homes with no resident get an email now.', 'The links in them work for 72 hours.'], note: ["2 homes have no owner email, so their owners aren't invited. Add the emails first, or invite them later.", 'Expired invitations are replaced with new ones.'] })],
        ['invite-onboarding', 'Invite all owners while the community is being set up', dialog({ title: 'Invite 88 owners?', confirm: 'Invite owners',
          happens: ['88 invitations are saved now.', 'They are emailed when Willow Bend is marked Active.'] })],
        ['inviting', 'Inviting', `<p role="status">Inviting owners… 50 of 88 homes done.</p>`],
        ['invited', 'Invited', `${alert('6 owners were invited.', 'success')}${alert("1 owner wasn't invited.")}<ul style="padding-left:18px"><li>40 Lantern Way: you can't invite yourself. Ask another manager.</li></ul>`],
        ['archived', 'An archived community', `${muted("Willow Bend is archived, so its homes can't be changed.")}${list({ ...homes, actions: [], rows: homes.rows.slice(0, 2), total: 2, filters: [['Current', 2, true], ['No resident', 0], ['Invited', 0], ['Retired', 0]] })}`],
        ['bring-back', 'Bring one back', dialog({ title: 'Bring back 20 Lantern Way?', confirm: 'Bring back',
          happens: ['Dues can be charged to it again.', 'Its owner can be invited.'], unchanged: ['Autopay stays off until a resident turns it on.', 'Its account number and history are the same.'] })],
        ['denied', 'Not allowed', denied()],
      ] }),
    () => ({ file: 'home-form', title: 'Add or edit a home', area: 'board', nav: 'Community settings', role: ROLES,
      main: `${header('Add a home', { crumbs: crumbs('Add a home') })}${form({ fields: fields(), submit: 'Add home' })}`,
      states: [
        ['edit', 'An existing home', `${header('18 Lantern Way', { crumbs: crumbs('18 Lantern Way') })}${cols(form({ fields: fields(), submit: 'Save changes' }),
          `<div style="display:grid;gap:14px">${card('About this home', facts([['Account number', 'H-7K2MQ9XD'], ['Resident access', pill('No resident', 'warn')], ['Balance', '$20.00']]) + `<p style="margin-top:10px">${button('Invite owner')}</p>`)}
          ${card('Retire this home', `${muted('For lots that were merged, or a home added by mistake. Its history stays.')}<p style="margin-top:10px">${button('Retire home', { kind: 'danger' })}</p>`)}</div>`)}`],
        ['saved', 'Saved', alert('Changes to 18 Lantern Way were saved.', 'success')],
        ['retire', 'Retire it', dialog({ title: 'Retire 18 Lantern Way?', confirm: 'Retire home', danger: true,
          happens: ['No more dues are charged to it.'], unchanged: ['It still owes $20.00.', 'Its history stays, and you can bring it back later.'] })],
        ['retire-in-use', 'Retire a home that is in use', dialog({ title: 'Retire 12 Lantern Way?', confirm: 'Retire home', danger: true,
          happens: ['No more dues are charged to it.', 'Its autopay ends, and its residents are emailed about it.', 'Its open invitation stops working.'],
          unchanged: ['It owes nothing.', 'Its residents can still see its history.', 'Its history stays, and you can bring it back later.'] })],
        ['edit-invited', 'Change the email of an invited owner', form({ submit: 'Save changes', fields: [field('Owner email', { type: 'email', optional: true, wide: true, value: 'theo@example.com', help: 'An invitation was sent to this address. If you change it, that invitation stops working and you can send a new one.' })] })],
        ['retired', 'A retired home', `${header('20 Lantern Way', { crumbs: crumbs('20 Lantern Way') })}${card('This home is retired', `${muted("No dues are charged to it, and nobody can be invited to it.")}<p style="margin:10px 0">${button('Bring back')}</p>${facts([['Account number', 'H-4PW8T2RC'], ['Owner', 'Lee Novak'], ['Owner email', 'lee@example.com'], ['Monthly dues', '$185.00'], ['Due day', '1'], ['Balance', '$0.00']])}`)}${card('Who can still see it', facts([['Lee Novak', `lee@example.com<br>${button('Remove', { name: 'Remove Lee Novak from 20 Lantern Way' })}`]]))}`],
        ['invalid', 'Something to fix', form({ fields: fields(true), submit: 'Add home', errors: ['Enter the street address.', 'Enter a valid email address.'] })],
        ['refused', 'The server refuses', form({ fields: fields(), submit: 'Add home', refusal: '18 Lantern Way is already a home in Willow Bend.' })],
        ['saving', 'Saving', form({ fields: fields(), submit: 'Add home', saving: true })],
        ['loading', 'Loading', loading('this home')],
        ['error', "Couldn't load", loadError('this home')],
        ['denied', 'Not allowed', denied()],
      ] }),
    () => ({ file: 'homes-import', title: 'Import homes', area: 'board', nav: 'Community settings', role: ROLES,
      main: `${header('Import homes', { crumbs: crumbs('Import homes') })}${card('Your file', importPick({ noun: 'home' }))}${columnHelp}`,
      states: [
        ['checking', 'Checking the file', importPick({ noun: 'home', busy: 'Checking willow-bend-homes.csv…' })],
        ['review', 'Ready to save', importReview({ file: 'willow-bend-homes.csv', summary: '142 homes are ready to add. Nothing is saved yet.', save: 'Add 142 homes',
          table: [['Row', 'Address', 'Owner', 'Owner email', 'Monthly dues', 'Due day'], [['Row 2', '12 Lantern Way, Fairmont, NC 27513', 'Maya Ortiz', 'maya@example.com', '$185.00', '1'], ['Row 3', '14 Lantern Way, Fairmont, NC 27513', 'Theo and Ana Lindqvist', 'theo@example.com', '$185.00', '1'], ['Row 4', '18 Lantern Way, Fairmont, NC 27513', 'Samuel Okafor', 'No email', '$185.00', '1']]] }) + '<p>And 139 more.</p>'],
        ['row-errors', 'Rows to fix', importReview({ file: 'willow-bend-homes.csv', errors: true, summary: 'Nothing was saved. Fix 4 problems in your file, then choose it again.',
          table: [['Row', 'Column', 'Value', 'Problem'], [['Row 1', 'Phone', 'Phone', 'This column isn\'t in the template. Remove it.'], ['Row 17', 'Due day', '31', 'Due day must be 1 to 28.'], ['Row 40', 'Address', '3 Harbor Court, Unit B', 'This is already a home in Willow Bend.'], ['Row 58', 'Address', '12 Lantern Way', 'This address is also in row 2.']]] })],
        ['saved', 'Saved, on the list', `${alert('142 homes were added. Next, invite the owners.', 'success')}${list({ ...homes, filters: [['Current', 142, true], ['No resident', 142], ['Invited', 0], ['Retired', 0]], rows: homes.rows.slice(2, 4), total: 142 })}`],
        ['refused', 'The file is refused', `${importPick({ noun: 'home' })}<p class="field-error" role="alert">The file has no homes. Fill in one row for each home under the column names.</p>`],
        ['error', "Couldn't check the file", `${alert("Couldn't check the file. Check your connection and choose it again.")}${importPick({ noun: 'home' })}`],
        ['denied', 'Not allowed', denied()],
      ] }),
  ];
};
