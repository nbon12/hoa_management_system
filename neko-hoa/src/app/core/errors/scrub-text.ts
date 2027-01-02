// What an error report may not hold (005 FR-032, constitution §8). Links carry tokens after the `#`
// (`/invite#t=…`), queries can hold an email address, and messages can quote either.

/** `https://app/invite#t=abc` → `https://app/invite`. Also cuts off a query. */
export function bareAddress(address: string): string {
  return address.split(/[?#]/, 1)[0];
}

// A query may have quotes and brackets in it, so this takes a few characters too many rather than too few.
const ADDRESS = /(?:https?:\/\/|\/)[^\s"'<>()]*[?#][^\s"<>]*/g;
const EMAIL = /[^\s@"'<>()=,;:]+@[^\s@"'<>()=,;]+\.[^\s@"'<>()=,;]+/g;
const PHONE = /(?<![\w-])\+?(?:1[ .-]?)?\(?\d{3}\)?[ .-]?\d{3}[ .-]?\d{4}\b/g;
/** Sign-in and link tokens: a long run of base64url characters that has a digit, and JWTs. */
const TOKEN = /\b(?=[\w.-]*\d)[\w-]{20,}(?:\.[\w-]+)*(?![\w-])/g;
/** Ids of records look like tokens, but they say what an error is about. */
const RECORD_ID = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;

/** A message without the addresses' details, email addresses, phone numbers and tokens in it. */
export function scrubText(text: string): string {
  return text
    .replace(ADDRESS, bareAddress)
    .replace(EMAIL, '[email]')
    .replace(TOKEN, found => (RECORD_ID.test(found) ? found : '[token]'))
    .replace(PHONE, '[phone]');
}
