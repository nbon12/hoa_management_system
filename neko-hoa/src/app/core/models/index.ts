// ─── Shared primitives ───────────────────────────────────────────────────────
export type ISODate = string; // "2026-05-01"

// ─── Auth ────────────────────────────────────────────────────────────────────
/** 030 data-model.md: a community's lifecycle status. */
export type CommunityStatus = 'Onboarding' | 'Active' | 'Archived';

/**
 * 030 R11 (contracts/invitations-and-auth.md): where the app goes after sign-in, computed by the
 * server's `LandingRule` in FR-036a's order. The client follows it (`landingTargetFor`).
 */
export type Landing = 'Board' | 'Company' | 'Resident' | 'NotLive' | 'NoHome';

// 025: an active community membership the user holds. Drives board mode-toggle
// visibility (FR-020) and the board nav set (FR-024/FR-025), all derived client-side
// from the login/refresh response (research.md R6).
export interface CommunityMembershipSummary {
  communityId: string;
  communityName: string;
  role: string; // CommunityRole name: Resident | BoardMember | CommunityManager | Accountant
  /** 030 FR-036b: Onboarding and Active are listed; the server leaves Archived out. */
  communityStatus?: CommunityStatus;
}

/** 030: a home linked to the user. Onboarding homes are left out by the server (FR-012a). */
export interface UserPropertySummary {
  id: string;
  accountNumber: string;
  address: string;
  communityId?: string;
  communityName?: string;
  communityStatus?: CommunityStatus;
}

export type UserMode = 'Resident' | 'Board';

export interface CurrentUser {
  id: string;
  firstName: string;
  lastName: string;
  email: string;
  initials: string;
  // 025: persisted last-used mode (FR-022) and active memberships.
  lastActiveMode: UserMode;
  memberships: CommunityMembershipSummary[];
  // 030 R11: always filled by `AuthService.applySession`. Optional so that 025-era fixtures and
  // backends without spec 030 still type-check; `landing` absent means "use the 025 rule".
  /** Homes in Active and Archived communities. */
  properties?: UserPropertySummary[];
  isCompanyAdministrator?: boolean;
  landing?: Landing | null;
}

// ─── Property ────────────────────────────────────────────────────────────────
export interface Property {
  accountNumber: string;
  communityId: string;
  communityName: string;
  address: string;
  city: string;
  state: string;
  zip: string;
  lot: string;
  phase: string | null;
  section: string;
  block: string | null;
  fiscalYear: number;
  yearBuilt: number;
  status: 'active' | 'inactive' | 'retired';
  monthlyAssessment: number;
  annualAssessment: number;
  assessmentDueDay: number;
  lateFeeAmount: number;
  lateFeeGraceDays: number;
  financeChargeRate: number; // percent per annum
}

export interface Owner {
  firstName: string;
  lastName: string;
  ownerName2: string | null;
  memberSince: string | null;
  accountNumber: string;
  communityName: string;
  propertyAddress: string;
  votingRights: boolean;
  email: string;
  phone: string | null;
  mailingToProperty: boolean;
  paperlessStatements: boolean;
  smsReminders: boolean;
  /** 019-C FR-C6: a new email waiting for its confirmation code; it is not applied until confirmed. */
  pendingEmail?: string | null;
}

export interface AddressHistory {
  event: 'created' | 'change';
  address: string;
  date: ISODate;
}

export interface DirectoryField {
  key: string;
  label: string;
  value: string;
  shared: boolean;
}

// ─── Payments / Ledger ───────────────────────────────────────────────────────
export type LedgerEntryType = 'Regular Assessment' | 'Payment' | 'Late Fee' | 'Finance Charge' | 'Other';

export interface LedgerEntry {
  id: string;
  type: LedgerEntryType;
  date: ISODate;
  docNumber: string;
  description: string;
  charge: number | null;
  payment: number | null;
  balance: number;
}

/** A home's charges and payments between two dates, and the balance before and after them. */
export interface Statement {
  startDate: ISODate;
  endDate: ISODate;
  openingBalance: number;
  totalCharges: number;
  totalPayments: number;
  closingBalance: number;
  /** Newest first. */
  entries: LedgerEntry[];
}

// ─── Community ───────────────────────────────────────────────────────────────
export type AnnouncementCategory = 'Board' | 'Maintenance' | 'Events' | 'Emergencies';

export interface Announcement {
  id: string;
  title: string;
  body: string;
  /** The moment it was published, to show in `timeZoneId`. */
  publishedAt: string;
  timeZoneId: string;
  category: AnnouncementCategory;
  pinned: boolean;
  authorInitials: string;
  authorLabel: string;
}

export interface Poll {
  question: string;
  options: { label: string; percent: number }[];
  totalVotes: number;
  closesLabel: string;
}

export type ViolationStatus = 'open' | 'closed';
export type ViolationCategory = 'Maintenance' | 'Landscape' | 'Architectural' | 'Parking' | 'Noise' | 'Other';

export interface Violation {
  id: string;
  issue: string;
  date: ISODate;
  category: ViolationCategory;
  status: ViolationStatus;
}

export type EventCategory = 'Board' | 'Amenity' | 'Social' | 'Maintenance';

export interface CalendarEvent {
  id: string;
  title: string;
  /** The moment it starts, and the community's time zone to show it in. */
  startsAt: string;
  timeZoneId: string;
  /** The day it starts on in the community: "2026-05-20". */
  date: ISODate;
  location: string;
  description: string;
  category: EventCategory;
  /** Whether it asks residents if they're coming. */
  rsvpEnabled: boolean;
  going: number;
  /** This person's answer. Null when they haven't given one. */
  attending: boolean | null;
}

export type DocumentCategory = 'Forms' | 'Insurance' | 'Budgets' | 'Rules' | 'Minutes' | 'Governing' | 'Financials' | 'Contracts' | 'Pinned';

export interface HOADocument {
  id: string;
  name: string;
  category: DocumentCategory;
  effectiveDate: ISODate;
  fileSizeLabel: string;
  pinned: boolean;
  url: string | null;
}

// ─── Dashboard summary ───────────────────────────────────────────────────────
export interface DashboardSummary {
  currentBalance: number;
  /** Null for a retired home, which has no more dues (038). */
  balanceDueDate: ISODate | null;
  openViolations: number;
  nextEvent: { title: string; date: ISODate } | null;
  documentCount: number;
  newDocumentsThisMonth: number;
  pinnedAnnouncement: Announcement | null;
  thisWeekEvents: CalendarEvent[];
  recentActivity: LedgerEntry[];
  communityExpenses: { label: string; color: string; amount: number }[];
  /** 029 FR-017: open architectural requests with an unanswered board question. */
  architecturalInfoRequested: { count: number; applicationId: string | null };
}

// ─── Resident architectural requests (029) ──────────────────────────────────
export * from './resident-arc.models';
