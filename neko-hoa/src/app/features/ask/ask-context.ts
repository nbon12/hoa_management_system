import { computed, inject } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { CurrentHomeService } from '../../core/services/current-home';
import { arcContext } from '../board/architectural/arc-context';
import { libraryContext } from '../library/library-context';

/**
 * 035: which community a question is asked in. Board mode and the company area use the same community as their
 * Documents page; an owner asks from their selected home. The server re-checks access on every call.
 */
export function askContext() {
  if (inject(ActivatedRoute).snapshot.data['area'] === 'resident') {
    const home = inject(CurrentHomeService);
    return { communityId: computed(() => home.current()?.communityId ?? null), documentsLink: () => ['/app/community/documents'], connectLink: () => '/app/connect-ai' };
  }
  const library = libraryContext();
  const active = arcContext();
  return {
    communityId: library.communityId,
    /** Null for an accountant, who has no Documents page in board mode. */
    documentsLink: computed(() => (library.inCompanyArea() || active.managesDocuments() ? library.link() : null)),
    connectLink: computed(() => (library.inCompanyArea() ? '/app/company/connect-ai' : '/app/connect-ai')),
  };
}
