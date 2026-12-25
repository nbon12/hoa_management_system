import { Confidence, Party, PartyValue, ResponsibilitySource } from '../../core/services/responsibility.service';

// 036: how the responsibility list reads on screen.

export const CONFIDENCES: Record<Confidence, { label: string; help: string }> = {
  Confirmed: { label: 'Checked', help: 'The documents say so, and a board member checked it.' },
  Documented: { label: 'In the documents', help: 'The documents say so. Accepting the row marks it as checked.' },
  Operational: { label: 'Common practice', help: "It's how things are done. The documents don't settle it." },
  Conflict: { label: 'Documents disagree', help: 'Say in the notes what each document says.' },
};

export interface PartyOption { value: string; label: string }

const OTHERS: PartyOption[] = [
  { value: 'Owner', label: 'The owner' },
  { value: 'City', label: 'The city' },
  { value: 'Utility', label: 'A utility' },
  { value: 'Unknown', label: 'Not stated' },
];

/** One list to choose from: each association by name, the open "which one?", then everyone else. */
export function partyOptions(associations: { id: string; name: string }[]): PartyOption[] {
  return [...associations.map(a => ({ value: `Community:${a.id}`, label: a.name })),
    { value: 'Community', label: 'An association, not clear which' }, ...OTHERS];
}

export const partyKey = (v: PartyValue): string => (v.communityId ? `${v.party}:${v.communityId}` : v.party);

export function partyFrom(key: string): PartyValue {
  const [party, communityId] = key.split(':');
  return { party: party as Party, communityId: communityId ?? null };
}

export const sourceLabel = (s: ResponsibilitySource): string => `D${s.number} p.${s.pageNumber}${s.section ? ` §${s.section}` : ''}`;
