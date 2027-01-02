import { scrubBreadcrumb } from './scrub';
import { scrubText } from './scrub-text';

describe('scrubText', () => {
  const cases: [string, string, string][] = [
    ['an email address', 'No account for dana.payer@example.com.', 'No account for [email]'],
    ['a phone number', 'Texts go to +1 (408) 555-0199 now', 'Texts go to [phone] now'],
    ['the details of an address', 'GET https://api/homes?q=dana failed', 'GET https://api/homes failed'],
    ['a query with a quote in it', "https://api/homes?search=O'Brien&page=1: 500", 'https://api/homes 500'],
    ['a query with brackets in it', 'GET /homes?search=(408)%20555-0199 failed', 'GET /homes failed'],
    ['a link’s token', 'token Qm9iIG9uIGEgc2hhcmVkIGxhcHRvcC1f is used', 'token [token] is used'],
    ['a sign-in token', 'Bearer eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.c2lnbmF0dXJl', 'Bearer [token]'],
    ['nothing else', "Cannot read properties of undefined (reading 'dueOn')", "Cannot read properties of undefined (reading 'dueOn')"],
    ['not the id of a record', 'Home 1b4e28ba-2fa1-11d2-883f-123456789012 is gone', 'Home 1b4e28ba-2fa1-11d2-883f-123456789012 is gone'],
  ];
  for (const [what, text, expected] of cases) {
    it(`takes out ${what}`, () => expect(scrubText(text)).toBe(expected));
  }
});

describe('scrubBreadcrumb', () => {
  it('keeps the method, address and status of a request, without its query and sizes', () => {
    expect(scrubBreadcrumb({
      category: 'xhr', data: { method: 'GET', url: 'https://api/homes?q=dana', status_code: 200, request_body_size: 7 }, message: 'Dana Payer',
    })?.data).toEqual({ method: 'GET', url: 'https://api/homes', status_code: 200 });
  });

  it('drops clicks, which name what was clicked, and console output', () => {
    expect(scrubBreadcrumb({ category: 'ui.click', message: 'button[aria-label="Remove Dana Payer"]' })).toBeNull();
    expect(scrubBreadcrumb({ category: 'console', message: 'Dana Payer' })).toBeNull();
  });
});
