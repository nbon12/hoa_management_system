import { Provider } from '@angular/core';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { of } from 'rxjs';
import { CurrentUser } from '../app/core/models';
import { BalanceRow, BalancesPage, BalancesService, HomeLedger, LedgerEntry } from '../app/core/services/balances.service';
import { MORGAN } from './posts-fixtures';

// 039: invented homes and entries for the stories and the tests.

/** The Community Manager of one community. */
export const ROSA: CurrentUser = {
  ...MORGAN, id: 'u-rosa', firstName: 'Rosa', lastName: 'Valdez', initials: 'RV',
  memberships: [{ communityId: 'c-sh', communityName: 'Sakura Heights', role: 'CommunityManager', communityStatus: 'Active' }],
};

const row = (homeId: string, address: string, ownerName: string, lastPayment: string | null, oldestUnpaid: string | null, balance: number, retired = false): BalanceRow =>
  ({ homeId, address, ownerName, lastPayment, oldestUnpaid, balance, retired });

export const OWING: BalanceRow[] = [
  row('h3', '3 Harbor Court, Unit B', 'Juniper Holdings LLC', '2026-09-15', '2026-10-15', 770),
  row('h14', '14 Lantern Way', 'Theo and Ana Lindqvist', '2026-11-09', '2026-11-16', 235),
  row('h20', '20 Lantern Way', 'Lee Novak', null, '2026-12-01', 20, true),
];
export const IN_CREDIT: BalanceRow[] = [row('h12', '12 Lantern Way', 'Maya Ortiz', '2026-12-28', null, -185)];

export function balancesPage(items: BalanceRow[] = OWING, over: Partial<BalancesPage> = {}): BalancesPage {
  return { items, total: items.length, limit: 25, offset: 0, counts: { owes: 3, paid: 135, credit: 4, all: 142 }, totalOwed: 1025, ...over };
}
export const NO_BALANCES = balancesPage([], { counts: { owes: 0, paid: 0, credit: 0, all: 0 }, totalOwed: 0 });
export const NOBODY_OWES = balancesPage([], { counts: { owes: 0, paid: 138, credit: 4, all: 142 }, totalOwed: 0 });

export function entry(id: string, description: string, date: string, amount: number, balance: number, over: Partial<LedgerEntry> = {}): LedgerEntry {
  return {
    id, description, date, type: amount > 0 ? 'Adjustment' : 'Credit', charge: Math.max(amount, 0), payment: Math.max(-amount, 0), balance, source: 'person',
    enteredBy: 'Rosa Valdez', reason: null, undoes: null, undoneBy: null, canUndo: true, ...over,
  };
}
const automatic = { source: 'automatic', enteredBy: null } as const;

export const ENTRIES: LedgerEntry[] = [
  entry('e8', 'Late fee for December 2026 dues', '2026-12-16', 25, 235, { ...automatic, type: 'LateFee' }),
  entry('e7', 'December 2026 dues', '2026-12-01', 185, 210, { ...automatic, type: 'RegularAssessment' }),
  entry('e6', 'Undo: Lost pool pass', '2026-11-20', -25, 25, { reason: 'Charged to the wrong home', undoes: 'e5', canUndo: false }),
  entry('e5', 'Lost pool pass', '2026-11-18', 25, 50, { reason: 'Resident reported it lost', undoneBy: 'e6', canUndo: false }),
  entry('e4', 'Lost gate key', '2026-11-16', 25, 25, { reason: 'Replaced at the office' }),
  entry('e3', 'Check 1042, received Nov 7, 2026', '2026-11-09', -85, 0, { type: 'Payment', reason: 'Check received by mail' }),
  entry('e2', 'Online payment', '2026-11-05', -100, 85, { type: 'Payment', source: 'online', enteredBy: null, canUndo: false }),
  entry('e1', 'November 2026 dues', '2026-11-01', 185, 185, { ...automatic, type: 'RegularAssessment' }),
];

export function homeLedger(over: Partial<HomeLedger> = {}): HomeLedger {
  return {
    homeId: 'h14', address: '14 Lantern Way', ownerName: 'Theo and Ana Lindqvist', retired: false, balance: 235, nextDues: { date: '2027-01-01', amount: 185 }, canWrite: true,
    items: ENTRIES, total: 8, limit: 25, offset: 0, ...over,
  };
}
/** What a board member or an accountant gets. */
export const LOOK_ONLY = homeLedger({ canWrite: false, items: ENTRIES.map(e => ({ ...e, canUndo: false })) });

export function balancesServiceStub(over: Partial<Record<keyof BalancesService, unknown>> = {}): Provider {
  const ok = <T>(value: T) => () => Promise.resolve(value);
  return { provide: BalancesService, useValue: { list: ok(balancesPage()), ledger: ok(homeLedger()), add: ok({ entryId: 'e9', balance: 310 }), undo: ok({ entryId: 'e9', balance: 210 }), ...over } };
}

export function balancesRoute(homeId?: string): Provider {
  const map = convertToParamMap(homeId ? { homeId } : {});
  const query = convertToParamMap({ community: 'c-sh' });
  return { provide: ActivatedRoute, useValue: { paramMap: of(map), queryParamMap: of(query), snapshot: { paramMap: map, queryParamMap: query, data: {} } } };
}
