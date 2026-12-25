import { signal } from '@angular/core';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { AuthService } from '../../core/services/auth.service';
import { CurrentHomeService } from '../../core/services/current-home';
import { ChatState, DocumentChatService } from '../../core/services/document-chat.service';
import { LibraryService } from '../../core/services/library.service';

/** Shared by the 035 specs and stories. Every association here is invented. */
export const chatState = (over: Partial<ChatState> = {}): ChatState => ({
  available: true, blocked: null, leftToday: 30, resetsAt: '2026-12-24T00:00:00Z', canManage: false,
  ownersCanAsk: null, usedThisMonth: null, monthlyLimit: null, ...over,
});

export const managing = (over: Partial<ChatState> = {}) => chatState({ canManage: true, ownersCanAsk: false, usedThisMonth: 42, monthlyLimit: 500, ...over });

export const ANSWER = `The association replaces roofs, and an owner pays only for damage they cause.

- **Association:** maintains, repairs and replaces the roofs and siding of the homes. [D14 p.2]
- **Owner:** pays for the repair after damaging a roof or siding. [D14 p.2]

These are Sakura Heights rules. The master declaration doesn't cover roofs.`;

export type Area = 'resident' | 'board' | 'company';

export function askProviders(chat: Partial<DocumentChatService>, area: Area = 'resident', library: Partial<LibraryService> = {}, role = 'BoardMember') {
  const none = convertToParamMap({});
  const map = convertToParamMap(area === 'company' ? { communityId: 'c3' } : {});
  return [
    provideRouter([{ path: '**', children: [] }]),
    { provide: DocumentChatService, useValue: chat },
    { provide: LibraryService, useValue: library },
    { provide: ActivatedRoute, useValue: { paramMap: of(map), queryParamMap: of(none), snapshot: { paramMap: map, queryParamMap: none, data: area === 'resident' ? { area } : {} } } },
    { provide: CurrentHomeService, useValue: { current: signal({ communityId: 'c1' }) } },
    { provide: AuthService, useValue: { user: signal({ memberships: [{ communityId: 'c2', role, communityStatus: 'Active' }] }) } },
  ];
}
