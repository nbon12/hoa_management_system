import { Provider } from '@angular/core';
import { CurrentUser } from '../app/core/models';
import { ArchitecturalService } from '../app/core/services/architectural.service';
import { BoardService, CommunityOverview, MetricDescriptor, MetricSurface } from '../app/core/services/board.service';
import { MORGAN } from './posts-fixtures';

// 044: invented numbers for the stories and the tests of Community Home.

export const ACCOUNTANT: CurrentUser = {
  ...MORGAN, id: 'u-avery', firstName: 'Avery', lastName: 'Quinn', initials: 'AQ',
  memberships: [{ communityId: 'c-sh', communityName: 'Sakura Heights', role: 'Accountant', communityStatus: 'Active' }],
};

export function metric(id: string, label: string, value: string, detail: string | null = null, over: Partial<MetricDescriptor> = {}): MetricDescriptor {
  return { id, label, value, detail, definitionText: `What ${label.toLowerCase()} counts.`, status: 'Ok', emphasis: 'Normal', link: null, ...over };
}
const VIOLATIONS = { label: 'See violations', path: '/app/board/violations' };
const APPLICATIONS = { label: 'See applications', path: '/app/board/architectural' };
const BALANCES = { label: 'See balances', path: '/app/board/balances' };
const late = (days: number) =>
  `Homes with a charge that is more than ${days} days old and isn't paid in full. The dollar amount is what they still owe on those charges. Retired homes aren't counted.`;

export const NUMBERS: Record<MetricSurface, MetricDescriptor[]> = {
  CommunityHomeHero: [
    metric('violations-overdue', 'Overdue violations', '1', null, { link: VIOLATIONS }),
    metric('violations-says-fixed', 'Reported fixed by the owner', '2', null, { link: VIOLATIONS }),
    metric('applications-open', 'Open applications', '2', 'The earliest is due Jan 5, 2027', { link: APPLICATIONS }),
    metric('homes-owing', 'Homes that owe money', '3', '$1,025.00 in total', { link: BALANCES }),
  ],
  CommunityMetrics: [
    metric('dues-this-month', 'Dues collected this month', '96%', 'January: $25,040.00 of $26,085.00'),
    metric('dues-last-month', 'Dues collected last month', '99%', 'December: $25,900.00 of $26,085.00'),
    metric('late-30', 'Homes more than 30 days late', '1%', '2 of 141 homes · $1,005.00', { definitionText: late(30), link: BALANCES }),
    metric('late-60', 'Homes more than 60 days late', 'Under 1%', '1 of 141 homes · $370.00', { definitionText: late(60), link: BALANCES }),
    metric('autopay', 'Homes on autopay', '61%', '86 of 141 homes'),
    metric('resident-accounts', 'Homes with a resident account', '79%', '112 of 141 homes'),
    metric('violations-open', 'Open violations', '4', null, { link: VIOLATIONS }),
  ],
  WorkProcessed: [
    metric('payments-received', 'Payments received', '128'), metric('late-fees-charged', 'Late fees charged', '3'),
    metric('violations-recorded', 'Violations recorded', '2'), metric('violations-closed', 'Violations closed', '4'),
    metric('applications-decided', 'Applications decided', '1'), metric('announcements-published', 'Announcements published', '2'),
  ],
};
/** Nothing is waiting: the same numbers, at zero. */
export const QUIET = { ...NUMBERS, CommunityHomeHero: NUMBERS.CommunityHomeHero.map(m => ({ ...m, value: '0', detail: null })) };
const gone = (m: MetricDescriptor, detail: string): MetricDescriptor => ({ ...m, value: 'Not available', detail, status: 'Unavailable' });
/** One number makes no sense yet, and one failed. */
export const PARTIAL = {
  ...NUMBERS,
  CommunityMetrics: NUMBERS.CommunityMetrics.map(m => m.id === 'dues-this-month' ? gone(m, 'No dues were charged for January.')
    : m.id === 'autopay' ? gone(m, 'Something went wrong. Try again later.') : m),
};
const MONEY_ONLY = /^(homes|dues|late|autopay|resident|payments|announcements)/;
export const FOR_ACCOUNTANTS = Object.fromEntries(Object.entries(NUMBERS).map(([s, rows]) => [s, rows.filter(m => MONEY_ONLY.test(m.id))])) as typeof NUMBERS;

export function overview(over: Partial<CommunityOverview> = {}): CommunityOverview {
  return {
    id: '8f3c1e7a-42d9-4b60-9a15-c7e0b2d84f31', communityName: 'Sakura Heights', legalName: 'Sakura Heights Homeowners Association, Inc.', county: 'Wake',
    formationDate: '2004-06-03', managementStartDate: '2021-03-01', description: 'Single-family homes around Willow Pond, with a pool, a playground and two miles of walking trails.',
    status: 'Active', homes: 141, retiredHomes: 1, ...over,
  };
}
export const NO_HOMES = overview({ status: 'Onboarding', homes: 0, retiredHomes: 0 });
export const INCOMPLETE = overview({ county: null, formationDate: null, description: null });

export const pageOf = (items: MetricDescriptor[]) => ({ items, total: items.length, limit: 25, offset: 0 });

export function boardHomeServices(numbers = NUMBERS, over: Partial<Record<keyof BoardService, unknown>> = {}): Provider[] {
  return [
    { provide: BoardService, useValue: { getOverview: () => Promise.resolve(overview()), getMetrics: (_: string, s: MetricSurface) => Promise.resolve(pageOf(numbers[s])), ...over } },
    { provide: ArchitecturalService, useValue: { list: () => Promise.resolve({ items: [], total: 0, limit: 25, offset: 0, counts: { open: 0, closed: 0, awaitingMyVote: 0 } }) } },
  ];
}
