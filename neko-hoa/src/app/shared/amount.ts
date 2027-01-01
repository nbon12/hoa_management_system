/**
 * The amount as typed, such as "$1,185.00". A comma counts only between thousands, so "185,00" isn't read as 18500.
 * What isn't an amount becomes -1, which the server refuses in its own words.
 */
export function parseAmount(text: string): number {
  const plain = text.replace(/[$\s]/g, '');
  return /^(\d{1,9}|\d{1,3}(,\d{3}){1,2})(\.\d{1,4})?$/.test(plain) ? Number(plain.replace(/,/g, '')) : -1;
}
