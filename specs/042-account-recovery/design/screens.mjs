// 042: account recovery. `npm run artboards -- ../specs/042-account-recovery/design` (from neko-hoa/)
// turns each one into design/artboards/<file>.html. People, homes and communities are invented.

export default kit => {
  const { alert, button, card, esc, field, form, header, link } = kit;

  const primary = label => button(label, { kind: 'primary' });
  const brand = '<div class="shell__logo"><span class="logo-mark"></span><span class="hand" style="font-size:22px;font-weight:700">NekoHOA</span></div>';
  const title = text => `<h1 class="page-title">${text}</h1>`;
  const section = text => `<h3 class="section-title">${text}</h3>`;
  const RULES = 'At least 8 characters, with an uppercase letter, a lowercase letter, a number and a symbol.';
  const SHORT = 'Use at least 8 characters.';
  const MISMATCH = "The passwords don't match.";
  const OFFLINE = "Couldn't save. Check your connection and try again.";
  const BUSY = 'Too many requests. Wait a few minutes, then try again.';

  // ── forgot ─────────────────────────────────────────────────────────────────
  const email = (error = '', value = 'maya@example.com') => field('Email', { type: 'email', value, wide: true, error });
  const ask = options => form({ submit: 'Send the link', cancel: '', fields: [email()], ...options }).replace('Saving…', 'Sending…');
  const back = `<p>${link('Back to sign in')}</p>`;

  // ── new password ───────────────────────────────────────────────────────────
  const password = (label, error = '', help = '') => field(label, { type: 'password', wide: true, error, help });
  const show = '<label class="dlg-radio edit-form__wide"><input type="checkbox"><span>Show passwords</span></label>';
  const note = text => `<p class="edit-form__wide">${esc(text)}</p>`;
  const AFTER_RESET = 'Saving signs you out on all your devices, and disconnects any AI app you connected.';
  const AFTER_CHANGE = "You'll stay signed in here. You'll be signed out on your other devices, and any AI app you connected is disconnected.";
  const pair = (first = '', second = '') => [password('New password', first, RULES), password('New password again', second), show];
  const choose = (options = {}, first = '', second = '') => `<p>For <b>maya@example.com</b></p>${form({ submit: 'Save new password', cancel: '', fields: [...pair(first, second), note(AFTER_RESET)], ...options })}${back}`;
  const broken = (why, { heading = "This link doesn't work any more", extra = '' } = {}) => `${section(heading)}<p>${why}</p>${extra}${primary('Send me a new link')}${back}`;

  // ── change ─────────────────────────────────────────────────────────────────
  const change = (options = {}, wrong = '', first = '', second = '') =>
    form({ submit: 'Change password', cancel: '', fields: [password('Current password', wrong), `<p class="edit-form__wide">${link('Forgot your current password?')}</p>`, ...pair(first, second), note(AFTER_CHANGE)], ...options });
  const menu = `<div style="display:flex;justify-content:flex-end"><ul role="menu" aria-label="Your account" style="list-style:none;min-width:220px;background:var(--paper);border:1.5px solid var(--ink);border-radius:10px;padding:4px">
      <li role="none" style="padding:8px 10px;border-bottom:1px solid var(--line)"><b>Maya Okafor</b><br><span class="muted">maya@example.com</span></li>
      <li role="none"><a role="menuitem" href="#" style="display:block;padding:10px;color:var(--ink);background:var(--lav);border-radius:8px">Password</a></li>
      <li role="none"><button type="button" role="menuitem" style="display:block;width:100%;text-align:left;padding:10px;border:none;background:transparent;font:inherit;color:var(--ink)">Sign out</button></li></ul></div>`;

  return [
    () => ({ file: 'forgot-password', title: 'Forgot your password', area: 'public', role: 'Anyone, signed out',
      main: `<div class="card">${brand}${title('Forgot your password?')}<p>Enter the email you sign in with. We'll send you a link to choose a new password.</p>${ask()}${back}</div>`,
      states: [
        ['sent', 'Sent (the same answer for every email)', `${section('Check your email')}${alert('If maya@example.com has an account, a link is on its way. It works for 1 hour.', 'success')}<p>No email after a few minutes? Check your spam folder, and that this is the email you sign in with. If you can't open that mailbox any more, ask the person who manages your community.</p><div class="edit-form__actions">${button('Send it again')}${button('Use a different email')}</div>${back}`],
        ['saving', 'Sending', ask({ saving: true })],
        ['invalid', 'Something to fix', ask({ errors: ['Enter a valid email address.'], fields: [email('Enter a valid email address.', 'maya@')] })],
        ['refused', 'Too many requests', ask({ refusal: BUSY })],
        ['offline', 'No connection', ask({ refusal: "Couldn't send the request. Check your connection and try again." })],
      ] }),
    () => ({ file: 'reset-password', title: 'Choose a new password', area: 'public', role: 'Anyone with a link that works',
      main: `<div class="card">${brand}${title('Choose a new password')}${choose()}</div>`,
      states: [
        ['loading', 'Checking the link', '<p role="status">Checking your link…</p>'],
        ['saved', 'Saved', `${alert('Your password was changed. You were signed out on all your devices.', 'success')}<p>Sign in with your new password.</p>${primary('Sign in')}`],
        ['saving', 'Saving', choose({ saving: true })],
        ['invalid', 'Something to fix', choose({ errors: [SHORT, MISMATCH] }, SHORT, MISMATCH)],
        ['used', 'The link was used', broken('It was already used, or your password was changed after we sent it.', { extra: '<p>If you already chose a new password, sign in with it.</p>' })],
        ['expired', 'The link is too old', broken('It is more than 1 hour old.')],
        ['unknown', 'Not a link we sent', broken('Open the link from your email again, or ask for a new one.', { heading: "This link doesn't work" })],
        ['refused', 'Too many requests', choose({ refusal: BUSY })],
        ['error', "Couldn't check the link", `${alert("Couldn't check your link. Check your connection and try again.")}${button('Try again')}`],
        ['offline', 'No connection while saving', choose({ refusal: OFFLINE })],
      ] }),
    () => ({ file: 'change-password', title: 'Change your password', area: 'resident', nav: '', role: 'Everyone who is signed in',
      main: `${header('Password', { intro: 'You sign in as maya@example.com.' })}${card('Change your password', change())}`,
      states: [
        ['menu', 'The account menu, open under the initials', menu],
        ['saved', 'Saved', alert('Your password was changed. You were signed out on your other devices, and any AI app you connected was disconnected.', 'success')],
        ['saving', 'Saving', change({ saving: true })],
        ['invalid', 'Something to fix', change({ errors: ["That isn't your current password."] }, "That isn't your current password.")],
        ['refused', 'Too many wrong passwords', change({ refusal: 'Too many wrong passwords. Wait 30 minutes, or choose “Forgot your current password?” to get a link by email.' })],
        ['offline', 'No connection', change({ refusal: OFFLINE })],
      ] }),
  ];
};
