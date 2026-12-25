import { computed, effect, inject, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';
import { BoardNavigationService } from '../../core/services/board-navigation.service';
import { arcContext } from '../board/architectural/arc-context';

/**
 * 033: which community's library is open. The company area names it in the address; board mode uses
 * the active community, which it keeps in the address as `?community=`, so a reload or a bookmark opens
 * the same one. The server re-checks access on every call.
 */
export function libraryContext() {
  const route = inject(ActivatedRoute);
  const router = inject(Router);
  const nav = inject(BoardNavigationService);
  const named = route.snapshot.queryParamMap?.get('community');
  if (named && inject(AuthService).user()?.memberships?.some(m => m.communityId === named)) nav.setActiveCommunity(named);
  const active = arcContext();
  const query = toSignal(route.queryParamMap, { initialValue: route.snapshot.queryParamMap });
  const params = toSignal(route.paramMap, { initialValue: route.snapshot.paramMap });
  const inCompanyArea = computed(() => params().has('communityId'));
  const communityId = computed(() => params().get('communityId') ?? active.communityId());
  effect(() => {
    const community = communityId();
    if (inCompanyArea() || !community || query().get('community') === community) return;
    untracked(() => void router.navigate([], { queryParams: { community }, queryParamsHandling: 'merge', replaceUrl: true }));
  });
  return {
    params,
    inCompanyArea,
    communityId,
    /** Router commands for the list page; append a document id for the review screen. */
    link: computed(() => (inCompanyArea() ? ['/app/company/communities', communityId()!, 'documents'] : ['/app/board/documents'])),
  };
}
