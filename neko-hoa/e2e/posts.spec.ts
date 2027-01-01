import { expect, test, type Page } from '@playwright/test';
import { BOARD_EMAIL, BOARD_PASSWORD, establishSession } from './helpers/auth';

/**
 * 040 SC-001: what an editor publishes in the app, a resident of the community reads and answers. It removes what it
 * added, so the seeded community stays as it was.
 */
const unique = `${Date.now()}${Math.floor(Math.random() * 1000)}`;
const NEWS = `E2E pool news ${unique}`;
const MEETING = `E2E meeting ${unique}`;

/** Ten days from now at 7:00 PM, as a date-time field takes it. */
function inTenDays(): string {
  const day = new Date(Date.now() + 10 * 86_400_000).toISOString().slice(0, 10);
  return `${day}T19:00`;
}

async function openPosts(page: Page): Promise<void> {
  await page.goto('/app/board/posts');
  await expect(page.getByRole('heading', { level: 1, name: 'Announcements and events' })).toBeVisible({ timeout: 15_000 });
}

async function remove(page: Page, title: string, kind: 'announcement' | 'event'): Promise<void> {
  await openPosts(page);
  await page.getByRole('searchbox', { name: 'Search posts' }).fill(title);
  await page.getByRole('button', { name: `Remove ${title}` }).click();
  await page.getByRole('button', { name: `Remove ${kind}` }).click();
  await expect(page.getByText(`“${title}” is removed.`)).toBeVisible();
}

test('a board member publishes an announcement and an event, and a resident reads and answers them', async ({ browser }) => {
  test.setTimeout(120_000);
  const editor = await (await browser.newContext()).newPage();
  const resident = await (await browser.newContext()).newPage();
  await establishSession(editor, BOARD_EMAIL, BOARD_PASSWORD);
  await establishSession(resident);

  await openPosts(editor);
  await editor.getByRole('link', { name: 'Write an announcement' }).click();
  await editor.getByLabel('Title').fill(NEWS);
  await editor.getByLabel('Message').fill('The pool opens at 9:00 AM.');
  await editor.getByRole('button', { name: 'Publish' }).click();
  await expect(editor.getByText(`“${NEWS}” is published.`)).toBeVisible();

  await editor.getByRole('link', { name: 'Add an event' }).click();
  await editor.getByLabel('Title').fill(MEETING);
  await editor.getByLabel('Starts').fill(inTenDays());
  await editor.getByLabel('Place').fill('Clubhouse');
  await editor.getByRole('checkbox', { name: /Ask residents/ }).check();
  await editor.getByRole('button', { name: 'Publish' }).click();
  await expect(editor.getByText(`“${MEETING}” is published.`)).toBeVisible();

  try {
    await resident.goto('/app/community/announcements');
    await expect(resident.getByRole('article', { name: NEWS })).toContainText('The pool opens at 9:00 AM.');

    await resident.goto('/app/community/calendar');
    await resident.getByRole('button', { name: 'Timeline' }).click();
    await resident.getByRole('button', { name: `Going to ${MEETING}`, exact: true }).click();
    await expect(resident.getByRole('button', { name: `Going to ${MEETING}`, exact: true })).toHaveAttribute('aria-pressed', 'true');
    await resident.reload();
    await resident.getByRole('button', { name: 'Timeline' }).click();
    await expect(resident.getByRole('button', { name: `Going to ${MEETING}`, exact: true })).toHaveAttribute('aria-pressed', 'true');

    await openPosts(editor);
    await editor.getByRole('searchbox', { name: 'Search posts' }).fill(MEETING);
    await editor.getByRole('link', { name: MEETING }).click();
    await expect(editor.getByRole('region', { name: 'Who is coming' })).toContainText('1 going');
  } finally {
    await remove(editor, NEWS, 'announcement');
    await remove(editor, MEETING, 'event');
  }
  await resident.goto('/app/community/announcements');
  await expect(resident.getByRole('article').first()).toBeVisible();
  await expect(resident.getByRole('article', { name: NEWS })).toHaveCount(0);
});
