import { HttpErrorResponse } from '@angular/common/http';
import { DocumentVisibility, LibraryDocument } from '../../core/services/library.service';

// 033: how the library's values read on screen.

export const CATEGORIES = ['Governing', 'Rules', 'Forms', 'Minutes', 'Budgets', 'Financials', 'Insurance', 'Contracts'] as const;

export const AUTHORITIES: readonly { value: string; label: string }[] = [
  { value: 'Statute', label: 'State law' },
  { value: 'Declaration', label: 'Declaration (CC&Rs)' },
  { value: 'Articles', label: 'Articles of incorporation' },
  { value: 'Bylaws', label: 'Bylaws' },
  { value: 'Rules', label: 'Rules and policies' },
  { value: 'Resolution', label: 'Board resolution' },
  { value: 'Contract', label: 'Contract' },
  { value: 'Budget', label: 'Budget' },
  { value: 'Other', label: 'Something else' },
];

export const VISIBILITIES: Record<DocumentVisibility, { label: string; who: string }> = {
  Owner: { label: 'Owners', who: 'Everyone with a home here or in one of its sub-associations, the board, managers and accountants.' },
  Board: { label: 'Board', who: 'Board members, community managers and company administrators.' },
  Manager: { label: 'Managers', who: 'Community managers and company administrators only.' },
};

/** A document's state, always in words. */
export function statusLabel(d: LibraryDocument): string {
  switch (d.conversionStatus) {
    case 'NotRequested': return 'Not searchable yet';
    case 'Pending': return 'Waiting to convert';
    case 'Converting': return `Converting · ${d.pagesConverted} of ${d.pageCount ?? '?'} pages`;
    case 'Failed': return 'Failed';
    case 'Converted': return d.reviewStatus;
  }
}

export function statusTone(d: LibraryDocument): '' | 'pill--ok' | 'pill--warn' {
  if (d.conversionStatus === 'Failed') return 'pill--warn';
  return d.conversionStatus === 'Converted' && d.reviewStatus === 'Reviewed' ? 'pill--ok' : '';
}

export const inQueue = (d: LibraryDocument): boolean => d.conversionStatus === 'Pending' || d.conversionStatus === 'Converting';

export const pagesLabel = (count: number): string => (count === 1 ? '1 page' : `${count} pages`);

/** What went wrong, in the server's words when it gave any: they say what to do about it. */
export function errorMessage(e: unknown, fallback: string): string {
  if (!(e instanceof HttpErrorResponse)) return fallback;
  if (e.status === 429) return 'Too many requests. Wait a minute, then try again.';
  if (e.status === 403) return "You don't have access to this community's documents.";
  return e.error?.errors?.[0]?.message ?? e.error?.message ?? fallback;
}

