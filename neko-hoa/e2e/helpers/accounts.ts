import { expect, type APIRequestContext } from '@playwright/test';

export const API = process.env.PLAYWRIGHT_API_URL || 'http://localhost:5212';
export const TEST_PASSWORD = 'Password1!';
const SECRET = process.env.PLAYWRIGHT_SCHEDULER_SECRET || 'dev-scheduler-shared-secret-placeholder';
const COMPANY_EMAIL = process.env.PLAYWRIGHT_COMPANY_EMAIL || 'company@nekohoa.dev';
const COMPANY_PASSWORD = process.env.PLAYWRIGHT_COMPANY_PASSWORD || 'Password1!';
const COMMUNITY = process.env.PLAYWRIGHT_RESIDENT_COMMUNITY || 'Sakura Heights HOA';
// The 017 registration journey claims this home, so it must stay unclaimed.
const REGISTRATION_HOME = '3 Sakura Drive';

/** The newest link the API emailed to `email`, from the gated dev vault, as the token behind its `#t=`. */
export async function emailedToken(request: APIRequestContext, email: string, kind: 'invitationLink' | 'resetLink' | 'unsubscribeLink'): Promise<string> {
  for (let attempt = 0; attempt < 20; attempt++) {
    const res = await request.get(`${API}/api/v1/e2e/auth-codes?contact=${encodeURIComponent(email)}`,
      { headers: { 'X-Scheduler-Secret': SECRET } });
    const link = res.ok() ? (await res.json())[kind] as string | null : null;
    if (link) return new URL(link, 'http://localhost').hash.replace(/^#t=/, '');
    await new Promise(r => setTimeout(r, 500));
  }
  throw new Error(`No ${kind} in the dev vault for ${email}`);
}

/** Runs the job that charges dues, which Cloud Scheduler calls three times a day. It charges only what is due and not charged yet. */
export async function postDues(request: APIRequestContext): Promise<void> {
  const res = await request.post(`${API}/api/v1/payments/jobs/post-dues`, { headers: { 'X-Scheduler-Secret': SECRET } });
  expect(res.status(), 'post the dues').toBe(200);
}

/**
 * A new resident of a seeded home, for a test that changes the account: the company administrator
 * invites them and they sign up from the link. The global setup's cleanup removes them on the next run.
 */
export async function provisionResident(request: APIRequestContext, tag: string, name: string) {
  const email = `e2e+${tag}-${Date.now()}${Math.floor(Math.random() * 1000)}@test.dev`;
  const login = await request.post(`${API}/api/v1/auth/login`, { data: { email: COMPANY_EMAIL, password: COMPANY_PASSWORD } });
  expect(login.ok(), `login as ${COMPANY_EMAIL}`).toBeTruthy();
  const adminHeaders = { Authorization: `Bearer ${(await login.json()).token}` };

  const communities = await request.get(
    `${API}/api/v1/company/communities?status=active&search=${encodeURIComponent(COMMUNITY)}`, { headers: adminHeaders });
  const communityId = ((await communities.json()).items as { id: string }[])[0].id;
  const homes = await request.get(`${API}/api/v1/communities/${communityId}/residents?limit=100`, { headers: adminHeaders });
  const home = ((await homes.json()).items as { propertyId: string; address: string }[])
    .find(h => h.address !== REGISTRATION_HOME)!;

  const invite = await request.post(`${API}/api/v1/communities/${communityId}/residents/invitations`,
    { headers: adminHeaders, data: { propertyId: home.propertyId, email } });
  expect(invite.status(), 'invite the resident').toBe(201);

  const token = await emailedToken(request, email, 'invitationLink');
  const [firstName, lastName] = name.split(' ');
  const registered = await request.post(`${API}/api/v1/invitations/register`, { data: { token, firstName, lastName, password: TEST_PASSWORD } });
  expect(registered.status(), 'sign up from the link').toBe(201);
  return { email, userId: (await registered.json()).user.id as string, communityId, adminHeaders };
}
