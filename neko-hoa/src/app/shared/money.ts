const DOLLARS = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' });

/** "$1,185.00", and "−$20.00" with a minus sign, as in every list of money (037 patterns). */
export function money(amount: number): string {
  return `${amount < 0 ? '−' : ''}${DOLLARS.format(Math.abs(amount))}`;
}

/** What a home's balance means: "owes $235.00", "owes nothing" or "is $20.00 in credit". */
export function balanceInWords(balance: number): string {
  return balance > 0 ? `owes ${money(balance)}` : balance < 0 ? `is ${money(-balance)} in credit` : 'owes nothing';
}
