// 044: the board home and My communities. `npm run artboards -- ../specs/044-board-overview/design`
// (from neko-hoa/) turns each one into design/artboards/<file>.html. Communities and people are invented.

export default kit => {
  const { button, card, cols, denied, empty, esc, facts, header, link, list, loadError, loading, pill } = kit;

  const help = label => `<button type="button" class="metric-help" aria-label="What does ${esc(label)} mean?">?</button>`;
  const tile = (label, value, note, action) => `<div class="metric-tile">
      <div class="metric-tile__head"><span>${esc(label)}</span>${help(label)}</div>
      <b>${esc(value)}</b>${note ? `<p class="muted">${esc(note)}</p>` : ''}${action ? link(action) : ''}</div>`;
  const tiles = (...t) => `<div class="metric-tiles">${t.join('')}</div>`;
  const numbers = rows => `<table class="metric-table"><thead class="sr-only"><tr><th scope="col">Measure</th><th scope="col">Value</th><th scope="col">Meaning</th></tr></thead>
    <tbody>${rows.map(([label, value, note, linked]) => `<tr><th scope="row">${linked ? link(label) : esc(label)}${note ? `<br><span class="muted">${esc(note)}</span>` : ''}</th><td class="metric-table__value">${value === null ? '<span class="muted">Not available</span>' : esc(value)}</td><td class="metric-table__help">${help(label)}</td></tr>`).join('')}</tbody></table>`;
  const glossary = (target, others) => `<aside class="metric-glossary" role="dialog" aria-label="What the numbers mean">
      <div class="metric-tile__head"><b>What the numbers mean</b>${button('Close', { name: 'Close the definitions' })}</div>
      <dl><div class="metric-glossary__target"><dt>${esc(target[0])}</dt><dd>${esc(target[1])}</dd></div>${others.map(([t, d]) => `<div><dt>${esc(t)}</dt><dd>${esc(d)}</dd></div>`).join('')}</dl></aside>`;

  const styles = `<style>
    .metric-tiles{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(190px,100%),1fr));gap:12px}
    .metric-tile{border:1.5px solid var(--line);border-radius:12px;padding:12px 14px;display:flex;flex-direction:column;gap:4px;align-items:flex-start}
    .metric-tile>b{font-size:24px}.metric-tile__head{display:flex;align-items:center;justify-content:space-between;gap:8px;width:100%}
    .metric-help{width:32px;height:32px;flex:none;border-radius:50%;border:1.5px solid var(--ink-mute);background:var(--paper);color:var(--ink-soft);font:600 12px inherit;cursor:pointer}
    .metric-table{width:100%;border-collapse:collapse}.metric-table tbody th,.metric-table td{padding:9px 0;border-bottom:1px solid var(--line-soft);vertical-align:middle}.metric-table tbody tr:last-child>*{border-bottom:0}
    .metric-table tbody th{text-align:left;font-weight:500}.metric-table__value{text-align:right;font-weight:600;font-size:15px;padding-left:12px!important;white-space:nowrap}.metric-table__help{width:40px;text-align:right}
    .metric-glossary{background:var(--lav);border-radius:12px;padding:14px;margin-bottom:10px;display:grid;gap:10px}.metric-glossary dl{display:grid;gap:8px}.metric-glossary dt{font-weight:600}
    .metric-glossary dl>div{padding:10px;border:1.5px solid transparent;border-radius:10px}.metric-glossary dl>.metric-glossary__target{background:var(--paper);border-color:var(--violet)}
    @media(max-width:600px){.metric-tiles{grid-template-columns:minmax(0,1fr);gap:8px}.metric-tile{display:grid;grid-template-columns:minmax(0,1fr) auto;gap:2px 12px;padding:8px 12px}.metric-tile__head{grid-column:1/-1}.metric-tile>b{grid-column:2;grid-row:2/span 2;align-self:center}.metric-tile>p,.metric-tile>a{grid-column:1;justify-self:start}}
    .metric-title{display:flex;align-items:center;gap:10px;flex-wrap:wrap}</style>`;

  const OWING = tile('Homes that owe money', '3', '$1,025.00 in total', 'See balances');
  const ATTENTION = tiles(
    tile('Overdue violations', '1', '', 'See violations'), tile('Reported fixed by the owner', '2', '', 'See violations'),
    tile('Open applications', '2', 'The earliest is due Jan 5, 2027', 'See applications'), OWING);
  const WORK = [['Payments received', '128'], ['Late fees charged', '3'], ['Violations recorded', '2'], ['Violations closed', '4'], ['Applications decided', '1'], ['Announcements published', '2']];
  const COMMUNITY = [
    ['Dues collected this month', '96%', 'January: $25,040.00 of $26,085.00'], ['Dues collected last month', '99%', 'December: $25,900.00 of $26,085.00'],
    ['Homes more than 30 days late', '1%', '2 of 141 homes · $1,005.00', true], ['Homes more than 60 days late', 'Under 1%', '1 of 141 homes · $370.00', true],
    ['Homes on autopay', '61%', '86 of 141 homes'], ['Homes with a resident account', '79%', '112 of 141 homes'], ['Open violations', '4', '', true]];
  const profile = (county, formed) => [['Legal name', 'Willow Bend Homeowners Association, Inc.'], ['County', county], ['Formed', formed], ['Managed since', 'Mar 1, 2021'], ['Community ID', '<span class="mono" style="overflow-wrap:anywhere">8f3c1e7a-42d9-4b60-9a15-c7e0b2d84f31</span>']];
  const about = (rows, { edit = '', text = '' } = {}) => `<section class="card"><div class="metric-tile__head"><h2 class="section-title">About this community</h2>${edit}</div>${text ? `<p style="max-width:72ch;margin-bottom:12px">${text}</p>` : ''}${facts(rows)}</section>`;
  const ABOUT = about(profile('Wake', 'Jun 3, 2004'), { text: 'Single-family homes around Willow Pond, with a pool, a playground and two miles of walking trails.' });
  const MISSING = '<span class="muted">Not added yet</span>';

  const vote = card('Needs your vote', `<p>${link('ARC-1042')} · Fence replacement, 29 Lantern Way · due Jan 5, 2027</p>`);

  return [
    () => ({ file: 'board-home', title: 'Community home', area: 'board', nav: 'Community Home', role: 'Community Manager, Board Member, Accountant',
      main: `${styles}${header('Willow Bend', { intro: '141 homes' })}${vote}
        ${card('Needs attention', ATTENTION)}
        ${cols(card('Community numbers', numbers(COMMUNITY)), card('Done in the last 30 days', numbers(WORK)))}${ABOUT}`,
      states: [
        ['meaning', 'What a number means (opens over the right side of the page, or all of a phone)', glossary(['Homes more than 30 days late', "Homes with a charge that is more than 30 days old and isn't paid in full. The dollar amount is what they still owe on those charges. Retired homes aren't counted."],
          [['Homes more than 60 days late', "Homes with a charge that is more than 60 days old and isn't paid in full. The dollar amount is what they still owe on those charges. Retired homes aren't counted."], ['Homes on autopay', "Homes with automatic payments turned on. Retired homes aren't counted."]])],
        ['quiet', 'Nothing is waiting', card('Needs attention', '<p>Nothing is waiting.</p>' + tiles(tile('Overdue violations', '0', '', 'See violations'), tile('Reported fixed by the owner', '0', '', 'See violations'), tile('Open applications', '0', '', 'See applications'), tile('Homes that owe money', '0', '', 'See balances')))],
        ['partial', "Some numbers can't be worked out", card('Community numbers', numbers([['Dues collected this month', null, 'No dues were charged for January.'], ['Dues collected last month', '99%', 'December: $25,900.00 of $26,085.00'], ['Homes on autopay', null, 'Something went wrong. Try again later.']]))],
        ['accountant', 'As an Accountant', card('Needs attention', tiles(OWING)) + card('Community numbers', numbers(COMMUNITY.slice(0, 6))) + card('Done in the last 30 days', numbers([WORK[0], WORK[1], WORK[5]]))],
        ['empty', 'No homes yet', `<div class="metric-title"><h3 class="section-title">Cedar Point</h3>${pill('Onboarding')}</div>${empty('There are no homes yet.', 'The numbers about dues, violations and residents start once homes are added.', [button('Go to homes', { kind: 'primary' })])}`],
        ['incomplete', 'Profile not complete, as a Community Manager', about(profile(MISSING, MISSING), { edit: link('Edit the profile') })],
        ['loading', 'Loading', card('Community numbers', loading('community numbers'))],
        ['error', "Couldn't load one section", card('Community numbers', loadError('community numbers'))],
        ['denied', 'Not allowed', denied()]] }),

    () => {
      const columns = [{ label: 'Community' }, { label: 'Your role' }, { label: 'Status' }];
      return { file: 'my-communities', title: 'My communities', area: 'board', nav: '', place: 'My communities', role: 'Anyone who serves in two or more communities',
        main: header('My communities', { intro: 'Choose the one you want to work in.' }) + list({ title: 'Communities', noun: 'communities', columns, total: 3, rows: [
          [link('Cedar Point'), 'Community Manager', pill('Onboarding')], [link('Harbor Row'), 'Board Member, Community Manager', pill('Active', 'ok')], [link('Willow Bend'), 'Board Member', pill('Active', 'ok')]] }),
        states: [['loading', 'Loading', loading('your communities')], ['error', "Couldn't load", loadError('your communities')],
          ['empty', 'None', empty("You don't serve in any community.", 'If you think you should, ask the person who manages your community.')], ['denied', 'Not allowed', denied()]] };
    },
  ];
};
