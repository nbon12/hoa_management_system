import { signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { LibraryDetail, LibraryDocument, LibraryList, LibraryPage, LibraryService } from '../../core/services/library.service';
import { AuthService } from '../../core/services/auth.service';
import { CommunitySettingsService } from '../../core/services/community-settings.service';

/** Shared by the 033 specs and stories. Every association and document here is invented. */
export function doc(over: Partial<LibraryDocument> = {}): LibraryDocument {
  return {
    id: 'd1', number: 12, title: 'Community Rules', category: 'Rules', authority: 'Rules', visibility: 'Board', effectiveDate: '2024-03-15',
    fileSizeLabel: '1 MB', pageCount: 4, pagesConverted: 4, conversionStatus: 'Converted', conversionError: null, conversionRetryAt: null, reviewStatus: 'Draft',
    createdAt: '2026-12-01T12:00:00Z', ...over,
  };
}

export function listOf(items: LibraryDocument[], over: Partial<LibraryList> = {}): LibraryList {
  return {
    items, total: items.length, limit: 25, offset: 0, counts: { all: items.length, needsReview: 1, failed: 0 },
    allowedVisibilities: ['Owner', 'Board'], aiConversion: true, maxFileBytes: 25 * 1024 * 1024, ...over,
  };
}

export function detailOf(document: LibraryDocument, over: Partial<LibraryDetail> = {}): LibraryDetail {
  return {
    document, summary: 'What owners may do outside.', suggestedCategory: null, suggestedVisibility: null, supersedes: null, supersededBy: null,
    reviewedBy: null, reviewedAt: null, allowedVisibilities: ['Owner', 'Board'], aiConversion: true, emptyPages: [], ...over,
  };
}

export function pageOf(pageNumber: number, over: Partial<LibraryPage> = {}): LibraryPage {
  return { pageNumber, markdown: `Text of **page ${pageNumber}** itself`, version: 1, editedAt: null, editedBy: null, ...over };
}

export const refused = (status: number, error: unknown = null) => new HttpErrorResponse({ status, error });

export function libraryProviders(library: Partial<LibraryService>, params: Record<string, string> = {}, query: Record<string, string> = {}, communities = ['c1']) {
  const map = convertToParamMap(params);
  const queryMap = convertToParamMap(query);
  return [
    provideRouter([{ path: '**', children: [] }]),
    { provide: LibraryService, useValue: library },
    { provide: ActivatedRoute, useValue: { paramMap: of(map), queryParamMap: of(queryMap), snapshot: { paramMap: map, queryParamMap: queryMap } } },
    { provide: AuthService, useValue: { user: signal({ memberships: communities.map(communityId => ({ communityId, role: 'BoardMember', communityStatus: 'Active' })) }) } },
    { provide: CommunitySettingsService, useValue: { getSettings: () => Promise.resolve({ communityName: 'Maple Court' }) } },
  ];
}
