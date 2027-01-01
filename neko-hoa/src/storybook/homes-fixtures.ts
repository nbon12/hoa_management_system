import { Provider } from '@angular/core';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { of } from 'rxjs';
import { ImportCheck } from '../app/shared/patterns/file-import.component';
import { Home, HomeDetail, HomesPage, HomesService } from '../app/core/services/homes.service';

// 038: invented homes for the stories and the tests.

export function home(homeId: string, address: string, over: Partial<Home> = {}): Home {
  return {
    homeId, accountNumber: 'H-7K2MQ9XD', address, city: 'Fairmont', state: 'NC', zip: '27513', ownerName: 'Maya Ortiz', secondOwner: null,
    ownerEmail: 'maya@example.com', monthlyDues: 185, dueDay: 1, retired: false, access: 'HasAccess', ...over,
  };
}

export const HOMES: Home[] = [
  home('h12', '12 Lantern Way'),
  home('h14', '14 Lantern Way', { ownerName: 'Theo and Ana Lindqvist', ownerEmail: 'theo@example.com', access: 'Invited' }),
  home('h16', '16 Lantern Way', { ownerName: 'Priya Raman', ownerEmail: 'priya@example.com', access: 'NoResident' }),
  home('h18', '18 Lantern Way', { ownerName: 'Samuel Okafor', ownerEmail: null, access: 'NoResident' }),
  home('h22', '22 Lantern Way', { ownerName: 'Grace Adeyemi', ownerEmail: 'grace@example.com', access: 'InvitationExpired' }),
  home('h3', '3 Harbor Court, Unit B', { ownerName: 'Juniper Holdings LLC', ownerEmail: 'office@juniper.example.com', monthlyDues: 1240, dueDay: 15 }),
];
export const RETIRED = home('h20', '20 Lantern Way', { ownerName: 'Lee Novak', ownerEmail: 'lee@example.com', retired: true, access: 'NoResident' });

export function homesPage(items: Home[] = HOMES, over: Partial<HomesPage> = {}): HomesPage {
  return { items, total: 142, limit: 25, offset: 0, counts: { current: 142, noResident: 9, invited: 21, retired: 3 }, canWrite: true, ...over };
}
export const NO_HOMES = homesPage([], { total: 0, counts: { current: 0, noResident: 0, invited: 0, retired: 0 } });

export function homeDetail(of: Home = HOMES[2], over: Partial<HomeDetail> = {}): HomeDetail {
  return { home: of, canWrite: true, balance: 20, autopay: false, openInvitations: 0, sendsNow: true, ...over };
}

export function homesServiceStub(over: Partial<Record<keyof HomesService, unknown>> = {}): Provider {
  const ok = <T>(value: T) => () => Promise.resolve(value);
  return { provide: HomesService, useValue: { list: ok(homesPage()), get: ok(homeDetail()), add: ok(HOMES[3]), edit: ok(HOMES[2]), checkFile: ok(CHECKED), importFile: ok({ added: 142 }),
    retire: ok(RETIRED), bringBack: ok(HOMES[2]), ownerInvitations: ok({ ready: 7, noEmail: 2, sendsNow: true }), inviteOwners: ok({ invited: 7, leftOut: [], next: null }), ...over } };
}

export const CHECKED: ImportCheck = {
  fileName: 'willow-bend-homes.csv', count: 142, columns: ['Address', 'Owner', 'Owner email', 'Monthly dues', 'Due day'], errors: [],
  preview: [
    { row: 2, values: ['12 Lantern Way, Fairmont, NC 27513', 'Maya Ortiz', 'maya@example.com', '$185.00', '1'] },
    { row: 3, values: ['18 Lantern Way, Fairmont, NC 27513', 'Samuel Okafor', 'No email', '$185.00', '1'] },
  ],
};
export const WITH_ERRORS: ImportCheck = {
  ...CHECKED, count: 0, preview: [], errors: [
    { row: 17, column: 'Due day', value: '31', message: 'Due day must be 1 to 28.' },
    { row: 58, column: 'Address', value: '12 Lantern Way', message: 'This address is also in row 2.' },
  ],
};

/** The address of a page below Community settings › Homes. */
export function homesRoute(params: Record<string, string> = {}, mode: 'company' | 'board' = 'company'): Provider {
  const map = convertToParamMap({ communityId: 'c-sh', ...params });
  return { provide: ActivatedRoute, useValue: { paramMap: of(map), snapshot: { paramMap: map, queryParamMap: convertToParamMap({}), data: { settingsMode: mode } } } };
}
