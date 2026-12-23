import { signal } from '@angular/core';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { AccessPreview, AiConnection, AiConnectionService, AiConnections } from '../../core/services/ai-connection.service';
import { AuthService } from '../../core/services/auth.service';

/** Shared by the 034 specs and stories. Every association here is invented. */
export const SERVER = 'https://api.nekohoa.example/mcp';

export const connection = (over: Partial<AiConnection> = {}): AiConnection => ({
  id: 'a1', name: 'Claude', host: 'claude.ai', connectedAt: '2026-12-01T12:00:00Z', lastUsedAt: '2026-12-20T12:00:00Z', ...over,
});

export const connections = (items: AiConnection[] = [], over: Partial<AiConnections> = {}): AiConnections =>
  ({ enabled: true, serverUrl: SERVER, items, total: items.length, ...over });

export const access = (over: Partial<AccessPreview> = {}): AccessPreview => ({
  clientName: 'Claude', sentTo: 'claude.ai', isLocalApp: false,
  communities: [{ name: 'Maple Court', level: 'Board' }, { name: 'Juniper Ridge Master', level: 'Owner' }], ...over,
});

export const QUERY = {
  client_id: 'https://claude.ai/client', redirect_uri: 'https://claude.ai/cb', response_type: 'code', code_challenge: 'abc',
  code_challenge_method: 'S256', state: 's1', resource: SERVER, scope: 'documents:read',
};

export function aiProviders(service: Partial<AiConnectionService>, query: Record<string, string> = {}, auth: Partial<AuthService> = {}) {
  return [
    provideRouter([{ path: '**', children: [] }]),
    { provide: AiConnectionService, useValue: service },
    { provide: ActivatedRoute, useValue: { queryParamMap: of(convertToParamMap(query)), snapshot: { queryParamMap: convertToParamMap(query) } } },
    { provide: AuthService, useValue: { user: signal({ email: 'pat@example.test', initials: 'PA' }), ...auth } },
  ];
}
