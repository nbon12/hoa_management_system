// 039: dues and charges. `npm run artboards -- ../specs/039-assessments-and-charges/design` (from
// neko-hoa/) turns each one into design/artboards/<file>.html. Homes and people are invented.

export default kit => {
  const { alert, button, card, choices, denied, dialog, empty, field, form, header, link, list, loadError, loading, muted, noMatch, pill, settings } = kit;

  const LOOKERS = 'Community Manager; Board Member and Accountant can look but not change';
  const primary = (label, name) => button(label, { kind: 'primary', name });
  const loads = (noun, none) => [['loading', 'Loading', loading(noun)], ['error', "Couldn't load", loadError(noun)],
    ...(none ? [['empty', 'Nothing yet', none]] : []), ['denied', 'Not allowed', denied()]];

  // ── balances ───────────────────────────────────────────────────────────────
  const filters = on => [['Owes money', 3], ['Paid up', 135], ['In credit', 4], ['All', 142]].map(([label, n]) => [label, n, label === on]);
  const columns = [{ label: 'Home', sort: 'none' }, { label: 'Owner' }, { label: 'Last payment' }, { label: 'Oldest unpaid' }, { label: 'Balance', num: true, sort: 'descending' }];
  const balances = {
    title: 'Homes', noun: 'homes', search: 'Address or owner', total: 3, filters: filters('Owes money'), columns,
    rows: [
      [link('3 Harbor Court, Unit B'), 'Juniper Holdings LLC', 'Sep 15, 2026', 'Oct 15, 2026', '$770.00'],
      [link('14 Lantern Way'), 'Theo and Ana Lindqvist', 'Nov 9, 2026', 'Nov 16, 2026', '$235.00'],
      [`${link('20 Lantern Way')} ${pill('Retired')}`, 'Lee Novak', 'None', 'Dec 1, 2026', '$20.00'],
    ],
  };

  // ── a home's ledger ────────────────────────────────────────────────────────
  const HOME = '14 Lantern Way';
  const why = text => `<br><span class="muted">Reason: ${text}</span>`;
  const undo = label => button('Undo', { name: `Undo ${label}` });
  const entries = (canWrite = true) => {
    const act = cell => canWrite ? [cell] : [];
    return {
      title: 'Ledger', noun: 'entries', total: 8,
      columns: [{ label: 'Entry' }, { label: 'Date' }, { label: 'Entered by' }, { label: 'Amount', num: true }, { label: 'Balance', num: true }, ...(canWrite ? [{ label: 'Actions' }] : [])],
      rows: [
        ['Late fee for December 2026 dues', 'Dec 16, 2026', 'Automatic', '$25.00', '$235.00', ...act(undo('Late fee for December 2026 dues'))],
        ['December 2026 dues', 'Dec 1, 2026', 'Automatic', '$185.00', '$210.00', ...act(undo('December 2026 dues'))],
        [`Undo: Lost pool pass${why('Charged to the wrong home')}`, 'Nov 20, 2026', 'Rosa Valdez', '−$25.00', '$25.00', ...act('')],
        [`Lost pool pass ${pill('Undone')}${why('Resident reported it lost')}`, 'Nov 18, 2026', 'Rosa Valdez', '$25.00', '$50.00', ...act('')],
        [`Lost gate key${why('Replaced at the office')}`, 'Nov 16, 2026', 'Rosa Valdez', '$25.00', '$25.00', ...act(undo('Lost gate key'))],
        [`Check 1042, received Nov 7, 2026${why('Check received by mail')}`, 'Nov 9, 2026', 'Rosa Valdez', '−$85.00', '$0.00', ...act(undo('Check 1042, received Nov 7, 2026'))],
        ['Online payment', 'Nov 5, 2026', 'Online payment', '−$100.00', '$85.00', ...act('')],
        ['November 2026 dues', 'Nov 1, 2026', 'Automatic', '$185.00', '$185.00', ...act(undo('November 2026 dues'))],
      ],
    };
  };
  const actions = [button('Record a check'), button('Add a credit'), primary('Add a charge')];
  const ledgerPage = (canWrite, intro = 'Theo and Ana Lindqvist · owes $235.00 · next dues $185.00 on Jan 1, 2027') =>
    `${header(HOME, { crumbs: ['Balances', HOME], intro, actions: canWrite ? actions : [] })}${list(entries(canWrite))}`;

  const amount = (value = '', error = '') => field('Amount', { value, help: 'In dollars.', error });
  const description = (value = '', error = '') => field('Description', { value, help: 'The owner sees this on their statement.', error });
  const reason = (value = '', error = '') => field('Reason', { type: 'textarea', value, help: "For the record. The owner doesn't see it.", error });
  const STAYS = ["Entries can't be edited or deleted. To correct one, undo it."];
  const problems = (...items) => `<div class="error-summary" role="alert"><p><b>Fix ${items.length} problems to continue</b></p><ul>${items.map(i => `<li><a href="#">${i}</a></li>`).join('')}</ul></div>`;
  const charge = body => dialog({ title: `Add a charge to ${HOME}?`, confirm: 'Add charge', happens: ['The home owes more by the amount you enter.'], note: STAYS, body });
  const check = body => dialog({ title: `Record a check for ${HOME}?`, confirm: 'Record check', happens: ['The home owes less by the amount of the check.', 'The owner sees the check number and the date you received it.'], note: STAYS, body });

  // ── the rule ───────────────────────────────────────────────────────────────
  const ask = on => choices('Charge a late fee?', [['No', !on], ['Yes', on, "Added to a home that hasn't paid its dues in time."]]);
  const fee = ({ days = '15', amount: dollars = '25.00', errors = {} } = {}) => [
    field('Days after the dues are charged', { type: 'number', value: days, help: '1 to 60 days.', error: errors.days }),
    field('Late fee', { value: dollars, help: 'In dollars, once for each missed month.', error: errors.amount })];
  const limits = `<div class="edit-form__wide">${muted('A new or stricter fee applies to dues charged from today on, not to homes that are already behind.')}${muted("Your community's documents and state law limit late fees. NekoHOA doesn't check those limits.")}</div>`;
  const ruleForm = (fields, more = {}) => form({ submit: 'Save late fee', cancel: '', fields: [...fields, limits], ...more });
  const rule = fields => card('Late fees', ruleForm(fields));
  const monthly = card('Monthly dues', `<p>142 homes are charged $26,765.00 a month in total, each on its own due day.</p><p>${link('Change dues for a home')}</p>`);

  return [
    () => ({ file: 'balances', title: 'Balances', area: 'board', nav: 'Balances', role: LOOKERS,
      main: `${header('Balances', { intro: '3 homes owe $1,025.00 in total.' })}${list(balances)}`,
      states: [
        ...loads('balances', empty('There are no homes yet.', 'Add homes first. Each one starts at $0.00.', [button('Go to homes')])),
        ['credit', 'In credit', list({ ...balances, total: 4, filters: filters('In credit'), rows: [['12 Lantern Way', 'Maya Ortiz', 'Dec 28, 2026', '−$185.00'], ['18 Lantern Way', 'Samuel Okafor', 'Dec 20, 2026', '−$40.00'], ['22 Lantern Way', 'Grace Adeyemi', 'Dec 2, 2026', '−$20.00'], ['5 Harbor Court', 'Ines Duarte', 'Dec 1, 2026', '−$5.00']].map(([home, owner, paid, balance]) => [link(home), owner, paid, '–', balance]) })],
        ['empty-look-only', 'Nothing yet, as a board member or accountant', empty('There are no homes yet.', 'A Community Manager can add them.')],
        ['none-owe', 'Nobody owes money', list({ ...balances, rows: null, filters: [['Owes money', 0, true], ['Paid up', 138], ['In credit', 4], ['All', 142]], state: empty('No home owes money.', '') })],
        ['no-match', 'Nothing matches', list({ ...balances, rows: null, searchValue: 'Lantren', state: noMatch('homes') })],
      ] }),
    () => ({ file: 'home-ledger', title: "A home's ledger", area: 'board', nav: 'Balances', role: LOOKERS,
      main: ledgerPage(true),
      states: [
        ['look-only', 'As a board member or accountant', ledgerPage(false)],
        ['confirm', 'Add a charge', charge(amount('75.00') + description('Replacement gate key') + reason('Second key, ordered Dec 28'))],
        ['invalid', 'Something to fix', charge(problems('Enter an amount from $0.01 to $100,000.00, such as 75.00.', 'Enter a description.', 'Enter a reason.') + amount('75.005', 'Enter an amount from $0.01 to $100,000.00, such as 75.00.') + description('', 'Enter a description.') + reason('', 'Enter a reason.'))],
        ['credit', 'Add a credit', dialog({ title: `Add a credit to ${HOME}?`, confirm: 'Add credit', happens: ['The home owes less by the amount you enter.'], note: STAYS, body: amount('20.00') + description('Pool closed in November') + reason('Board decision, Nov 10') })],
        ['record-check', 'Record a check', check(amount('235.00') + field('Check number', { value: '1043' }) + field('Date received', { type: 'date', value: '2026-12-30' }))],
        ['undo', 'Undo an entry', dialog({ title: 'Undo “Lost gate key”?', confirm: 'Undo entry', danger: true, happens: ['A new entry of −$25.00 is added, so the home owes $210.00.', 'The owner sees both entries on their statement.'], unchanged: ['The first entry stays on the ledger, marked “Undone”.'], note: ["An undo can't be undone. Add the entry again if you need it."], body: reason('Charged to the wrong home') })],
        ['undo-dues', 'Undo dues', dialog({ title: 'Undo “December 2026 dues”?', confirm: 'Undo entry', danger: true, happens: ['A new entry of −$185.00 is added, so the home owes $50.00.', 'The owner sees both entries on their statement.'], unchanged: ['The first entry stays on the ledger, marked “Undone”.', 'A late fee for this month stays. Undo it too if it was wrong.', "The month isn't charged again."], note: ["An undo can't be undone. Add the entry again if you need it."], body: reason('Home was sold in November') })],
        ['undo-check', 'Undo a check', dialog({ title: 'Undo “Check 1042, received Nov 7, 2026”?', confirm: 'Undo entry', danger: true, happens: ['A new entry of $85.00 is added, so the home owes $320.00.', 'The owner sees both entries on their statement.', 'Dues this check paid count as unpaid again, and can get a late fee.'], unchanged: ['The first entry stays on the ledger, marked “Undone”.'], note: ["An undo can't be undone. Add the entry again if you need it."], body: reason('Returned by the bank') })],
        ['saved', 'Added', [`A $75.00 charge was added to ${HOME}. It now owes $310.00.`, `A $20.00 credit was added to ${HOME}. It now owes $215.00.`, `Check 1043 for $235.00 was recorded for ${HOME}. It now owes nothing.`, `“Lost gate key” was undone. ${HOME} now owes $210.00.`].map(t => alert(t, 'success')).join('')],
        ['refused', 'The server refuses', check(alert("Check 1043 for $235.00 is already on this home's ledger. Nothing was added.") + amount('235.00') + field('Check number', { value: '1043' }) + field('Date received', { type: 'date', value: '2026-12-30' }))
          + dialog({ title: `Add a charge to ${HOME}?`, refusal: "This home was retired, so it can't be charged." }) + dialog({ title: 'Undo “Lost gate key”?', refusal: 'Someone already undid this entry.' })],
        ['retired', 'A retired home', `${header('20 Lantern Way', { crumbs: ['Balances', '20 Lantern Way'], intro: 'Lee Novak · owes $20.00', actions: [button('Record a check'), button('Add a credit')] })}<p>${pill('Retired')} <span class="muted">It isn't charged any more. You can still record what is paid.</span></p>`],
        ...loads('this ledger', empty('Nothing has been charged or paid yet.', 'The first dues are $185.00 on Jan 1, 2027.')),
      ] }),
    () => ({ file: 'dues-settings', title: 'Dues and late fees', area: 'board', nav: 'Community settings', role: 'Community Manager, Company Administrator',
      main: settings('Dues and late fees', rule([ask(true), ...fee()]) + monthly),
      states: [
        ['off', 'No late fee', card('Late fees', form({ submit: 'Save late fee', cancel: '', fields: [ask(false)] }))],
        ['saved', 'Saved', alert('Saved. The fee applies to dues charged from Jan 1, 2027. The first one can be charged on Jan 16, 2027.', 'success') + alert('Saved. No late fee is charged any more. Fees already charged stay on the ledgers.', 'success')],
        ['invalid', 'Something to fix', ruleForm([ask(true), ...fee({ days: '90', amount: '0', errors: { days: 'Days must be 1 to 60.', amount: 'The late fee must be $0.01 to $1,000.00, such as 25.00.' } })], { errors: ['Days must be 1 to 60.', 'The late fee must be $0.01 to $1,000.00, such as 25.00.'] })],
        ['refused', "Couldn't save", alert("Couldn't confirm that it was saved. Check your connection, then save again.")],
        ['no-homes', 'No homes yet', card('Monthly dues', `<p>No home has dues yet.</p><p>${link('Go to homes')}</p>`)],
        ['archived', 'An archived community', card('Late fees', '<p>A late fee of $25.00 was charged 15 days after the dues. This community is archived, so nothing is charged.</p>')],
        ...loads('dues and late fees')] }),
  ];
};
