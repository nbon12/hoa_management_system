import { computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { arcContext } from '../board/architectural/arc-context';

/**
 * 033: which community's library is open. The company area names it in the address; board mode uses
 * the active community. The server re-checks access on every call.
 */
export function libraryContext() {
  const route = inject(ActivatedRoute);
  const active = arcContext();
  const params = toSignal(route.paramMap, { initialValue: route.snapshot.paramMap });
  const inCompanyArea = computed(() => params().has('communityId'));
  const communityId = computed(() => params().get('communityId') ?? active.communityId());
  return {
    params,
    inCompanyArea,
    communityId,
    /** Router commands for the list page; append a document id for the review screen. */
    link: computed(() => (inCompanyArea() ? ['/app/company/communities', communityId()!, 'documents'] : ['/app/board/documents'])),
  };
}
