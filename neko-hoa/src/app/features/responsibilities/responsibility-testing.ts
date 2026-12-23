import { Responsibility, ResponsibilityList } from '../../core/services/responsibility.service';

/** Shared by the 036 specs and stories. Every association and document here is invented. */
export function rowOf(over: Partial<Responsibility> = {}): Responsibility {
  return {
    id: 'r1', item: 'Roofs and siding', aliases: ['shingles'], maintains: { party: 'Community', communityId: 'c1', label: 'Maple Court' },
    pays: { party: 'Owner', communityId: null, label: 'The owner' }, insures: { party: 'Unknown', communityId: null, label: 'Not stated' },
    confidence: 'Documented', notes: null, visibility: 'Owner', status: 'Proposed', drafted: true, decidedBy: null, decidedAt: null, version: 3,
    sources: [{ documentId: 'd1', number: 12, title: 'Covenants', pageNumber: 2, section: '3.1', excerpt: 'repairs the roofs' }], ...over,
  };
}

export function rowsOf(items: Responsibility[], over: Partial<ResponsibilityList> = {}): ResponsibilityList {
  return {
    items, total: items.length, limit: 25, offset: 0, counts: { proposed: items.length, accepted: 0, rejected: 0 }, canDecide: true, draftingAvailable: true,
    associations: [{ id: 'c1', name: 'Maple Court' }, { id: 'c0', name: 'Maple Master' }], allowedVisibilities: ['Owner', 'Board'], ...over,
  };
}
