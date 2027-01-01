import { Signal, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';
import { BoardNavigationService } from '../../core/services/board-navigation.service';
import { boardMemberships } from '../../core/services/landing';
import { SettingsMode } from './community-settings-context';

export interface SettingsAddress {
  mode: SettingsMode;
  communityId: Signal<string | null>;
  /** Router commands for the settings page, without a section. */
  base: Signal<string[]>;
}

/**
 * Which community a settings page or one of its sub-pages is about. Company area: the address names
 * it. Board mode: the active community, or the only one this person manages.
 */
export function injectSettingsAddress(): SettingsAddress {
  const route = inject(ActivatedRoute);
  const nav = inject(BoardNavigationService);
  const auth = inject(AuthService);
  const params = toSignal(route.paramMap, { initialValue: route.snapshot.paramMap });
  const mode: SettingsMode = route.snapshot.data['settingsMode'] === 'board' ? 'board' : 'company';
  const communityId = computed<string | null>(() => {
    if (mode === 'company') return params().get('communityId');
    const active = nav.activeCommunityId();
    if (active) return active;
    const managed = Array.from(new Set(boardMemberships(auth.user())
      .filter(m => m.role === 'CommunityManager').map(m => m.communityId)));
    return managed.length === 1 ? managed[0] : null;
  });
  const base = computed(() => mode === 'company'
    ? ['/app/company/communities', communityId() ?? '', 'settings']
    : ['/app/board/settings']);
  return { mode, communityId, base };
}
