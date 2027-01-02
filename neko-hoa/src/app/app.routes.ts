import { Routes } from '@angular/router';
import { authGuard } from './core/guards/auth.guard';
import { boardGuard } from './core/guards/board.guard';
import { companyAdminGuard } from './core/guards/company-admin.guard';
import { landingGuard } from './core/guards/landing.guard';

export const routes: Routes = [
  // Public auth routes
  { path: '',       redirectTo: '/portal', pathMatch: 'full' },
  { path: 'portal', loadComponent: () => import('./features/auth/portal-select.component').then(m => m.PortalSelectComponent) },
  { path: 'login',  loadComponent: () => import('./features/auth/login.component').then(m => m.LoginComponent) },
  { path: 'register', loadComponent: () => import('./features/auth/register.component').then(m => m.RegisterComponent) },
  // 042: getting back in. The link's token is in the URL fragment (`#t=…`).
  { path: 'forgot-password', loadComponent: () => import('./features/auth/forgot-password.component').then(m => m.ForgotPasswordComponent) },
  { path: 'unsubscribe', loadComponent: () => import('./features/auth/unsubscribe.component').then(m => m.UnsubscribeComponent) },   // 043
  { path: 'reset-password', loadComponent: () => import('./features/auth/reset-password.component').then(m => m.ResetPasswordComponent) },
  // 030 FR-022a / R6: public invitation acceptance. The token is in the URL fragment (`#t=…`).
  { path: 'invite', loadComponent: () => import('./features/invitations/invitation-page.component').then(m => m.InvitationPageComponent) },
  // 030 FR-036c: the bookmarkable company sign-in page. It grants nothing by itself.
  { path: 'company/sign-in', loadComponent: () => import('./features/auth/company-sign-in.component').then(m => m.CompanySignInComponent) },

  // 030 FR-036a steps 3–4: landings for a person with no usable home. Outside the app shell, so
  // they show no nav (brief 11 D1); matched before the `app` route below.
  { path: 'app/no-home',  canActivate: [authGuard], loadComponent: () => import('./features/landing/no-home.component').then(m => m.NoHomeComponent) },
  { path: 'app/not-live', canActivate: [authGuard], loadComponent: () => import('./features/landing/not-live.component').then(m => m.NotLiveComponent) },

  // 034 US1: an AI app sends people here to allow it to read their documents. Outside the shell.
  { path: 'connect', canActivate: [authGuard], loadComponent: () => import('./features/ai-connections/allow-access.component').then(m => m.AllowAccessComponent) },

  // Protected app shell
  {
    path: 'app',
    loadComponent: () => import('./shell/shell.component').then(m => m.ShellComponent),
    canActivate: [authGuard],
    children: [
      // 025 FR-026: the default landing is mode-aware — board mode lands on the community's
      // home (or the My Communities list), everyone else on the resident dashboard. Only this
      // empty-path entry is redirected; explicit deep links below are matched as written.
      { path: '',          pathMatch: 'full', canActivate: [landingGuard], children: [] },
      { path: 'dashboard', loadComponent: () => import('./features/dashboard/dashboard.component').then(m => m.DashboardComponent) },

      // 034: connect an AI app, for everyone who is signed in. The company area has its own address, to keep its navigation.
      { path: 'connect-ai', loadComponent: () => import('./features/ai-connections/connect-ai-page.component').then(m => m.ConnectAiPageComponent) },
      // 042: the pages of the account menu, for everyone who is signed in, with an address in each area.
      { path: 'account/notifications', loadComponent: () => import('./features/account/notifications-page.component').then(m => m.NotificationsPageComponent) },
      { path: 'company/account/notifications', canActivate: [companyAdminGuard], loadComponent: () => import('./features/account/notifications-page.component').then(m => m.NotificationsPageComponent) },
      { path: 'account/password', loadComponent: () => import('./features/account/password-page.component').then(m => m.PasswordPageComponent) },
      { path: 'company/account/password', canActivate: [companyAdminGuard], loadComponent: () => import('./features/account/password-page.component').then(m => m.PasswordPageComponent) },
      { path: 'company/connect-ai', canActivate: [companyAdminGuard], loadComponent: () => import('./features/ai-connections/connect-ai-page.component').then(m => m.ConnectAiPageComponent) },

      // Payments
      { path: 'payments/statement', loadComponent: () => import('./features/payments/statement/statement.component').then(m => m.StatementComponent) },
      { path: 'payments/one-time',  loadComponent: () => import('./features/payments/one-time/one-time.component').then(m => m.OneTimeComponent) },
      { path: 'payments/recurring', loadComponent: () => import('./features/payments/recurring/recurring.component').then(m => m.RecurringComponent) },

      // Property
      { path: 'property/info',      loadComponent: () => import('./features/property/info/property-info.component').then(m => m.PropertyInfoComponent) },
      { path: 'property/owner',     loadComponent: () => import('./features/property/owner/owner.component').then(m => m.OwnerComponent) },
      { path: 'property/directory', loadComponent: () => import('./features/property/directory/directory.component').then(m => m.DirectoryComponent) },

      // Architectural requests (029). These paths match the owner links in 027's outcome emails.
      { path: 'property/architectural',                 loadComponent: () => import('./features/property/architectural/my-requests-page.component').then(m => m.MyRequestsPageComponent) },
      { path: 'property/architectural/new',             loadComponent: () => import('./features/property/architectural/request-form.component').then(m => m.RequestFormComponent) },
      { path: 'property/architectural/drafts/:draftId', loadComponent: () => import('./features/property/architectural/request-form.component').then(m => m.RequestFormComponent) },
      { path: 'property/architectural/:id/revise',      loadComponent: () => import('./features/property/architectural/request-form.component').then(m => m.RequestFormComponent) },
      { path: 'property/architectural/:id',             loadComponent: () => import('./features/property/architectural/request-detail.component').then(m => m.RequestDetailComponent) },

      // Community
      { path: 'community/announcements', loadComponent: () => import('./features/community/announcements/announcements.component').then(m => m.AnnouncementsComponent) },
      { path: 'community/calendar',      loadComponent: () => import('./features/community/calendar/calendar.component').then(m => m.CalendarComponent) },
      { path: 'community/violations',    loadComponent: () => import('./features/community/violations/violations.component').then(m => m.ViolationsComponent) },
      { path: 'community/violations/:violationId', loadComponent: () => import('./features/community/violations/my-violation.component').then(m => m.MyViolationComponent) },
      { path: 'community/documents',     loadComponent: () => import('./features/community/documents/documents.component').then(m => m.DocumentsComponent) },
      // 035: ask a question about the documents. The board and company areas have their own addresses, below.
      { path: 'community/ask', data: { area: 'resident' }, loadComponent: () => import('./features/ask/ask-page.component').then(m => m.AskPageComponent) },

      // Board (025) — guarded by authGuard + boardGuard; role-gated routes carry requiredRoles.
      { path: 'board/home',        canActivate: [boardGuard], loadComponent: () => import('./features/board/community-home/community-home.component').then(m => m.CommunityHomeComponent) },
      { path: 'board/communities', canActivate: [boardGuard], loadComponent: () => import('./features/board/communities/communities.component').then(m => m.CommunitiesComponent) },
      // 044 FR-010: its numbers are on Community Home.
      { path: 'board/metrics', redirectTo: 'board/home' },
      { path: 'board/architectural', canActivate: [boardGuard], data: { requiredRoles: ['BoardMember', 'CommunityManager'] }, loadComponent: () => import('./features/board/architectural/applications-page.component').then(m => m.ApplicationsPageComponent) },
      { path: 'board/ask', canActivate: [boardGuard], loadComponent: () => import('./features/ask/ask-page.component').then(m => m.AskPageComponent) },
      // 040: announcements and events.
      { path: 'board/posts', canActivate: [boardGuard], data: { requiredRoles: ['BoardMember', 'CommunityManager'] }, loadComponent: () => import('./features/board/posts/posts-page.component').then(m => m.PostsPageComponent) },
      { path: 'board/posts/announcements/new', canActivate: [boardGuard], data: { requiredRoles: ['BoardMember', 'CommunityManager'], kind: 'announcement' }, loadComponent: () => import('./features/board/posts/post-page.component').then(m => m.PostPageComponent) },
      { path: 'board/posts/announcements/:postId', canActivate: [boardGuard], data: { requiredRoles: ['BoardMember', 'CommunityManager'], kind: 'announcement' }, loadComponent: () => import('./features/board/posts/post-page.component').then(m => m.PostPageComponent) },
      { path: 'board/posts/events/new', canActivate: [boardGuard], data: { requiredRoles: ['BoardMember', 'CommunityManager'], kind: 'event' }, loadComponent: () => import('./features/board/posts/post-page.component').then(m => m.PostPageComponent) },
      { path: 'board/posts/events/:postId', canActivate: [boardGuard], data: { requiredRoles: ['BoardMember', 'CommunityManager'], kind: 'event' }, loadComponent: () => import('./features/board/posts/post-page.component').then(m => m.PostPageComponent) },
      // 039: what homes owe. Every board role may look; the server decides who may change a ledger.
      { path: 'board/balances', canActivate: [boardGuard], loadComponent: () => import('./features/board/balances/balances-page.component').then(m => m.BalancesPageComponent) },
      { path: 'board/balances/:homeId', canActivate: [boardGuard], loadComponent: () => import('./features/board/balances/home-ledger-page.component').then(m => m.HomeLedgerPageComponent) },
      // 041: violations. Board members look; only a manager records one.
      { path: 'board/violations', canActivate: [boardGuard], data: { requiredRoles: ['BoardMember', 'CommunityManager'] }, loadComponent: () => import('./features/board/violations/violations-page.component').then(m => m.ViolationsPageComponent) },
      { path: 'board/violations/new', canActivate: [boardGuard], data: { requiredRoles: ['CommunityManager'] }, loadComponent: () => import('./features/board/violations/record-violation.component').then(m => m.RecordViolationComponent) },
      { path: 'board/violations/:violationId', canActivate: [boardGuard], data: { requiredRoles: ['BoardMember', 'CommunityManager'] }, loadComponent: () => import('./features/board/violations/violation-page.component').then(m => m.ViolationPageComponent) },
      // 033: the community's document library and the review screen.
      { path: 'board/documents', canActivate: [boardGuard], data: { requiredRoles: ['BoardMember', 'CommunityManager'] }, loadComponent: () => import('./features/library/library-page.component').then(m => m.LibraryPageComponent) },
      // 036: before the document address, which would take the word for an id.
      { path: 'board/documents/responsibilities', canActivate: [boardGuard], data: { requiredRoles: ['BoardMember', 'CommunityManager'] }, loadComponent: () => import('./features/responsibilities/responsibilities-page.component').then(m => m.ResponsibilitiesPageComponent) },
      { path: 'board/documents/:documentId', canActivate: [boardGuard], data: { requiredRoles: ['BoardMember', 'CommunityManager'] }, loadComponent: () => import('./features/library/document-review.component').then(m => m.DocumentReviewComponent) },
      // 030 US5 / FR-030: the old ARC settings address opens the Architectural review section; the old address is replaced.
      { path: 'board/arc-settings', pathMatch: 'full', redirectTo: 'board/settings/architectural-review' },
      // 030 T091 / R20: the old memberships page is now Community settings › Managers and memberships.
      { path: 'board/memberships', pathMatch: 'full', redirectTo: 'board/settings/managers-and-memberships' },

      // 030 FR-029 / R20: one Community settings page per community, addressed by the community in
      // the company area and by the active community in board mode. Each section has its own address.
      { path: 'board/settings', pathMatch: 'full', redirectTo: 'board/settings/profile' },
      // 038: the pages below Community settings › Homes.
      { path: 'board/settings/homes/new', canActivate: [boardGuard], data: { requiredRoles: ['CommunityManager'], settingsMode: 'board' }, loadComponent: () => import('./features/community-settings/homes/home-page.component').then(m => m.HomePageComponent) },
      { path: 'board/settings/homes/import', canActivate: [boardGuard], data: { requiredRoles: ['CommunityManager'], settingsMode: 'board' }, loadComponent: () => import('./features/community-settings/homes/homes-import.component').then(m => m.HomesImportComponent) },
      { path: 'board/settings/homes/:homeId', canActivate: [boardGuard], data: { requiredRoles: ['CommunityManager'], settingsMode: 'board' }, loadComponent: () => import('./features/community-settings/homes/home-page.component').then(m => m.HomePageComponent) },
      { path: 'board/settings/:section', canActivate: [boardGuard], data: { requiredRoles: ['CommunityManager'], settingsMode: 'board' }, loadComponent: () => import('./features/community-settings/community-settings-page.component').then(m => m.CommunitySettingsPageComponent) },

      // 030 FR-006, FR-036: a Community Manager adds a community from board mode. The role may be
      // held in any community, not just the active one.
      { path: 'board/company-defaults', canActivate: [boardGuard], data: { requiredRoles: ['CommunityManager'], roleScope: 'any', mode: 'board' }, loadComponent: () => import('./features/company/company-defaults.component').then(m => m.CompanyDefaultsComponent) },
      { path: 'board/communities/new', canActivate: [boardGuard], data: { requiredRoles: ['CommunityManager'], roleScope: 'any', variant: 'board' }, loadComponent: () => import('./features/company/add-community.component').then(m => m.AddCommunityComponent) },

      // 030 company area (FR-036): Company Administrators only.
      { path: 'company/portfolio', canActivate: [companyAdminGuard], loadComponent: () => import('./features/company/portfolio.component').then(m => m.PortfolioComponent) },
      { path: 'company/communities/new', canActivate: [companyAdminGuard], data: { variant: 'company' }, loadComponent: () => import('./features/company/add-community.component').then(m => m.AddCommunityComponent) },
      // 030 US4 / FR-025–FR-028: the company defaults; read-only for Community Managers in board mode.
      // 030 US7 / FR-037: grant and revoke the Company Administrator role.
      { path: 'company/administrators', canActivate: [companyAdminGuard], loadComponent: () => import('./features/company/company-administrators.component').then(m => m.CompanyAdministratorsComponent) },
      { path: 'company/defaults', canActivate: [companyAdminGuard], data: { mode: 'company' }, loadComponent: () => import('./features/company/company-defaults.component').then(m => m.CompanyDefaultsComponent) },
      { path: 'company/communities/:communityId/ask', canActivate: [companyAdminGuard], loadComponent: () => import('./features/ask/ask-page.component').then(m => m.AskPageComponent) },
      { path: 'company/communities/:communityId/documents', canActivate: [companyAdminGuard], loadComponent: () => import('./features/library/library-page.component').then(m => m.LibraryPageComponent) },
      { path: 'company/communities/:communityId/documents/responsibilities', canActivate: [companyAdminGuard], loadComponent: () => import('./features/responsibilities/responsibilities-page.component').then(m => m.ResponsibilitiesPageComponent) },
      { path: 'company/communities/:communityId/documents/:documentId', canActivate: [companyAdminGuard], loadComponent: () => import('./features/library/document-review.component').then(m => m.DocumentReviewComponent) },
      { path: 'company/communities/:communityId/settings', pathMatch: 'full', redirectTo: 'company/communities/:communityId/settings/profile' },
      { path: 'company/communities/:communityId/settings/homes/new', canActivate: [companyAdminGuard], data: { settingsMode: 'company' }, loadComponent: () => import('./features/community-settings/homes/home-page.component').then(m => m.HomePageComponent) },
      { path: 'company/communities/:communityId/settings/homes/import', canActivate: [companyAdminGuard], data: { settingsMode: 'company' }, loadComponent: () => import('./features/community-settings/homes/homes-import.component').then(m => m.HomesImportComponent) },
      { path: 'company/communities/:communityId/settings/homes/:homeId', canActivate: [companyAdminGuard], data: { settingsMode: 'company' }, loadComponent: () => import('./features/community-settings/homes/home-page.component').then(m => m.HomePageComponent) },
      { path: 'company/communities/:communityId/settings/:section', canActivate: [companyAdminGuard], data: { settingsMode: 'company' }, loadComponent: () => import('./features/community-settings/community-settings-page.component').then(m => m.CommunitySettingsPageComponent) },
    ]
  },

  // Catch-all
  { path: '**', redirectTo: '/portal' },
];
