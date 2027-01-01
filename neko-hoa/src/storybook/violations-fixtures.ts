import { Provider } from '@angular/core';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { of } from 'rxjs';
import { CurrentUser } from '../app/core/models';
import { Home, HomesService } from '../app/core/services/homes.service';
import { MyViolation, MyViolationsPage, ViolationDetail, ViolationEntry, ViolationRow, ViolationsPage, ViolationsService } from '../app/core/services/violations.service';

// 041: invented violations for the stories and the tests.

const TZ = 'America/New_York';

/** The Community Manager of one community. */
export const ROSA: CurrentUser = {
  id: 'u-rosa', firstName: 'Rosa', lastName: 'Valdez', email: 'rosa@example.com', initials: 'RV', lastActiveMode: 'Board',
  properties: [], isCompanyAdministrator: false, landing: 'Board',
  memberships: [{ communityId: 'c-sh', communityName: 'Sakura Heights', role: 'CommunityManager', communityStatus: 'Active' }],
};

export function violationRow(id: string, title: string, over: Partial<ViolationRow> = {}): ViolationRow {
  return {
    id, title, category: 'Maintenance', address: '3 Harbor Court, Unit B', ownerName: 'Juniper Holdings LLC', status: 'open', overdue: false, ownerSaysFixed: false,
    fixBy: '2027-01-15', recordedOn: '2026-12-16', lastEntry: { kind: 'recorded', at: '2026-12-16T15:01:00Z' }, ...over,
  };
}
export const VIOLATIONS: ViolationRow[] = [
  violationRow('v-bins', 'Trash bins left out', { address: '14 Lantern Way', ownerName: 'Marisol Ortega', overdue: true, fixBy: '2026-12-20', lastEntry: { kind: 'replied', at: '2026-12-20T02:00:00Z' } }),
  violationRow('v-boat', 'Boat parked in driveway', { address: '22 Harbor Court', ownerName: 'Devon Achebe', ownerSaysFixed: true, fixBy: '2027-01-08', lastEntry: { kind: 'replied', at: '2026-12-30T14:12:00Z' } }),
  violationRow('v-fence', 'Fence needs repair', { lastEntry: { kind: 'fixByChanged', at: '2026-12-19T14:20:00Z' } }),
  violationRow('v-old', 'Loud music after 10 PM', { address: '9 Lantern Way', ownerName: '', fixBy: null, recordedOn: '2026-11-02', lastEntry: null }),
];

export function violationsPage(items: ViolationRow[] = VIOLATIONS, over: Partial<ViolationsPage> = {}): ViolationsPage {
  return { items, total: items.length, limit: 25, offset: 0, counts: { open: 4, overdue: 1, saysFixed: 1, closed: 7, all: 11 }, canManage: true, timeZoneId: TZ, ...over };
}
export const NO_VIOLATIONS = violationsPage([], { counts: { open: 0, overdue: 0, saysFixed: 0, closed: 0, all: 0 } });

export function entry(kind: ViolationEntry['kind'], at: string, over: Partial<ViolationEntry> = {}): ViolationEntry {
  return { id: `e-${kind}-${at}`, kind, authorName: 'Rosa Valdez', at, text: null, previousFixBy: null, fixBy: null, saysFixed: null, email: kind === 'replied' ? null : 'sent', ...over };
}
export const RECORDED = entry('recorded', '2026-12-16T15:01:00Z', { id: 'e-recorded', fixBy: '2027-01-08' });
export const REPLIED = entry('replied', '2026-12-18T21:12:00Z', { id: 'e-replied', authorName: 'June Hale', saysFixed: false, text: 'A contractor is booked for January 6.\nI will send a photo.' });
export const MOVED = entry('fixByChanged', '2026-12-19T14:20:00Z', { previousFixBy: '2027-01-08', fixBy: '2027-01-15', text: 'That works. You have another week.' });
export const SAID_FIXED = entry('replied', '2026-12-30T14:12:00Z', { authorName: 'June Hale', saysFixed: true, text: 'Both panels are back up.' });

export function violationDetail(over: Partial<ViolationDetail> = {}): ViolationDetail {
  const { lastEntry: _, ...row } = violationRow('v-fence', 'Fence needs repair');
  return {
    ...row, version: 3, ruleCited: 'Community rules (CC&R) 7.3, Fences and walls', description: 'Two panels are down on the side that faces the sidewalk.', closedOn: null, canManage: true,
    entries: [MOVED, REPLIED, RECORDED],
    photos: [{ id: 'ph-1', entryId: 'e-recorded', addedBy: 'Rosa Valdez', at: RECORDED.at }, { id: 'ph-2', entryId: 'e-replied', addedBy: 'June Hale', at: REPLIED.at }],
    timeZoneId: TZ, ...over,
  };
}
export const CLOSED = violationDetail({ status: 'closed', closedOn: '2027-01-09', version: 4, entries: [entry('closed', '2027-01-09T15:00:00Z', { text: 'Thank you.' }), MOVED, REPLIED, RECORDED] });

/** A drawing of a fence, in place of a photo. */
export const PICTURE = 'data:image/svg+xml;utf8,' + encodeURIComponent('<svg xmlns="http://www.w3.org/2000/svg" width="400" height="300"><rect width="400" height="300" fill="#cfd8c0"/><path d="M0 200h400v20H0zM60 120h20v160H60zM180 120h20v160h-20zM300 120h20v160h-20z" fill="#7a5c3e"/></svg>');

/** As a resident gets it: without what became of the emails, and nothing to manage. */
export function asResident(v: ViolationDetail): ViolationDetail {
  return { ...v, canManage: false, entries: v.entries.map(e => ({ ...e, email: null })) };
}
export const MY_VIOLATIONS: MyViolation[] = [
  { id: 'v-fence', title: 'Fence needs repair', category: 'Maintenance', status: 'Open', overdue: false, dueDate: '2027-01-15' },
  { id: 'v-hedge', title: 'Hedge over the sidewalk', category: 'Landscape', status: 'Open', overdue: true, dueDate: '2026-12-28' },
];
export function myViolationsPage(items = MY_VIOLATIONS, over: Partial<MyViolationsPage> = {}): MyViolationsPage {
  return { items, totalCount: items.length, openCount: 2, closedCount: 1, ...over };
}

export function violationsServiceStub(over: Partial<Record<keyof ViolationsService, unknown>> = {}): Provider {
  const ok = <T>(value: T) => () => Promise.resolve(value);
  return {
    provide: ViolationsService,
    useValue: { list: ok(violationsPage()), get: ok(violationDetail()), record: ok(violationDetail()), act: ok(violationDetail()), photo: ok(PICTURE),
      mine: ok(myViolationsPage()), getMine: ok(asResident(violationDetail())), reply: ok(asResident(violationDetail())), myPhoto: ok(PICTURE), ...over },
  };
}

export function home(homeId: string, address: string, ownerName: string, ownerEmail: string | null = 'owner@example.com'): Home {
  return {
    homeId, accountNumber: 'H-1', address, city: 'Cary', state: 'NC', zip: '27513', ownerName, secondOwner: null, ownerEmail, monthlyDues: 185, dueDay: 1, retired: false, access: 'HasAccess',
  };
}
export const HOMES = [home('h-3b', '3 Harbor Court, Unit B', 'Juniper Holdings LLC'), home('h-9', '9 Lantern Way', 'Priya Raman', null), home('h-14', '14 Lantern Way', 'Marisol Ortega')];
export function homesStub(list: () => Promise<unknown> = () => Promise.resolve({ items: HOMES, total: 3, limit: 25, offset: 0 })): Provider {
  return { provide: HomesService, useValue: { list } };
}

/** The address of a violation's page, in the community Sakura Heights. */
export function violationRoute(violationId?: string): Provider {
  const map = convertToParamMap(violationId ? { violationId } : {});
  const query = convertToParamMap({ community: 'c-sh' });
  return { provide: ActivatedRoute, useValue: { paramMap: of(map), queryParamMap: of(query), snapshot: { paramMap: map, queryParamMap: query, data: {} } } };
}
