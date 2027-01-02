import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { screen, fireEvent, within } from '@testing-library/angular';
import { until } from '../board/architectural/arc-testing';
import { CommunitySettingsPageComponent } from './community-settings-page.component';
import { CommunitySettingsContext } from './community-settings-context';
import { CommunitySettings, CommunitySettingsService, SettingsArcSettings } from '../../core/services/community-settings.service';
import { CompanyService } from '../../core/services/company.service';
import { AuthService } from '../../core/services/auth.service';
import { BoardNavigationService } from '../../core/services/board-navigation.service';
import { ToastService } from '../../core/services/toast.service';
import { ViewportService } from '../../core/services/viewport.service';
import { CurrentUser } from '../../core/models';

// 030 T067 / US5 / brief 04 §4.1: the Community settings page shell. Sections come from the
// server's `sections[]`, controls follow `can.*`, a 403 sends the person to their landing, and
// the side list's search opens a section and focuses the chosen setting.

@Component({ standalone: true, template: '<h1>Landing</h1>' })
class LandingStubComponent {}

const NONE = { allowed: false, reasonCode: null };

function settings(over: Partial<CommunitySettings> = {}, can: Partial<CommunitySettings['can']> = {}): CommunitySettings {
  return {
    id: 'c-kp', communityName: 'Keystone Park', legalName: 'Keystone Park HOA, Inc.', status: 'Onboarding',
    parent: null, noManager: true, missingRequiredFields: [],
    sections: ['profile', 'managers-and-memberships', 'homes', 'residents', 'dues', 'architectural-review'],
    setup: { next: 'appoint-manager', done: [], homes: 0, ownersToInvite: 0, homesWithPeople: 0, homesCharged: 0, monthlyTotal: 0 },
    can: {
      editProfile: true, changeParent: true,
      activate: { allowed: false, reasonCode: 'NO_ACTIVE_MANAGER' },
      archive: { allowed: true, reasonCode: null },
      restore: NONE,
      manageManagers: true, replaceLastManager: true, manageMemberships: true,
      manageResidents: true, editArcSettings: true, endMembershipsWhileArchived: false,
      ...can,
    },
    ...over,
  };
}

const ARC_RULES = {
  reviewPeriodDays: 30, reminderDays: 7, lapseRule: 'FlagOverdueOnly' as const, decisionRule: 'MajorityOfMembers' as const,
  timeZoneId: 'America/New_York', formalDisapprovalStatement: 'The standard statement.',
};
const ARC: SettingsArcSettings = { ...ARC_RULES, updatedAt: null, companyDefaults: ARC_RULES, differsFromDefaults: [], canEdit: true };

/** What a Community Manager gets (US5-S2): no lifecycle, no parent change, no "No manager". */
const MANAGER_CAN = { changeParent: false, activate: NONE, archive: NONE, restore: NONE, replaceLastManager: false };

function user(over: Partial<CurrentUser> = {}): CurrentUser {
  return {
    id: 'u1', firstName: 'Jordan', lastName: 'Blake', email: 'jordan@example.com', initials: 'JB',
    lastActiveMode: 'Board', properties: [], isCompanyAdministrator: false, landing: 'Board',
    memberships: [{ communityId: 'c-kr', communityName: 'Keystone Ridge', role: 'CommunityManager', communityStatus: 'Onboarding' }],
    ...over,
  };
}

describe('CommunitySettingsPageComponent (030 T067)', () => {
  let svc: jasmine.SpyObj<CommunitySettingsService>;
  const userSig = signal<CurrentUser | null>(null);
  const narrow = signal(false);

  async function open(url: string, opts: {
    result?: CommunitySettings | HttpErrorResponse; signedIn?: CurrentUser; isNarrow?: boolean; activeCommunity?: string | null;
    configure?: (s: jasmine.SpyObj<CommunitySettingsService>) => void;
  } = {}) {
    svc = jasmine.createSpyObj<CommunitySettingsService>('CommunitySettingsService', ['getSettings', 'getProfile', 'getMemberships', 'getInvitations', 'getResidents', 'getArcSettings']);
    svc.getArcSettings.and.resolveTo(ARC);
    svc.getResidents.and.returnValue(new Promise(() => undefined));
    svc.getProfile.and.returnValue(new Promise(() => undefined));
    svc.getMemberships.and.returnValue(new Promise(() => undefined));
    svc.getInvitations.and.returnValue(new Promise(() => undefined));
    opts.configure?.(svc);
    const result = opts.result ?? settings();
    if (result instanceof HttpErrorResponse) svc.getSettings.and.rejectWith(result);
    else svc.getSettings.and.resolveTo(result);
    userSig.set(opts.signedIn ?? user({ isCompanyAdministrator: true, landing: 'Company', memberships: [] }));
    narrow.set(opts.isNarrow ?? false);

    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'app/company/communities/:communityId/settings/:section', component: CommunitySettingsPageComponent, data: { settingsMode: 'company' } },
          { path: 'app/board/settings/:section', component: CommunitySettingsPageComponent, data: { settingsMode: 'board' } },
          { path: '**', component: LandingStubComponent },
        ]),
        { provide: CommunitySettingsService, useValue: svc },
        { provide: CompanyService, useValue: jasmine.createSpyObj('CompanyService', { getCommunities: new Promise(() => undefined), getLifecyclePreview: new Promise(() => undefined) }) },
        { provide: AuthService, useValue: { user: userSig.asReadonly() } },
        { provide: ViewportService, useValue: { isNarrow: narrow.asReadonly() } },
      ],
    });
    if (opts.activeCommunity !== undefined) TestBed.inject(BoardNavigationService).setActiveCommunity(opts.activeCommunity);
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(url);
    await settle(harness);
    return harness;
  }

  async function settle(harness: RouterTestingHarness) {
    await harness.fixture.whenStable();
    harness.detectChanges();
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  it("opens the community's documents from the company area, until it is archived", async () => {
    await open('/app/company/communities/c-kp/settings/profile');
    expect(screen.getByRole('link', { name: 'Documents' }).getAttribute('href')).toBe('/app/company/communities/c-kp/documents');
  });

  it('offers no Documents button for an archived community, nor in board mode, which has a menu entry', async () => {
    await open('/app/company/communities/c-kp/settings/profile', { result: settings({ status: 'Archived' }) });
    expect(screen.queryByRole('link', { name: 'Documents' })).toBeNull();
    TestBed.resetTestingModule();
    await open('/app/board/settings/profile', { result: settings({ id: 'c-kr' }, MANAGER_CAN), signedIn: user(), activeCommunity: 'c-kr' });
    expect(screen.queryByRole('link', { name: 'Documents' })).toBeNull();
  });

  function url(): string {
    return TestBed.inject(Router).url;
  }

  function context(harness: RouterTestingHarness): CommunitySettingsContext {
    return harness.routeDebugElement!.injector.get(CommunitySettingsContext);
  }

  function toasts(): string[] {
    return TestBed.inject(ToastService).toasts().map(t => t.message);
  }

  afterEach(() => TestBed.inject(ToastService).clear());

  describe('as a Company Administrator (company area)', () => {
    const URL = '/app/company/communities/c-kp/settings/profile';

    it('loads the community named in the address and renders the header (8.04.a)', async () => {
      await open(URL, { result: settings({ parent: { id: 'c-kcm', communityName: 'Keystone Crossing Master' } }) });
      expect(svc.getSettings).toHaveBeenCalledOnceWith('c-kp');

      const crumbs = screen.getByRole('navigation', { name: 'Breadcrumb' });
      expect(within(crumbs).getByRole('link', { name: 'Portfolio' }).getAttribute('href')).toBe('/app/company/portfolio');
      expect(within(crumbs).getByText('Keystone Park').getAttribute('aria-current')).toBe('page');

      const h1 = screen.getByRole('heading', { level: 1 });
      expect(h1.textContent!.replace(/\s+/g, ' ').trim()).toBe('Keystone Park, Onboarding, No manager');
      expect(screen.getByText('Keystone Park HOA, Inc.')).toBeTruthy();
      expect(screen.getByText('Sub-association of Keystone Crossing Master')).toBeTruthy();
    });

    it('flags a missing legal name in words', async () => {
      await open(URL, { result: settings({ legalName: null }) });
      expect(screen.getByText('Legal name: Missing — required')).toBeTruthy();
    });

    it('renders the sections from sections[] and no others (US5-S1, FR-029)', async () => {
      await open(URL, { result: settings({ sections: ['profile', 'architectural-review', 'notifications'] }) });
      const nav = screen.getByRole('navigation', { name: 'Community settings sections' });
      expect(within(nav).getAllByRole('link').map(a => a.textContent!.trim())).toEqual(['Profile', 'Architectural review']);
      expect(screen.queryByText(/Notifications/)).toBeNull();
      expect(screen.getByRole('heading', { level: 2, name: 'Profile' })).toBeTruthy();
    });

    it('shows all six sections, editable, with the status actions and the reset (US5-S1)', async () => {
      const h = await open(URL, {
        configure: svc => svc.getProfile.and.resolveTo({
          legalName: 'Keystone Park HOA, Inc.', communityName: 'Keystone Park', county: 'Wake', formationDate: '2004-06-03',
          managementStartDate: '2026-12-29', description: null, missingRequiredFields: [],
        }),
      });
      const nav = screen.getByRole('navigation', { name: 'Community settings sections' });
      expect(within(nav).getAllByRole('link').map(a => a.textContent!.trim()))
        .toEqual(['Profile', 'Managers and memberships', 'Homes', 'Residents', 'Dues and late fees', 'Architectural review']);
      expect((screen.getByLabelText('County') as HTMLInputElement).value).toBe('Wake');
      expect(screen.getByRole('button', { name: 'Mark Active' })).toBeTruthy();
      expect(screen.getByRole('button', { name: 'Archive Keystone Park' })).toBeTruthy();

      fireEvent.click(within(nav).getByRole('link', { name: 'Architectural review' }));
      await until(() => url().endsWith('/architectural-review'));
      await settle(h);
      expect(screen.getByRole('button', { name: 'Edit architectural review' })).toBeTruthy();
      expect(screen.getByRole('button', { name: 'Reset architectural review to company defaults' })).toBeTruthy();
    });

    it('opens the section the address names', async () => {
      await open('/app/company/communities/c-kp/settings/architectural-review');
      expect(screen.getByRole('heading', { level: 2, name: 'Architectural review' })).toBeTruthy();
      const nav = screen.getByRole('navigation', { name: 'Community settings sections' });
      expect(within(nav).getByRole('link', { name: 'Architectural review' }).getAttribute('aria-current')).toBe('page');
    });

    it('sends an unknown or hidden section to the first section', async () => {
      const h = await open('/app/company/communities/c-kp/settings/notifications');
      await until(() => url() === URL);
      await settle(h);
      expect(screen.getByRole('heading', { level: 2, name: 'Profile' })).toBeTruthy();
    });

    it('shows Mark Active disabled with its reason in the set-up list, and Archive, for an Onboarding community (US5-S11)', async () => {
      const h = await open(URL);
      const mark = screen.getByRole('button', { name: 'Mark Active' });
      expect(mark.getAttribute('aria-disabled')).toBe('true');
      const tip = document.getElementById(mark.getAttribute('aria-describedby')!.split(' ').pop()!)!;
      expect(tip.textContent!.trim()).toBe("Keystone Park can't be marked Active yet. It needs a Community Manager with no end date. A pending invitation doesn't count until it's accepted.");
      fireEvent.click(mark);
      expect(context(h).lifecycleRequest()).toBeNull();

      fireEvent.click(screen.getByRole('button', { name: 'Archive Keystone Park' }));
      expect(context(h).lifecycleRequest()).toEqual({ action: 'archive', seq: 1 });
      expect(screen.queryByRole('button', { name: /^Restore/ })).toBeNull();
    });

    it('shows Mark Active enabled when it is allowed', async () => {
      const h = await open(URL, { result: settings({ noManager: false }, { activate: { allowed: true, reasonCode: null } }) });
      const mark = screen.getByRole('button', { name: 'Mark Active' });
      expect(mark.hasAttribute('aria-disabled')).toBeFalse();
      fireEvent.click(mark);
      expect(context(h).lifecycleRequest()?.action).toBe('activate');
      expect(screen.getByRole('heading', { level: 1 }).textContent).not.toContain('No manager');
    });

    it('shows only Archive for an Active community', async () => {
      await open(URL, { result: settings({ status: 'Active', noManager: false }, { activate: NONE }) });
      expect(screen.getByRole('button', { name: 'Archive Keystone Park' })).toBeTruthy();
      expect(screen.queryByRole('button', { name: 'Mark Active' })).toBeNull();
    });

    it('shows the read-only banner and only Restore for an Archived community (8.04.p)', async () => {
      const h = await open(URL, {
        result: settings({ communityName: 'Old Mill Commons', status: 'Archived', noManager: false }, {
          activate: NONE, archive: NONE, restore: { allowed: true, reasonCode: null }, editProfile: false,
        }),
      });
      expect(screen.getByText('Old Mill Commons is archived. The management company no longer manages it. Everything here is read-only. Nothing has been deleted.')).toBeTruthy();
      expect(screen.queryByRole('button', { name: /^Archive/ })).toBeNull();
      fireEvent.click(screen.getByRole('button', { name: 'Restore Old Mill Commons' }));
      expect(context(h).lifecycleRequest()?.action).toBe('restore');
      expect(context(h).readOnly()).toBeTrue();
      expect(context(h).audience()).toBe('companyAdmin');
    });

    it('choosing a search result opens its section and focuses the setting (FR-029)', async () => {
      const h = await open(URL);
      fireEvent.input(screen.getByRole('searchbox', { name: 'Search settings' }), { target: { value: 'time zone' } });
      h.detectChanges();
      fireEvent.click(screen.getByRole('link', { name: 'Architectural review › Time zone' }));
      await until(() => url() === '/app/company/communities/c-kp/settings/architectural-review');
      await settle(h);
      await until(() => document.activeElement?.getAttribute('data-setting-id') === 'time-zone');
      expect(screen.getByRole('heading', { level: 2, name: 'Architectural review' })).toBeTruthy();
    });

    it('choosing a section moves focus to its heading', async () => {
      const h = await open(URL);
      fireEvent.click(screen.getByRole('link', { name: 'Managers and memberships' }));
      await until(() => url().endsWith('/managers-and-memberships'));
      await settle(h);
      await until(() => document.activeElement === screen.getByRole('heading', { level: 2, name: 'Managers and memberships' }));
      expect(document.activeElement!.hasAttribute('data-section-heading')).toBeTrue();
    });

    it('collapses the side list into a menu that keeps the search below 768 px', async () => {
      const h = await open(URL, { isNarrow: true });
      const toggle = screen.getByRole('button', { name: 'Sections: Profile' });
      expect(toggle.getAttribute('aria-expanded')).toBe('false');
      fireEvent.click(toggle);
      h.detectChanges();
      expect(screen.getByRole('searchbox', { name: 'Search settings' })).toBeTruthy();
    });

    it('says when the page could not load, and tries again', async () => {
      const h = await open(URL, { result: new HttpErrorResponse({ status: 0 }) });
      expect(screen.getByText("Couldn't load Community settings.")).toBeTruthy();
      svc.getSettings.and.resolveTo(settings());
      fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
      await until(() => svc.getSettings.calls.count() === 2);
      await settle(h);
      expect(screen.getByRole('heading', { level: 1 }).textContent).toContain('Keystone Park');
      expect(screen.queryByText("Couldn't load Community settings.")).toBeNull();
    });

    it('reload() through the context re-reads the shell', async () => {
      const h = await open(URL);
      svc.getSettings.and.resolveTo(settings({ communityName: 'Keystone Park West' }));
      await context(h).reload();
      await settle(h);
      expect(screen.getByRole('heading', { level: 1 }).textContent).toContain('Keystone Park West');
    });
  });

  describe('as a Community Manager (board mode)', () => {
    const MANAGER = user();

    it('opens the active community and hides lifecycle and parent controls (US5-S2)', async () => {
      const h = await open('/app/board/settings/profile', {
        signedIn: MANAGER, activeCommunity: 'c-kr',
        result: settings({ id: 'c-kr', communityName: 'Keystone Ridge', noManager: null }, MANAGER_CAN),
      });
      expect(svc.getSettings).toHaveBeenCalledOnceWith('c-kr');
      expect(screen.queryByRole('navigation', { name: 'Breadcrumb' })).toBeNull();
      expect(screen.queryByRole('button', { name: /^Mark Active|^Archive|^Restore/ })).toBeNull();
      expect(screen.getByRole('heading', { level: 1 }).textContent).not.toContain('No manager');
      expect(context(h).audience()).toBe('staff');
      expect(screen.getByRole('link', { name: 'Architectural review' }).getAttribute('href')).toBe('/app/board/settings/architectural-review');
    });

    it('says on Profile only that a Company Administrator marks it Active (FR-029, US5-S12)', async () => {
      const h = await open('/app/board/settings/profile', {
        signedIn: MANAGER, activeCommunity: 'c-kr',
        result: settings({ id: 'c-kr', communityName: 'Keystone Ridge', noManager: null }, MANAGER_CAN),
      });
      expect(screen.getByText('A Company Administrator does this. Resident invitations are sent then.')).toBeTruthy();

      fireEvent.click(screen.getByRole('link', { name: 'Architectural review' }));
      await until(() => url() === '/app/board/settings/architectural-review');
      await settle(h);
      expect(screen.queryByText(/A Company Administrator does this/)).toBeNull();
    });

    it('uses the sole managed community when none is active', async () => {
      await open('/app/board/settings/profile', {
        signedIn: user({ memberships: [
          { communityId: 'c-sh', communityName: 'Sakura Heights', role: 'BoardMember', communityStatus: 'Active' },
          { communityId: 'c-kr', communityName: 'Keystone Ridge', role: 'CommunityManager', communityStatus: 'Onboarding' },
        ] }),
        result: settings({ id: 'c-kr', communityName: 'Keystone Ridge', noManager: null }, MANAGER_CAN),
      });
      expect(svc.getSettings).toHaveBeenCalledOnceWith('c-kr');
    });

    it('sends a manager of several communities with none chosen to My Communities', async () => {
      await open('/app/board/settings/profile', {
        signedIn: user({ memberships: [
          { communityId: 'c-sh', communityName: 'Sakura Heights', role: 'CommunityManager', communityStatus: 'Active' },
          { communityId: 'c-kr', communityName: 'Keystone Ridge', role: 'CommunityManager', communityStatus: 'Onboarding' },
        ] }),
      });
      await until(() => url() === '/app/board/communities');
      expect(svc.getSettings).not.toHaveBeenCalled();
    });

    it('a 403 sends the person to their landing with the page refusal (US5-S3, FR-032)', async () => {
      await open('/app/board/settings/profile', {
        signedIn: user({ memberships: [{ communityId: 'c-sh', communityName: 'Sakura Heights', role: 'CommunityManager', communityStatus: 'Active' }] }),
        activeCommunity: 'c-sh',
        result: new HttpErrorResponse({ status: 403, error: { code: 'FORBIDDEN', message: 'You do not have access to this community.' } }),
      });
      await until(() => url() === '/app/board/home');
      expect(toasts()).toEqual(["You don't have access to that page."]);
      // Nothing about the community appears, not even briefly.
      expect(screen.queryByRole('heading', { name: /Sakura|Keystone/ })).toBeNull();
    });

    it('explains an archived community to a manager from an old tab', async () => {
      await open('/app/board/settings/profile', {
        signedIn: MANAGER, activeCommunity: 'c-kr',
        result: new HttpErrorResponse({ status: 409, error: { code: 'COMMUNITY_ARCHIVED', message: 'x' } }),
      });
      expect(screen.getByRole('alert').textContent).toContain("no longer manages this community, so it can't be changed.");
      expect(screen.queryByRole('button', { name: 'Try again' })).toBeNull();
    });
  });

  it('a 403 in the company area sends a non-administrator to their landing', async () => {
    await open('/app/company/communities/c-kp/settings/profile', {
      signedIn: user({ landing: 'NoHome', memberships: [] }),
      result: new HttpErrorResponse({ status: 403, error: { code: 'FORBIDDEN', message: 'x' } }),
    });
    await until(() => url() === '/app/no-home');
    expect(toasts()).toEqual(["You don't have access to that page."]);
  });

  // 030 T130 / US5-S7 / brief 04 8.04.p–r: an Archived community opens read-only for a Company
  // Administrator. Only Restore and "End membership" are offered; revoked invitations say why.
  describe('an Archived community (US5-S7)', () => {
    const ARCHIVED = settings({ communityName: 'Old Mill Commons', status: 'Archived', noManager: false }, {
      activate: NONE, archive: NONE, restore: { allowed: true, reasonCode: null }, editProfile: false, changeParent: false,
      manageManagers: false, replaceLastManager: false, manageMemberships: false, manageResidents: false, editArcSettings: false,
      endMembershipsWhileArchived: true,
    });

    function archivedData(s: jasmine.SpyObj<CommunitySettingsService>) {
      s.getProfile.and.resolveTo({
        legalName: 'Old Mill Commons Association, Inc.', communityName: 'Old Mill Commons', county: 'Wake County, NC',
        formationDate: '1990-01-01', managementStartDate: '2015-01-01', description: null, missingRequiredFields: [],
      });
      s.getMemberships.and.resolveTo({
        items: [{
          id: 'm-morgan', userId: 'u-morgan', userDisplayName: 'Morgan Ellis', role: 'CommunityManager', status: 'Active',
          startDate: '2020-01-01', endDate: null, openEnded: true, effective: true, canEnd: true, canDowngrade: false,
          canEditEndDate: false, reasonCode: null,
        }],
        total: 1, limit: 100, offset: 0,
      });
      s.getInvitations.and.resolveTo({
        items: [{
          id: 'i-drew', kind: 'Membership', email: 'drew@example.com', role: 'CommunityManager', termEndDate: null, state: 'Revoked',
          effectiveState: 'Revoked', revokeReason: 'CommunityArchived', sentBy: 'Morgan Ellis', sentAt: '2026-09-28T18:00:00Z',
          expiresAt: '2026-10-01T18:00:00Z', lastSendError: null, canResend: false, canRevoke: false, resendBlockedReason: null,
        }],
        total: 1, limit: 100, offset: 0, timeZoneId: 'America/New_York',
      });
      s.getResidents.and.resolveTo({
        items: [{ propertyId: 'p16', address: '16 Old Mill Ln', residentNames: ['Sam Ortiz'], matchedEmail: null, invitationSummary: { scheduled: 0, pending: 0, expired: 0 } }],
        total: 1, limit: 25, offset: 0, counts: { all: 1, noResident: 0, invitationPending: 0, invitationExpired: 0 }, propertiesLoaded: true,
      });
      s.getArcSettings.and.resolveTo({ ...ARC, canEdit: false });
    }

    function buttons(): string[] {
      return within(document.querySelector<HTMLElement>('.csp__section')!).queryAllByRole('button').map(b => b.textContent!.trim());
    }

    it('Profile is plain text, and the header offers only Restore', async () => {
      await open('/app/company/communities/c-om/settings/profile', { result: ARCHIVED, configure: archivedData });
      expect(screen.getAllByRole('button', { name: /^(Mark|Archive|Restore)/ }).map(b => b.getAttribute('aria-label'))).toEqual(['Restore Old Mill Commons']);
      expect(screen.queryByRole('textbox')).toBeNull();
      expect(screen.getByText('Jan 1, 1990')).toBeTruthy();
      expect(buttons()).toEqual([]);
    });

    it('Managers and memberships offers only "End membership", and the revoked invitation says "Revoked — community archived"', async () => {
      await open('/app/company/communities/c-om/settings/managers-and-memberships', { result: ARCHIVED, configure: archivedData });
      expect(screen.getByRole('button', { name: /^End .*membership/ })).toBeTruthy();
      expect(screen.getByText('Revoked — community archived')).toBeTruthy();
      expect(buttons().filter(b => b !== 'End membership')).toEqual([]);
      expect(screen.queryByRole('button', { name: /Appoint|Invite|Resend|Revoke|Replace/ })).toBeNull();
    });

    it('Residents offers only the search, the filters and the read-only drawer', async () => {
      await open('/app/company/communities/c-om/settings/residents', { result: ARCHIVED, configure: archivedData });
      // Left: the home's address, which opens the drawer, and the filters.
      expect(buttons().filter(b => b !== '16 Old Mill Ln' && !b.includes('·'))).toEqual([]);
      expect(screen.getByRole('searchbox', { name: 'Search residents' })).toBeTruthy();
    });

    it('Architectural review is plain text, with no Edit, Reset or Company defaults link', async () => {
      await open('/app/company/communities/c-om/settings/architectural-review', { result: ARCHIVED, configure: archivedData });
      expect(screen.getByRole('heading', { level: 2, name: 'Architectural review' })).toBeTruthy();
      expect(buttons()).toEqual([]);
      expect(screen.queryByRole('link', { name: 'Company defaults' })).toBeNull();
      expect(screen.queryByRole('spinbutton')).toBeNull();
    });
  });
});
