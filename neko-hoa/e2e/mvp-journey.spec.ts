import { expect, test, type APIRequestContext, type Browser, type Page } from '@playwright/test';
import { API, TEST_PASSWORD, emailedToken, postDues } from './helpers/accounts';
import { BOARD_HOME_LANDING, RESIDENT_LANDING, loginAs } from './helpers/auth';
import { TEST_CARD, fillCard, paymentElementFrame } from './helpers/stripe';

/**
 * 045: the MVP's definition of done. A company administrator adds a community and takes it live, owners
 * move in, dues are charged, one is paid by card, and the manager runs the community. Everything below
 * happens in the app. It starts from the company and its first administrator, which every deployment has,
 * and uses no seeded community, home, charge, post or violation.
 *
 * The tests are the chapters of one story and run in order. If one fails, the rest are skipped, and the
 * retry starts again with a new community. The `@mvp` tag is how the Dev deployment picks the suite.
 */
const COMPANY_EMAIL = process.env.PLAYWRIGHT_COMPANY_EMAIL || 'company@nekohoa.dev';
const COMPANY_PASSWORD = process.env.PLAYWRIGHT_COMPANY_PASSWORD || 'Password1!';

const run = `${Date.now()}${Math.floor(Math.random() * 1000)}`;
const NAME = 'E2E Maple Row';
const COMMUNITY = `${NAME} ${run}`;
const MANAGER = `e2e+mvp-manager-${run}@test.dev`;
const PAYER = { email: `e2e+mvp-payer-${run}@test.dev`, firstName: 'Pia', home: '12 Maple Row' };
const NEIGHBOR = { email: `e2e+mvp-neighbor-${run}@test.dev`, firstName: 'Nico', home: '14 Maple Row' };
const NEWS = 'Welcome to Maple Row';
const MEETING = 'First annual meeting';
const VIOLATION = 'Fence panel down';
const NEW_PASSWORD = 'An0ther!Password';

// Communities start in Eastern Time. Due days go up to 28, so at the end of a month no dues can fall due on
// the day a community goes live. Then the manager charges the first month by hand, as they would have to.
const today = new Intl.DateTimeFormat('en-CA', { timeZone: 'America/New_York' }).format(new Date());
const dayOfMonth = Number(today.slice(8));
const duesFallDueToday = dayOfMonth <= 28;
const DUES = duesFallDueToday
  ? `${new Date(`${today}T12:00:00Z`).toLocaleDateString('en-US', { month: 'long', year: 'numeric', timeZone: 'UTC' })} dues`
  : 'First month of dues';

let company: Page;
let manager: Page;
let payer: Page;
let neighbor: Page;
let communityId = '';

async function newPage(browser: Browser): Promise<Page> {
  return (await browser.newContext()).newPage();
}

/** Opens the emailed invitation and signs up from it. */
async function signUpFromInvitation(browser: Browser, request: APIRequestContext, email: string, firstName: string): Promise<Page> {
  const token = await emailedToken(request, email, 'invitationLink');
  const page = await newPage(browser);
  await page.goto(`/invite#t=${token}`);
  await expect(page.getByRole('heading', { level: 1, name: "You're invited" })).toBeVisible();
  await page.getByRole('button', { name: 'Create an account' }).click();
  await page.getByLabel('First name').fill(firstName);
  await page.getByLabel('Last name').fill('Tester');
  await page.getByLabel('Password', { exact: true }).fill(TEST_PASSWORD);
  await page.getByRole('button', { name: 'Create account and accept' }).click();
  return page;
}

async function companyHeaders(request: APIRequestContext): Promise<{ Authorization: string }> {
  const login = await request.post(`${API}/api/v1/auth/login`, { data: { email: COMPANY_EMAIL, password: COMPANY_PASSWORD } });
  expect(login.ok(), `login as ${COMPANY_EMAIL}`).toBeTruthy();
  return { Authorization: `Bearer ${(await login.json()).token}` };
}

async function archive(request: APIRequestContext, headers: { Authorization: string }, id: string): Promise<void> {
  const archived = await request.post(`${API}/api/v1/communities/${id}/archive`, { headers });
  if (!archived.ok()) console.warn(`[mvp] community ${id} was not archived: ${archived.status()}`);
}

/** A run that was cancelled, as when a newer deployment replaces it, couldn't archive its community. Leaves out young ones, which another run may be using. */
async function archiveLeftovers(request: APIRequestContext): Promise<void> {
  const headers = await companyHeaders(request);
  const res = await request.get(`${API}/api/v1/company/communities?status=active&limit=100&search=${encodeURIComponent(NAME)}`, { headers });
  expect(res.ok(), 'list the communities of earlier runs').toBeTruthy();
  for (const { id, communityName } of (await res.json()).items as { id: string; communityName: string }[]) {
    const startedAt = Number(communityName.slice(NAME.length + 1, NAME.length + 14));
    if (communityName.startsWith(`${NAME} `) && Date.now() - startedAt > 15 * 60_000) await archive(request, headers, id);
  }
}

const settings = (section: string) => `/app/company/communities/${communityId}/settings/${section}`;

/** What the home's owner sees as owed on their statement. */
async function expectStatementBalance(page: Page, amount: string): Promise<void> {
  await page.goto('/app/payments/statement');
  await expect(page.getByTestId('statement-balance')).toContainText(amount);
}

test.describe.serial('MVP: a new HOA from sign-up to its first payment', { tag: '@mvp' }, () => {
  test.setTimeout(120_000);

  test.beforeAll(async ({ browser, request }) => {
    await archiveLeftovers(request);
    company = await newPage(browser);
  });

  // Also when a chapter failed: otherwise every run on Dev would leave one more community that the daily
  // dues job charges.
  test.afterAll(async ({ request }) => {
    if (communityId) await archive(request, await companyHeaders(request), communityId);
  });

  test('US1-AS1: a company administrator adds a community, and its manager accepts by email', async ({ browser, request }) => {
    await company.goto('/company/sign-in');
    await company.getByLabel('Email').fill(COMPANY_EMAIL);
    await company.getByLabel('Password', { exact: true }).fill(COMPANY_PASSWORD);
    await company.getByRole('button', { name: 'Sign in' }).click();
    await company.waitForURL('**/app/company/portfolio');

    await company.getByRole('main').getByRole('link', { name: 'Add community' }).click();
    await company.getByLabel('Legal name').fill(`${COMMUNITY} Association, Inc.`);
    await company.getByLabel('Community name').fill(COMMUNITY);
    await company.getByLabel('County').fill('Wake County, NC');
    await company.getByLabel('Formation date').fill('2010-01-15');
    await company.getByLabel('Management start date').fill(today);
    await company.getByRole('button', { name: 'Add community' }).click();
    await company.waitForURL(/\/communities\/[^/]+\/settings\/profile$/);
    communityId = company.url().split('/communities/')[1].split('/')[0];
    await expect(company.getByRole('heading', { level: 1, name: COMMUNITY })).toContainText('Onboarding');
    await expect(company.getByRole('button', { name: 'Mark Active', exact: true })).toHaveAttribute('aria-disabled', 'true');

    await company.getByRole('link', { name: 'Appoint a manager' }).click();
    await company.getByRole('button', { name: 'Appoint a manager' }).click();
    const appoint = company.getByRole('dialog', { name: 'Appoint a Community Manager' });
    await appoint.getByRole('radio', { name: 'Invite someone by email' }).check();
    await appoint.getByLabel('Email address').fill(MANAGER);
    await appoint.getByRole('button', { name: 'Send invitation' }).click();
    await expect(appoint).toBeHidden();

    manager = await signUpFromInvitation(browser, request, MANAGER, 'Morgan');
    await manager.waitForURL(/\/app\/board\//);
    await manager.goto('/app/board/home');
    await expect(manager.getByRole('heading', { level: 1, name: COMMUNITY })).toBeVisible();
    await expect(manager.getByText('There are no homes yet')).toBeVisible();
  });

  test('US1-AS2: homes are imported from a file, owners are invited and the community goes live', async () => {
    const day = duesFallDueToday ? dayOfMonth : 1;
    const csv = [
      'Address,City,State,ZIP,Owner,Second owner,Owner email,Monthly dues,Due day',
      `${PAYER.home},Raleigh,NC,27601,Pia Tester,,${PAYER.email},185.00,${day}`,
      `${NEIGHBOR.home},Raleigh,NC,27601,Nico Tester,,${NEIGHBOR.email},210.50,${day}`,
    ].join('\n');

    await company.goto(settings('homes/import'));
    await company.getByLabel('CSV file').setInputFiles({ name: 'homes.csv', mimeType: 'text/csv', buffer: Buffer.from(csv) });
    await expect(company.getByText('2 homes are ready to add. Nothing is saved yet.')).toBeVisible();
    // The check saved nothing: the homes list, opened beside the preview, is still empty.
    const homesList = await company.context().newPage();
    await homesList.goto(settings('homes'));
    await expect(homesList.getByText(`${COMMUNITY} has no homes yet.`)).toBeVisible();
    await expect(homesList.getByRole('link', { name: PAYER.home, exact: true })).toHaveCount(0);
    await expect(homesList.getByRole('link', { name: NEIGHBOR.home, exact: true })).toHaveCount(0);
    await homesList.close();
    await company.getByRole('button', { name: 'Add 2 homes' }).click();
    await expect(company.getByRole('link', { name: PAYER.home, exact: true })).toBeVisible();
    await expect(company.getByRole('link', { name: NEIGHBOR.home, exact: true })).toBeVisible();

    await company.goto(settings('profile'));
    await company.getByRole('button', { name: 'Invite owners' }).click();
    await company.getByRole('dialog').getByRole('button', { name: 'Invite owners' }).click();
    await expect(company.getByText(`2 owners will be invited when ${COMMUNITY} is marked Active.`)).toBeVisible();

    await company.getByRole('button', { name: 'Mark Active', exact: true }).click();
    const dialog = company.getByRole('dialog', { name: `Mark ${COMMUNITY} Active?` });
    await dialog.getByRole('button', { name: 'Mark community Active' }).click();
    await expect(company.getByText(`${COMMUNITY} is now Active.`, { exact: false })).toBeVisible();
    await expect(company.getByRole('heading', { level: 1, name: COMMUNITY })).toContainText('Active');
  });

  test('US2-AS1: each owner signs up from their invitation and lands on their own home', async ({ browser, request }) => {
    payer = await signUpFromInvitation(browser, request, PAYER.email, PAYER.firstName);
    await payer.waitForURL(RESIDENT_LANDING);
    await expect(payer.locator('.shell__strip')).toContainText(PAYER.home);

    neighbor = await signUpFromInvitation(browser, request, NEIGHBOR.email, NEIGHBOR.firstName);
    await neighbor.waitForURL(RESIDENT_LANDING);
    await expect(neighbor.locator('.shell__strip')).toContainText(NEIGHBOR.home);

    await expectStatementBalance(payer, '$0.00');
    await expectStatementBalance(neighbor, '$0.00');
  });

  test('US2-AS2: dues are charged once, and each owner sees their own', async ({ request }) => {
    await postDues(request);
    if (!duesFallDueToday) {
      for (const [home, amount] of [[PAYER.home, '185.00'], [NEIGHBOR.home, '210.50']]) {
        await manager.goto('/app/board/balances');
        await manager.getByRole('button', { name: /^All · / }).click();
        await manager.getByRole('link', { name: home, exact: true }).click();
        await manager.getByRole('button', { name: 'Add a charge' }).click();
        await manager.getByLabel('Amount').fill(amount);
        await manager.getByLabel('Description').fill(DUES);
        await manager.getByLabel('Reason').fill('The community went live after the last due day of the month.');
        await manager.getByRole('button', { name: 'Add charge' }).click();
        await expect(manager.getByText(`A $${amount} charge was added to ${home}.`)).toBeVisible();
      }
    }
    await postDues(request);

    for (const [page, amount] of [[payer, '$185.00'], [neighbor, '$210.50']] as const) {
      await expectStatementBalance(page, amount);
      const line = page.getByRole('row').filter({ hasText: DUES });
      await expect(line).toHaveCount(1);
      await expect(line).toContainText(amount);
    }
  });

  test('US2-AS3: an owner pays by card, gets a receipt and owes nothing', async () => {
    await payer.goto('/app/payments/one-time');
    await expect(payer.locator('[data-preset="current"]')).toContainText('$185.00');
    await payer.locator('[data-preset="current"]').click();
    await payer.getByRole('button', { name: /Continue/ }).click();
    await fillCard(await paymentElementFrame(payer));
    // DIAGNOSTIC, removed before merge: why does this click not lead to the review?
    const look = async (when: string) => console.log(`[diag] ${when}`, JSON.stringify(await payer.evaluate(() => ({
      events: (window as any).__diag, buttons: [...document.querySelectorAll('button.btn--primary')].map(b => [b.textContent?.trim(), (b as HTMLButtonElement).disabled, Math.round(b.getBoundingClientRect().top)]),
      frames: [...document.querySelectorAll('ngx-stripe-payment iframe')].map(f => Math.round(f.getBoundingClientRect().height)),
      titles: [...document.querySelectorAll('.section-title,[role=alert]')].map(t => t.textContent?.trim()),
    }))));
    await payer.evaluate(() => {
      const seen: unknown[] = (window as any).__diag = [];
      for (const type of ['mousedown', 'mouseup', 'click'])
        document.addEventListener(type, e => seen.push([type, (e.target as HTMLElement).tagName, (e.target as HTMLElement).textContent?.trim().slice(0, 20), Math.round((e as MouseEvent).clientY),
          Math.round(document.querySelector('button.btn--primary')!.getBoundingClientRect().top)]), true);
    });
    await look('before');
    await payer.getByRole('button', { name: /Continue/ }).click();
    await payer.waitForTimeout(3000);
    await look('after one click');
    if (!await payer.getByTestId('summary-amount').isVisible()) {
      await payer.getByRole('button', { name: /Continue/ }).click({ timeout: 5000 }).catch(e => console.log('[diag]', String(e).slice(0, 600)));
      await payer.waitForTimeout(2000);
      await look('after two clicks');
    }
    await expect(payer.getByTestId('summary-amount')).toHaveText('$185.00');
    await payer.getByRole('button', { name: /Submit payment/ }).click();
    await payer.waitForTimeout(8000);
    await look('after submit');

    const receipt = payer.getByTestId('receipt');
    await expect(receipt).toContainText('Payment submitted!', { timeout: 30_000 });
    await expect(receipt.getByTestId('confirmation-number')).toHaveText(/\S/);
    await expect(receipt).toContainText('4242');
    await expect(receipt).not.toContainText(TEST_CARD);

    await expectStatementBalance(payer, '$0.00');
    await expect(payer.getByRole('row').filter({ hasText: 'Online Payment' })).toContainText('$185.00');
    await payer.getByTestId('tab-payments').click();
    await expect(payer.getByTestId('txn-row')).toHaveCount(1);
    await expect(payer.getByTestId('txn-row')).toContainText('Succeeded');

    // The neighbor's home isn't touched, and the manager sees who paid.
    await expectStatementBalance(neighbor, '$210.50');
    await manager.goto('/app/board/balances');
    await manager.getByRole('button', { name: /^All · / }).click();
    await expect(manager.getByRole('row').filter({ hasText: PAYER.home })).toContainText('$0.00');
    await expect(manager.getByRole('row').filter({ hasText: NEIGHBOR.home })).toContainText('$210.50');
  });

  test('US3-AS1: the manager posts an announcement and an event, and residents read them', async () => {
    await manager.goto('/app/board/posts');
    await manager.getByRole('link', { name: 'Write an announcement' }).click();
    await manager.getByLabel('Title').fill(NEWS);
    await manager.getByLabel('Message').fill('Your new site is open.');
    await manager.getByRole('button', { name: 'Publish' }).click();
    await expect(manager.getByText(`“${NEWS}” is published.`)).toBeVisible();

    await manager.getByRole('link', { name: 'Add an event' }).click();
    await manager.getByLabel('Title').fill(MEETING);
    await manager.getByLabel('Starts').fill(`${new Date(Date.now() + 10 * 86_400_000).toISOString().slice(0, 10)}T19:00`);
    await manager.getByLabel('Place').fill('Clubhouse');
    await manager.getByRole('button', { name: 'Publish' }).click();
    await expect(manager.getByText(`“${MEETING}” is published.`)).toBeVisible();

    await neighbor.goto('/app/community/announcements');
    await expect(neighbor.getByRole('article')).toHaveCount(1);
    await expect(neighbor.getByRole('article', { name: NEWS })).toContainText('Your new site is open.');
    await neighbor.goto('/app/community/calendar');
    await neighbor.getByRole('button', { name: 'Timeline' }).click();
    await expect(neighbor.getByText(MEETING)).toBeVisible();
  });

  test('US3-AS2: the manager records a violation, its owner replies, and it is closed', async () => {
    await manager.goto('/app/board/home');
    await manager.getByRole('link', { name: 'Violations', exact: true }).click();
    await manager.getByRole('link', { name: 'Record a violation' }).click();
    await manager.getByRole('combobox', { name: 'Home' }).fill(NEIGHBOR.home);
    await manager.getByRole('option', { name: new RegExp(`^${NEIGHBOR.home}`) }).click();
    await manager.getByLabel('Fix by').fill(new Date(Date.now() + 10 * 86_400_000).toISOString().slice(0, 10));
    await manager.getByLabel('Title').fill(VIOLATION);
    await manager.getByLabel('Rule cited').fill('CC&R 7.3');
    await manager.getByLabel('What you saw').fill('One panel is down.');
    await manager.getByRole('button', { name: /^Record/ }).click();
    await expect(manager.getByRole('heading', { level: 1, name: VIOLATION })).toBeVisible();

    await neighbor.goto('/app/community/violations');
    await neighbor.getByRole('link', { name: VIOLATION }).click();
    await neighbor.getByLabel('Message').fill('The panel is back up.');
    await neighbor.getByRole('radio', { name: /Yes, it is fixed/ }).check();
    await neighbor.getByRole('button', { name: 'Send reply' }).click();
    await expect(neighbor.getByText('Your reply was sent to your Community Manager.')).toBeVisible();

    await manager.reload();
    await expect(manager.getByText('The panel is back up.')).toBeVisible();
    await manager.getByRole('button', { name: 'Close violation' }).click();
    await manager.getByRole('dialog').getByRole('button', { name: 'Close violation' }).click();
    await expect(manager.getByRole('button', { name: 'Reopen' })).toBeVisible();
    await neighbor.reload();
    await expect(neighbor.getByText(/This violation was closed on/)).toBeVisible();

    // It is the neighbor's alone.
    await payer.goto('/app/community/violations');
    await expect(payer.getByText('Your home has no violations.')).toBeVisible();
  });

  test('US4-AS1: a resident who is locked out chooses a new password by email and is back in their home', async ({ browser, request }) => {
    // Ten wrong passwords lock the account (017). Then the right one is refused too.
    const signIn = (password: string) => request.post(`${API}/api/v1/auth/login`, { data: { email: PAYER.email, password } });
    for (let attempt = 0; attempt < 10; attempt++) expect((await signIn('Wr0ng!Password')).status()).toBe(401);
    expect((await signIn(TEST_PASSWORD)).status(), 'the right password while locked out').toBe(401);

    const page = await newPage(browser);
    await page.goto('/login');
    await page.getByRole('link', { name: 'Forgot password' }).click();
    await page.getByLabel('Email').fill(PAYER.email);
    await page.getByRole('button', { name: 'Send the link' }).click();
    await expect(page.getByRole('heading', { name: 'Check your email' })).toBeVisible();

    await page.goto(`/reset-password#t=${await emailedToken(request, PAYER.email, 'resetLink')}`);
    await page.getByLabel('New password', { exact: true }).fill(NEW_PASSWORD);
    await page.getByLabel('New password again').fill(NEW_PASSWORD);
    await page.getByRole('button', { name: 'Save new password' }).click();
    await expect(page.getByText('Your password was changed.')).toBeVisible();

    await loginAs(page, PAYER.email, NEW_PASSWORD);
    await expect(page.locator('.shell__strip')).toContainText(PAYER.home);
  });
});
