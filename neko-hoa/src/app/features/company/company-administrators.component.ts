import { ChangeDetectorRef, Component, OnInit, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { CompanyAdministrator, CompanyInvitation, CompanyService } from '../../core/services/company.service';
import { AuthService } from '../../core/services/auth.service';
import { BoardNavigationService } from '../../core/services/board-navigation.service';
import { ToastService } from '../../core/services/toast.service';
import { landingTargetFor } from '../../core/services/landing';
import { Paged } from '../../core/services/board.service';
import { DialogComponent } from '../../shared/dialog.component';
import { ListCellDirective, ListColumn, ListTableComponent } from '../../shared/patterns/list-table.component';
import { DisabledReasonDirective } from '../../shared/disabled-reason.directive';
import { formatDateTimeInZone, formatPlainDate } from '../../shared/date-format';
import { invitationStatusLabel } from '../../shared/invitation-display';
import { RATE_LIMITED_MESSAGE, SAVE_FAILED_MESSAGE, refusalCodeOf, refusalMessage, serverMessageOf } from '../../shared/refusal-messages';
import { InviteCompanyAdminDialogComponent } from './invite-company-admin-dialog.component';

const LIMIT = 25;

type ListState = 'loading' | 'ready' | 'error';

/**
 * 030 US7 / FR-037 / brief 09: the Company administrators page (company area).
 *
 * - **Current Company Administrators**, paged: "Revoke role" on every row asks first. The last
 *   administrator's is disabled, with the `LAST_COMPANY_ADMIN` reason on hover and focus; a race is
 *   still refused in the dialog. Revoking yourself says you lose access, and then the app takes you
 *   to your landing.
 * - **Invitations**, paged: Resend (no confirmation) and Revoke (asks first).
 * - "Invite a Company Administrator": email only, never a lookup (FR-018).
 *
 * Times show in the company default time zone (FR-022).
 */
@Component({
  selector: 'app-company-administrators',
  standalone: true,
  imports: [DialogComponent, ListTableComponent, ListCellDirective, DisabledReasonDirective, InviteCompanyAdminDialogComponent],
  template: `
    <div class="page-header"><h1 class="page-title" id="ca-title" tabindex="-1">Company administrators</h1></div>
    <p class="muted ca__intro">They add communities, appoint managers and set the company defaults. The role gives no vote in any community, and doesn't show applications or what a home owes. Your company always needs at least one.</p>

    <app-list-table id="ca-admins" heading="Administrators" noun="administrators" [columns]="adminColumns" [rows]="admins()?.items ?? []" [rowKey]="adminKey" [state]="adminsState()"
                    [total]="admins()?.total ?? 0" [offset]="adminsOffset()" (pageChange)="pageAdmins($event)" (retry)="loadAdmins()">
      <button type="button" list-actions class="btn btn--primary" (click)="inviteOpen.set(true)">Invite an administrator</button>
      <ng-template appListCell="name" let-a>{{ a.name }}{{ isMe(a) ? ' (you)' : '' }}</ng-template>
      <ng-template appListCell="email" let-a>{{ a.email }}</ng-template>
      <ng-template appListCell="since" let-a>{{ granted(a) }}<br /><span class="muted">{{ a.grantedBy ? 'by ' + a.grantedBy : 'when the company was set up' }}</span></ng-template>
      <ng-template appListCell="actions" let-a>
        <button type="button" class="btn" [attr.aria-label]="revokeLabel(a)" [appDisabledReason]="lastReason()" (click)="openRevokeRole(a)">Revoke role</button>
      </ng-template>
    </app-list-table>

    <app-list-table id="ca-invitations" heading="Invitations" noun="invitations" [columns]="invitationColumns" [rows]="invitations()?.items ?? []" [rowKey]="invitationKey"
                    [state]="invitationsState()" [total]="invitations()?.total ?? 0" [offset]="invitationsOffset()" emptyHeading="No invitations."
                    (pageChange)="pageInvitations($event)" (retry)="loadInvitations()">
      <ng-template appListCell="email" let-i>{{ i.email }}</ng-template>
      <ng-template appListCell="sent" let-i>{{ time(i.sentAt) }}<br /><span class="muted">by {{ i.sentBy || 'the set-up step' }}</span></ng-template>
      <ng-template appListCell="status" let-i>
        <span class="pill">{{ status(i) }}</span>
        @if (i.expiresAt && (i.effectiveState === 'Pending' || i.effectiveState === 'Expired')) {
          <br /><span class="muted">{{ i.effectiveState === 'Expired' ? 'on' : 'until' }} {{ time(i.expiresAt) }}</span>
        }
      </ng-template>
      <ng-template appListCell="actions" let-i>
        <span class="ca__actions">
          @if (i.canResend) { <button type="button" class="btn" [attr.aria-label]="'Resend invitation to ' + i.email" (click)="resend(i)">Resend</button> }
          @if (i.canRevoke) { <button type="button" class="btn" [attr.aria-label]="'Revoke invitation to ' + i.email" (click)="openRevokeInvitation(i)">Revoke</button> }
          @if (!i.canResend && !i.canRevoke) { <span class="muted">No actions</span> }
        </span>
        @if (rateLimitedId() === i.id) { <span class="field-error" role="alert">{{ rateLimitedMessage }}</span> }
      </ng-template>
    </app-list-table>

    @if (inviteOpen()) {
      <app-invite-company-admin-dialog (done)="onInvited($event)" (cancelled)="inviteOpen.set(false)" (closeAfterRefusal)="reloadAfterRefusal()" />
    }

    @if (revokeRole(); as a) {
      <app-dialog [heading]="isMe(a) ? 'Revoke your own Company Administrator role?' : 'Revoke ' + a.name + '\\'s Company Administrator role?'" (dismiss)="closeRevokeRole()">
        @if (dialogError()) { <p class="dlg-refusal field-error" role="alert" tabindex="-1">{{ dialogError() }}</p> }
        <div class="dlg-section">
          <h3>What happens</h3>
          <ul>
            @if (isMe(a)) {
              <li>You lose the Company Administrator role on your next request.</li>
              <li>After that, you can't open the company area.</li>
              <li>Any scheduled or pending invitations you sent that only a Company Administrator can send are revoked.</li>
            } @else {
              <li>{{ a.name }} loses the Company Administrator role on their next request.</li>
              <li>After that, {{ a.name }} can't open the company area.</li>
              <li>Any scheduled or pending invitations {{ a.name }} sent that only a Company Administrator can send are revoked.</li>
            }
          </ul>
        </div>
        <div class="dlg-section">
          <h3>What doesn't change</h3>
          <ul>
            @if (isMe(a)) { <li>Your account isn't deleted.</li> }
            @else { <li>{{ a.name }} keeps their account and their community roles. Community roles are separate from this role.</li> }
            @if (remaining(a)) { <li>The company still has a Company Administrator: {{ remaining(a) }}.</li> }
          </ul>
        </div>
        <div class="dlg-actions">
          @if (dialogClose()) {
            <button type="button" class="btn btn--primary" (click)="closeRefusedRevoke()">Close</button>
          } @else {
            <button type="button" class="btn btn--danger" [disabled]="busy()" (click)="confirmRevokeRole(a)">{{ busy() ? 'Revoking…' : (isMe(a) ? 'Revoke my role' : 'Revoke role') }}</button>
            <button type="button" class="btn" [disabled]="busy()" (click)="closeRevokeRole()">Cancel</button>
            @if (dialogRateLimited()) { <span class="field-error" role="alert">{{ rateLimitedMessage }}</span> }
          }
        </div>
      </app-dialog>
    }

    @if (revokeInvitation(); as i) {
      <app-dialog [heading]="'Revoke the invitation to ' + i.email + '?'" (dismiss)="closeRevokeInvitation()">
        @if (dialogError()) { <p class="dlg-refusal field-error" role="alert" tabindex="-1">{{ dialogError() }}</p> }
        <div class="dlg-section">
          <h3>What happens</h3>
          <ul>
            <li>The link in the invitation email stops working at once.</li>
            <li>{{ i.email }} can't use it to become a Company Administrator.</li>
          </ul>
        </div>
        <div class="dlg-section">
          <h3>What doesn't change</h3>
          <ul><li>You can send {{ i.email }} a new invitation later.</li></ul>
        </div>
        <div class="dlg-actions">
          @if (dialogClose()) {
            <button type="button" class="btn btn--primary" (click)="reloadAfterRefusal()">Close</button>
          } @else {
            <button type="button" class="btn btn--danger" [disabled]="busy()" (click)="confirmRevokeInvitation(i)">{{ busy() ? 'Revoking…' : 'Revoke invitation' }}</button>
            <button type="button" class="btn" [disabled]="busy()" (click)="closeRevokeInvitation()">Cancel</button>
            @if (dialogRateLimited()) { <span class="field-error" role="alert">{{ rateLimitedMessage }}</span> }
          }
        </div>
      </app-dialog>
    }
  `,
  styles: [`
    :host { display: flex; flex-direction: column; gap: 14px; }
    .ca__intro { max-width: 80ch; }
    .ca__actions { display: inline-flex; flex-wrap: wrap; gap: 8px; }
  `],
})
export class CompanyAdministratorsComponent implements OnInit {
  private company = inject(CompanyService);
  private auth = inject(AuthService);
  private nav = inject(BoardNavigationService);
  private toasts = inject(ToastService);
  private router = inject(Router);
  private cdr = inject(ChangeDetectorRef);

  readonly adminColumns: ListColumn[] = [{ key: 'name', label: 'Name' }, { key: 'email', label: 'Email' }, { key: 'since', label: 'Since' }, { key: 'actions', label: 'Actions' }];
  readonly invitationColumns: ListColumn[] = [{ key: 'email', label: 'Email' }, { key: 'sent', label: 'Sent' }, { key: 'status', label: 'Status' }, { key: 'actions', label: 'Actions' }];
  readonly adminKey = (a: CompanyAdministrator) => a.userId;
  readonly invitationKey = (i: CompanyInvitation) => i.id;
  readonly rateLimitedMessage = RATE_LIMITED_MESSAGE;

  readonly admins = signal<Paged<CompanyAdministrator> | null>(null);
  readonly adminsState = signal<ListState>('loading');
  readonly adminsOffset = signal(0);
  readonly invitations = signal<Paged<CompanyInvitation> | null>(null);
  readonly invitationsState = signal<ListState>('loading');
  readonly invitationsOffset = signal(0);
  readonly timeZoneId = signal<string | null>(null);
  readonly rateLimitedId = signal<string | null>(null);

  readonly inviteOpen = signal(false);
  readonly revokeRole = signal<CompanyAdministrator | null>(null);
  readonly revokeInvitation = signal<CompanyInvitation | null>(null);
  readonly busy = signal(false);
  readonly dialogError = signal<string | null>(null);
  readonly dialogClose = signal(false);
  readonly dialogRateLimited = signal(false);
  /** After a race or FORBIDDEN: "Close" re-reads the page (which may move the person to their landing). */
  private closeReloads = false;

  /** US7-S3: with one administrator left, "Revoke role" is disabled with this reason. */
  readonly lastReason = computed(() => ((this.admins()?.total ?? 0) <= 1 ? refusalMessage('LAST_COMPANY_ADMIN') : null));

  ngOnInit(): void {
    setTimeout(() => document.getElementById('ca-title')?.focus());
    void this.loadAdmins();
    void this.loadInvitations();
    void this.company.getDefaults().then(d => this.timeZoneId.set(d.timeZoneId), () => undefined);
  }

  isMe(a: CompanyAdministrator): boolean {
    return a.userId === this.auth.user()?.id;
  }

  revokeLabel(a: CompanyAdministrator): string {
    return this.isMe(a) ? 'Revoke role, you' : `Revoke role, ${a.name}`;
  }

  granted(a: CompanyAdministrator): string {
    return formatPlainDate(a.grantedAt);
  }

  time(iso: string | null): string {
    return iso ? formatDateTimeInZone(iso, this.timeZoneId()) : '—';
  }

  status(i: CompanyInvitation): string {
    return invitationStatusLabel(i);
  }

  /** The administrators who stay, as the dialog names them: "Robin Hale (you)", "Casey Novak". */
  remaining(target: CompanyAdministrator): string {
    const others = (this.admins()?.items ?? []).filter(a => a.userId !== target.userId).map(a => `${a.name}${this.isMe(a) ? ' (you)' : ''}`);
    return others.length <= 1 ? (others[0] ?? '') : `${others.slice(0, -1).join(', ')} and ${others[others.length - 1]}`;
  }

  async loadAdmins(): Promise<void> {
    if (!this.admins()) this.adminsState.set('loading');
    try {
      this.admins.set(await this.company.getAdministrators(LIMIT, this.adminsOffset()));
      this.adminsState.set('ready');
    } catch (err) {
      if (!this.refusedPage(err)) this.adminsState.set('error');
    }
  }

  async loadInvitations(): Promise<void> {
    if (!this.invitations()) this.invitationsState.set('loading');
    try {
      this.invitations.set(await this.company.getInvitations({ limit: LIMIT, offset: this.invitationsOffset() }));
      this.invitationsState.set('ready');
    } catch (err) {
      if (!this.refusedPage(err)) this.invitationsState.set('error');
    }
  }

  pageAdmins(offset: number): void {
    this.adminsOffset.set(offset);
    void this.loadAdmins();
  }

  pageInvitations(offset: number): void {
    this.invitationsOffset.set(offset);
    void this.loadInvitations();
  }

  /** Resend has no confirmation; focus stays on the button. */
  async resend(i: CompanyInvitation): Promise<void> {
    this.rateLimitedId.set(null);
    try {
      await this.company.resendInvitation(i.id);
      this.toasts.show(`Invitation sent again to ${i.email}. The earlier link no longer works.`);
    } catch (err) {
      const code = refusalCodeOf(err);
      if (code === 'RATE_LIMITED') {
        this.rateLimitedId.set(i.id);
        return;
      }
      this.toasts.show(code === null
        ? "Couldn't resend the invitation. Check your connection and try again."
        : refusalMessage(code, { audience: 'companyAdmin', surface: 'action', email: i.email }));
    }
    await this.loadInvitations();
  }

  onInvited(message: string): void {
    this.inviteOpen.set(false);
    this.toasts.show(message);
    this.focusAfterRender('ca-invitations');
    void this.loadInvitations();
  }

  openRevokeRole(a: CompanyAdministrator): void {
    if (this.lastReason()) return;
    this.resetDialog();
    this.revokeRole.set(a);
  }

  closeRevokeRole(): void {
    if (!this.busy()) this.revokeRole.set(null);
  }

  /** A refused revoke: your own (last one) returns to the page; a race or FORBIDDEN re-reads it. */
  closeRefusedRevoke(): void {
    this.revokeRole.set(null);
    if (this.closeReloads) this.reloadAfterRefusal();
  }

  async confirmRevokeRole(a: CompanyAdministrator): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.dialogError.set(null);
    this.dialogRateLimited.set(false);
    try {
      await this.company.revokeAdministrator(a.userId);
    } catch (err) {
      this.busy.set(false);
      const code = refusalCodeOf(err);
      if (code === 'LAST_COMPANY_ADMIN') {
        const self = this.isMe(a);
        this.closeReloads = !self;
        this.showDialogRefusal(refusalMessage(code, self ? {} : { variant: 'race', personName: a.name }));
      } else {
        this.onDialogError(err);
      }
      return;
    }
    this.busy.set(false);
    this.revokeRole.set(null);
    if (this.isMe(a)) {
      // FR-036a: the next request is refused; go to the landing now.
      this.toasts.show("You're no longer a Company Administrator.");
      const user = await this.auth.refreshCurrentUser().catch(() => this.auth.user());
      const target = landingTargetFor(user);
      this.nav.setActiveCommunity(target.activeCommunityId);
      await this.router.navigate(target.commands);
      return;
    }
    this.toasts.show(`${a.name} is no longer a Company Administrator.`);
    this.focusAfterRender('ca-admins');
    await this.loadAdmins();
  }

  openRevokeInvitation(i: CompanyInvitation): void {
    this.resetDialog();
    this.revokeInvitation.set(i);
  }

  closeRevokeInvitation(): void {
    if (!this.busy()) this.revokeInvitation.set(null);
  }

  async confirmRevokeInvitation(i: CompanyInvitation): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.dialogError.set(null);
    this.dialogRateLimited.set(false);
    try {
      await this.company.revokeInvitation(i.id);
      this.busy.set(false);
      this.revokeInvitation.set(null);
      this.toasts.show(`Invitation to ${i.email} revoked.`);
    } catch (err) {
      this.busy.set(false);
      if (refusalCodeOf(err) === 'INVITATION_INVALID') {
        this.revokeInvitation.set(null);
        this.toasts.show(refusalMessage('INVITATION_INVALID', { audience: 'companyAdmin' }));
      } else {
        this.onDialogError(err);
        return;
      }
    }
    this.focusAfterRender('ca-invitations');
    await this.loadInvitations();
  }

  /** "Close" after a refusal such as FORBIDDEN: re-read the page. */
  reloadAfterRefusal(): void {
    this.inviteOpen.set(false);
    this.revokeRole.set(null);
    this.revokeInvitation.set(null);
    void this.loadAdmins();
    void this.loadInvitations();
  }

  private resetDialog(): void {
    this.dialogError.set(null);
    this.dialogClose.set(false);
    this.dialogRateLimited.set(false);
    this.closeReloads = false;
  }

  private onDialogError(err: unknown): void {
    const code = refusalCodeOf(err);
    if (code === 'RATE_LIMITED') {
      this.dialogRateLimited.set(true);
      return;
    }
    if (code === null) {
      this.dialogError.set(SAVE_FAILED_MESSAGE);
      return;
    }
    this.closeReloads = true;
    this.showDialogRefusal(code === 'FORBIDDEN' ? refusalMessage(code, { surface: 'action' }) : serverMessageOf(err) ?? refusalMessage(code));
  }

  private showDialogRefusal(message: string): void {
    this.dialogError.set(message);
    this.dialogClose.set(true);
  }

  /** A 403 on a list: the person no longer holds the role (US7-S2). */
  private refusedPage(err: unknown): boolean {
    if (refusalCodeOf(err) !== 'FORBIDDEN') return false;
    this.toasts.show(refusalMessage('FORBIDDEN', { surface: 'page' }));
    const target = landingTargetFor(this.auth.user());
    this.nav.setActiveCommunity(target.activeCommunityId);
    void this.router.navigate(target.commands);
    return true;
  }

  /** Renders first, so a closing dialog's own focus return runs before this one. */
  private focusAfterRender(list: 'ca-admins' | 'ca-invitations'): void {
    this.cdr.detectChanges();
    setTimeout(() => document.querySelector<HTMLElement>(`#${list} h2`)?.focus());
  }
}
