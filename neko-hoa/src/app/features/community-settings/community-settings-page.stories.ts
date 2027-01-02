import type { Meta, StoryObj } from '@storybook/angular';
import { of } from 'rxjs';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { CommunitySettings, CommunitySetup } from '../../core/services/community-settings.service';
import {
  DEFAULTS, HALF_SET_UP, JORDAN, KEYSTONE_PARK, MANAGER_CAN, NOT_SET_UP, OLD_MILL, PROFILE, RESIDENTS, SAKURA, refused, settings, withServices,
} from '../../../storybook/company-fixtures';
import { CommunitySettingsPageComponent } from './community-settings-page.component';

// 030 US3, US5, US8: one community's settings, at each section. The design checks open every one.
const meta: Meta<CommunitySettingsPageComponent> = { title: 'Screens/Community settings', component: CommunitySettingsPageComponent };
export default meta;
type Story = StoryObj<CommunitySettingsPageComponent>;

function page(s: CommunitySettings, section: string, over: Record<string, unknown> = {}, mode: 'company' | 'board' = 'company'): Story {
  const params = convertToParamMap({ communityId: s.id, section });
  return { decorators: [withServices({
    // Board mode opens the sole community this manager manages.
    user: mode === 'board' ? { ...JORDAN, memberships: [JORDAN.memberships[0]] } : undefined,
    settings: { getSettings: () => Promise.resolve(s), getProfile: () => Promise.resolve({ ...PROFILE, communityName: s.communityName, legalName: s.legalName }), ...over },
    extra: [{ provide: ActivatedRoute, useValue: { paramMap: of(params), snapshot: { paramMap: params, data: { settingsMode: mode } } } }],
  })] };
}

const settingUp = (setup: CommunitySetup, can: Partial<CommunitySettings['can']> = { activate: { allowed: true, reasonCode: null } }) =>
  settings({ id: 'c-kr', communityName: 'Keystone Ridge', legalName: 'Keystone Ridge Association, Inc.', status: 'Onboarding', setup }, can);
const waiting = () => new Promise(() => undefined);
const offline = () => Promise.reject(refused(0, ''));
const MANAGERS = 'managers-and-memberships';

export const Profile: Story = page(SAKURA, 'profile');
export const ProfileAsACommunityManager: Story = page(settings({}, MANAGER_CAN), 'profile', {}, 'board');
export const ProfileWithSomethingMissing: Story = page(settings({ legalName: null }), 'profile', {
  getProfile: () => Promise.resolve({ ...PROFILE, legalName: null, county: null, missingRequiredFields: ['legalName', 'county'] }),
});
export const ProfileArchived: Story = page(OLD_MILL, 'profile');
export const ProfileLoading: Story = page(SAKURA, 'profile', { getProfile: waiting });
export const ProfileCouldntLoad: Story = page(SAKURA, 'profile', { getProfile: offline });

export const SettingUpJustAdded: Story = page(KEYSTONE_PARK, 'profile');
export const SettingUpHalfway: Story = page(settingUp(HALF_SET_UP), 'profile');
export const SettingUpAsACommunityManager: Story = page(settingUp(HALF_SET_UP, MANAGER_CAN), 'profile', {}, 'board');
export const SettingUpReady: Story = page(settingUp({
  ...HALF_SET_UP, next: 'mark-active', done: ['appoint-manager', 'add-homes', 'invite-residents', 'check-dues'], ownersToInvite: 0, homesWithPeople: 88,
}), 'profile');

export const ManagersAndMemberships: Story = page(SAKURA, MANAGERS);
export const ManagersNoneYet: Story = page(KEYSTONE_PARK, MANAGERS, {
  getMemberships: () => Promise.resolve({ items: [], total: 0, limit: 100, offset: 0 }),
  getInvitations: () => Promise.resolve({ items: [], total: 0, limit: 100, offset: 0, timeZoneId: 'America/New_York' }),
});
export const ManagersArchived: Story = page(OLD_MILL, MANAGERS);
export const ManagersLoading: Story = page(SAKURA, MANAGERS, { getMemberships: waiting, getInvitations: waiting });
export const ManagersCouldntLoad: Story = page(SAKURA, MANAGERS, { getMemberships: offline, getInvitations: offline });

const residents = (over: object) => ({ getResidents: () => Promise.resolve({ ...RESIDENTS, ...over }) });
export const Residents: Story = page(SAKURA, 'residents');
export const ResidentsDuringSetUp: Story = page(settingUp(HALF_SET_UP), 'residents');
export const ResidentsNoHomesYet: Story = page(settingUp(NOT_SET_UP), 'residents', residents({ items: [], total: 0, propertiesLoaded: false }));
export const ResidentsNothingMatches: Story = page(SAKURA, 'residents', residents({ items: [], total: 0 }));
export const ResidentsArchived: Story = page(OLD_MILL, 'residents');
export const ResidentsLoading: Story = page(SAKURA, 'residents', { getResidents: waiting });
export const ResidentsCouldntLoad: Story = page(SAKURA, 'residents', { getResidents: offline });

const rules = (over: object) => ({ getArcSettings: () => Promise.resolve({ ...DEFAULTS, updatedAt: null, companyDefaults: DEFAULTS, differsFromDefaults: [], canEdit: true, ...over }) });
export const ArchitecturalReview: Story = page(SAKURA, 'architectural-review');
export const ArchitecturalReviewMatchesTheDefaults: Story = page(SAKURA, 'architectural-review', rules({}));
export const ArchitecturalReviewArchived: Story = page(OLD_MILL, 'architectural-review', rules({ canEdit: false }));
export const ArchitecturalReviewCouldntLoad: Story = page(SAKURA, 'architectural-review', { getArcSettings: offline });

export const Loading: Story = page(SAKURA, 'profile', { getSettings: waiting });
export const CouldntLoad: Story = page(SAKURA, 'profile', { getSettings: offline });
