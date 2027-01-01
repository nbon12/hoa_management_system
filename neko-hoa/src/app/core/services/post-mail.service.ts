import { Injectable, inject, signal } from '@angular/core';
import { PostsService } from './posts.service';

export interface PostMailState {
  title: string;
  total: number;
  sent: number;
  failed: number;
  /** `waiting`: this app stopped sending, and the server sends the rest within half an hour. */
  phase: 'sending' | 'done' | 'waiting';
}

/**
 * 040 FR-010: has the server send the emails of a post in short turns while the app is open, because the server
 * gets no time to work once it has answered. It lives above the pages, so the editor can go on working.
 */
@Injectable({ providedIn: 'root' })
export class PostMailService {
  private posts = inject(PostsService);
  readonly state = signal<PostMailState | null>(null);
  private run = 0;

  async send(communityId: string, post: { id: string; title: string; emailedCount: number | null }): Promise<void> {
    const total = post.emailedCount ?? 0;
    if (!total) return;
    const run = ++this.run;
    // A newer post takes over the message. The emails of this one still go out.
    const show = (part: Partial<PostMailState>) => {
      if (run === this.run) this.state.update(s => ({ ...(s ?? { title: post.title, total, sent: 0, failed: 0, phase: 'sending' }), ...part }));
    };
    this.state.set(null);
    show({});
    try {
      for (let before = Infinity; ;) {
        const p = await this.posts.sendEmails(communityId, post.id);
        show({ total: p.total, sent: p.sent, failed: p.failed });
        if (!p.remaining) return show({ phase: 'done' });
        // No progress in a whole turn: the job is sending them, or the mail service is slow. Leave it to the job.
        if (p.remaining >= before) return show({ phase: 'waiting' });
        before = p.remaining;
      }
    } catch {
      show({ phase: 'waiting' });
    }
  }

  /** Sends the emails to people who are going to an event. They were counted already, so no progress is shown. */
  async sendQuietly(communityId: string, postId: string): Promise<void> {
    try {
      for (let before = Infinity, left = before; left; before = left) {
        left = (await this.posts.sendEmails(communityId, postId)).remaining;
        if (left >= before) return; // the job does the rest
      }
    } catch { /* the job does the rest */ }
  }

  /** Called when the message was on screen and the person leaves it. One that is still sending stays. */
  seen(): void {
    if (this.state()?.phase !== 'sending') this.state.set(null);
  }
}
