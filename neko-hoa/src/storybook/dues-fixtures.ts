import { DuesService, DuesSettings, LateFee } from '../app/core/services/dues.service';

// 039: an invented late fee rule for the stories and the tests.

export const FEE: LateFee = { enabled: true, amount: 25, days: 15, appliesFrom: '2027-01-01', firstPossible: '2027-01-16' };
export const NO_FEE: LateFee = { enabled: false, amount: null, days: null, appliesFrom: null, firstPossible: null };

export function duesSettings(lateFee: LateFee = FEE, over: Partial<DuesSettings> = {}): DuesSettings {
  return { lateFee, homes: 142, monthlyTotal: 26765, canWrite: true, ...over };
}

export const duesServiceStub = (get: () => Promise<unknown>, save: () => Promise<unknown> = get) => ({ provide: DuesService, useValue: { get, save } });
