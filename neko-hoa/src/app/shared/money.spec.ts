import { balanceInWords, money } from './money';

describe('money (039)', () => {
  it('writes dollars with two decimals, and a minus sign before a credit', () => {
    expect([0, 1185, -20, 0.5].map(money)).toEqual(['$0.00', '$1,185.00', '−$20.00', '$0.50']);
  });

  it('says what a balance means', () => {
    expect([235, 0, -20].map(balanceInWords)).toEqual(['owes $235.00', 'owes nothing', 'is $20.00 in credit']);
  });
});
