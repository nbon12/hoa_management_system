import { expect, type Locator, type Page } from '@playwright/test';

/**
 * Clicks a link to a document and checks that its real PDF opens in a new tab at that page.
 *
 * CI's headless shell can't show a PDF: it downloads the file and the tab stays at about:blank. So this fetches
 * the PDF from storage, checks it, and gives the tab a web page in its place. The tab keeps the PDF's address.
 */
export async function expectPdfOpensAt(page: Page, link: Locator, pageNumber: number): Promise<void> {
  let address: URL | undefined;
  let start = '';
  await page.route('**/documents/*/link', async route => {
    const response = await route.fetch();
    address = new URL((await response.json()).url);
    await route.fulfill({ response });
  });
  await page.context().route(url => url.origin === address?.origin && url.pathname === address.pathname, async route => {
    start = (await (await route.fetch()).body()).subarray(0, 4).toString();
    await route.fulfill({ contentType: 'text/html', body: 'The PDF' });
  });

  const [tab] = await Promise.all([page.waitForEvent('popup'), link.click()]);

  await expect.poll(() => tab.url()).toMatch(new RegExp(`#page=${pageNumber}$`));
  expect(tab.url()).toBe(`${address!.href}#page=${pageNumber}`);
  expect(start).toBe('%PDF');
}
