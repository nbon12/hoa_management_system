// 043: notification settings. `npm run artboards -- ../specs/043-notification-settings/design` (from neko-hoa/)
// turns each one into design/artboards/<file>.html. People, homes and communities are invented.

export default kit => {
  const { alert, button, card, esc, field, form, header, link, loadError, loading } = kit;

  const primary = label => button(label, { kind: 'primary' });
  const brand = '<div class="shell__logo"><span class="logo-mark"></span><span class="hand" style="font-size:22px;font-weight:700">NekoHOA</span></div>';

  // ── settings ───────────────────────────────────────────────────────────────
  const BOX = 'display:flex;gap:10px;align-items:flex-start;min-height:44px;padding:4px 0';
  const toggle = ([label, help, on, note = '']) => `<li><label style="${BOX}"><input type="checkbox" style="width:20px;height:20px;flex:none"${on ? ' checked' : ''}><span>${esc(label)}<br><span class="field-help">${esc(help)}</span></span></label>${note}</li>`;
  const toggles = items => `<ul style="list-style:none;display:grid;gap:8px">${items.map(toggle).join('')}</ul>`;
  const place = (title, role, body) => card(title, `<p class="muted" style="margin:4px 0 12px">${esc(role)}</p>${body}`);
  const under = (text, kind = '') => `<p role="${kind === 'error' ? 'alert' : 'status'}" class="${kind === 'error' ? 'field-error' : 'field-help'}" style="padding-left:30px">${esc(text)}</p>`;

  const news = (note = '') => toggles([
    ['Announcements', 'News from your community.', true],
    ['Events', 'A new event on the calendar.', false, note],
    ['Architectural request received', 'Confirms that we got your request.', true],
  ]);
  const WRONG = 'Enter the number with its country code, such as +19195551234.';
  const phone = (error = '', value = '') => field('Mobile number', { type: 'tel', value, error, wide: true, help: 'With the country code, such as +19195551234.' });
  const consent = '<div class="field-help edit-form__wide"><p>By choosing “Turn on texts”: I agree to receive SMS payment alerts from NekoHOA. Msg & data rates may apply. Reply STOP to opt out.</p><p>Did you reply STOP to us before? Then text START to the same number first.</p></div>';
  const texts = (options = {}, error = '', value = '') => form({ submit: 'Turn on texts', fields: [phone(error, value), consent], ...options });
  const payments = textRow => `<div style="display:grid;gap:8px;margin-top:20px"><h3 class="section-title">Failed payments · 12 Lantern Way</h3>
    <p class="field-help">When auto-pay fails or the bank returns a payment. There is one setting for the home: if you change it, it changes for everyone who lives there.</p>
    ${toggles([['By email', 'Goes to the owner, maya@example.com.', true]])}${textRow}</div>`;
  const textRow = (state, action) => `<div style="display:flex;flex-wrap:wrap;gap:12px;align-items:center;min-height:44px"><p style="flex:1"><b>By text: ${state}</b><br><span class="field-help">Goes to one mobile number for the home. It also gets the amount before auto-pay takes it.</span></p>${action}</div>`;
  const textsOff = textRow('off', button('Set up texts'));
  const textsOn = textRow('on, to +19195551234', button('Turn off texts'));

  const always = items => card('Always on', `<p class="field-help" style="margin:4px 0 12px">You can't turn these off.</p><ul style="display:grid;gap:8px;padding-left:18px">${items.map(([what, why]) => `<li><b>${esc(what)}.</b> ${esc(why)}</li>`).join('')}</ul>`);
  const SIGN_IN = ['Sign-in, passwords and invitations', 'They keep your account safe.'];
  const residentAlways = [
    ['Receipts, and the amount before auto-pay takes it', 'They are your record of the payment.'],
    ['Violations at your home', 'They ask you to act.'],
    ['Decisions on your architectural requests', "They are the board's official answer."],
    ["Changes to an event you're going to", 'So that you know in time.'],
    ['You leave a home, auto-pay ends, or your community leaves NekoHOA', 'Your access or payments change.'],
    SIGN_IN,
  ];
  const resident = (note = '', row = textsOff) => place('Willow Bend', 'You live here', `${news(note)}${payments(row)}`);
  const board = place('Harbor Row', 'You are on the board', toggles([
    ['Decision due soon', "An architectural application is close to its due date and isn't decided.", true],
    ['Application ran out of time', 'Its review period ended without a decision.', true],
  ]));
  const head = header('Notification settings', { intro: 'Emails go to maya@example.com. Changes are saved as you make them.' });

  // ── from an email ──────────────────────────────────────────────────────────
  const panel = (title, body, level = 2) => `<div class="card" style="display:grid;gap:14px;max-width:420px;padding:24px">${brand}<h${level} class="page-title">${title}</h${level}>${body}</div>`;
  const all = `<p>${link('See all your notification settings')} (you need to sign in)</p>`;
  const ASK = 'Turn off these emails?';
  const ask = (action = primary('Turn off these emails'), refusal = '') => `${refusal ? alert(refusal) : ''}<p>You won't get emails about <b>Announcements</b> from <b>Willow Bend</b> any more. Your other emails don't change.</p>${action}${all}`;

  return [
    () => ({ file: 'notification-settings', title: 'Notification settings', area: 'resident', nav: '', role: 'Everyone who is signed in. Each person sees a card for each place and role they have',
      main: `${head}${resident()}${board}${always(residentAlways)}`,
      states: [
        ['saved', 'Saved', resident(under('✓ Saved'))],
        ['refused', "Couldn't save", resident(under("⚠ Couldn't save. This is still off. Check your connection and try again.", 'error'))],
        ['denied', 'The role ended while the page was open', place('Harbor Row', 'You are on the board', '<p role="status">You no longer have this role, so you won\'t get these emails.</p>')],
        ['texts-setup', 'Setting up texts', resident('', textRow('off', '') + texts())],
        ['texts-invalid', 'A wrong mobile number', texts({ errors: [WRONG] }, WRONG, '919 555 1234')],
        ['texts-on', 'Texts are on', resident('', textsOn)],
        ['manager', 'For a Community Manager', place('Willow Bend', 'You manage it', toggles([['Replies about violations', 'An owner answered, or says it is fixed.', true]]))],
        ['company', 'For a Company Administrator', place('Tidewater Management', 'You are a Company Administrator', toggles([['Community added', "It waits for an administrator to mark it Active.", true]])) + always([['Somebody was made an administrator in recovery mode', 'Check that you expected it.'], SIGN_IN])],
        ['empty', 'Nothing to turn off', `<p>You don't get any emails that you can turn off.</p>${always([SIGN_IN])}`],
        ['loading', 'Loading', loading('your settings')],
        ['error', "Couldn't load", loadError('your settings')],
      ] }),
    () => ({ file: 'unsubscribe', title: 'Turn off these emails', area: 'public', role: 'Anyone with a link from an email',
      main: panel(ASK, ask(), 1),
      states: [
        ['loading', 'Checking the link', panel('Checking your link', '<p role="status">One moment…</p>')],
        ['saving', 'Saving', panel(ASK, ask(button('Turning off…', { kind: 'primary', disabled: true })))],
        ['saved', 'Turned off', panel('These emails are off', `<p role="status">You won't get emails about <b>Announcements</b> from <b>Willow Bend</b> any more. You can turn them on again in your settings.</p>${all}`)],
        ['already', 'Already off', panel('These emails are already off', `<p>You don't get emails about <b>Announcements</b> from <b>Willow Bend</b>. You can turn them on again in your settings.</p>${all}`)],
        ['denied', 'Not a link we sent', panel("This link doesn't work", `<p>Open the link from your email again, or turn the emails off in your settings.</p>${all}`)],
        ['error', "Couldn't check the link", panel("Couldn't check your link", `<p role="alert">Check your connection and try again.</p>${button('Try again')}`)],
        ['offline', 'No connection while saving', panel(ASK, ask(undefined, "Couldn't turn them off. Check your connection and try again."))],
      ] }),
  ];
};
