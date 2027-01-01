import { Component, computed, inject, input, output, signal } from '@angular/core';
import { PostMailService } from '../../../core/services/post-mail.service';
import { PostKind, PostsService } from '../../../core/services/posts.service';
import { ToastService } from '../../../core/services/toast.service';
import { ConfirmDialogComponent } from '../../../shared/patterns/confirm-dialog.component';
import { RATE_LIMITED_MESSAGE, SAVE_FAILED_MESSAGE, refusalCodeOf, serverMessageOf } from '../../../shared/refusal-messages';

/** 040 US1-AS8: asks before a post is removed, and removes it. Used by the list and by the post's own page. */
@Component({
  selector: 'app-remove-post-dialog',
  standalone: true,
  imports: [ConfirmDialogComponent],
  template: `
    <app-confirm-dialog [heading]="'Remove “' + post().title + '”?'" [confirmLabel]="'Remove ' + post().kind" busyLabel="Removing…" [danger]="true"
                        [happens]="happens()" [unchanged]="unchanged()" [note]="note" [busy]="busy()" [refusal]="refusal()" [canRetry]="canRetry()" [fallbackFocus]="fallbackFocus()"
                        (confirmed)="remove()" (dismissed)="dismissed.emit()" />
  `,
})
export class RemovePostDialogComponent {
  private posts = inject(PostsService);
  private toasts = inject(ToastService);
  private mail = inject(PostMailService);

  readonly communityId = input.required<string>();
  readonly post = input.required<{ id: string; kind: PostKind; title: string; status: string; going: number | null; startsAt: string | null }>();
  readonly fallbackFocus = input<HTMLElement | null>(null);
  readonly removed = output<void>();
  readonly dismissed = output<void>();

  readonly note = ["You can't bring it back."];
  readonly happens = computed(() => [
    this.post().status !== 'published' ? 'Residents will never see it.'
      : this.post().kind === 'event' ? "It leaves the residents' calendar." : 'Residents can no longer see it.',
    ...(this.told() ? [`${this.told() === 1 ? 'The person who is going gets' : `The ${this.told()} people who are going get`} an email that it won't take place.`] : []),
  ]);
  /** How many people who are going would be told: those of a published event that hasn't started. */
  private readonly told = computed(() => {
    const p = this.post();
    return p.status === 'published' && p.startsAt && new Date(p.startsAt) > new Date() ? p.going ?? 0 : 0;
  });
  readonly unchanged = computed(() => this.post().status === 'published' ? ["Emails already sent can't be called back."] : []);
  readonly busy = signal(false);
  readonly refusal = signal('');
  readonly canRetry = signal(false);

  async remove(): Promise<void> {
    const { id, kind, title } = this.post();
    this.busy.set(true);
    this.refusal.set('');
    try {
      const { notified } = await this.posts.remove(this.communityId(), kind, id);
      this.toasts.show(`“${title}” is removed.${notified ? ` ${notified === 1 ? '1 person is' : `${notified} people are`} being emailed.` : ''}`);
      if (notified) void this.mail.sendQuietly(this.communityId(), id);
      this.removed.emit();
    } catch (err) {
      const code = refusalCodeOf(err);
      // The server says the same about a post that is gone and one this person may no longer change.
      this.refusal.set(code === 'FORBIDDEN' ? "You can't remove this any more. Someone may have removed it already."
        : code === 'RATE_LIMITED' ? RATE_LIMITED_MESSAGE : (code && serverMessageOf(err)) || SAVE_FAILED_MESSAGE);
      this.canRetry.set(!code || code === 'RATE_LIMITED');
    } finally {
      this.busy.set(false);
    }
  }
}
