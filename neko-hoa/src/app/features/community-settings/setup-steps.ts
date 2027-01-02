import { SettingsSectionId, SetupStep } from '../../core/services/community-settings.service';

/** 030 FR-029a: the set-up steps in their order, with the settings section where each one is done. The server says which are done. */
export const SETUP_STEPS: readonly { id: SetupStep; label: string; section: SettingsSectionId }[] = [
  { id: 'appoint-manager', label: 'Appoint a manager', section: 'managers-and-memberships' },
  { id: 'add-homes', label: 'Add homes', section: 'homes' },
  { id: 'invite-residents', label: 'Invite residents', section: 'homes' },
  { id: 'check-dues', label: 'Check dues and late fees', section: 'dues' },
  { id: 'mark-active', label: 'Mark it Active', section: 'profile' },
];
