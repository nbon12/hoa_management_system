import { Component, OnInit, inject, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { HomeAlerts, NotificationGroup, NotificationItem, NotificationSettings, NotificationSettingsService } from '../../core/services/notification-settings.service';
import { RATE_LIMITED_MESSAGE, refusalCodeOf } from '../../shared/refusal-messages';
import { StatePanelComponent } from '../../shared/patterns/state-panel.component';
import { HomeTextsComponent } from './home-texts.component';

const ROLES: Record<NotificationGroup['audience'], string> = {
  resident: 'You live here', board: 'You are on the board', manager: 'You manage it', company: 'You are a Company Administrator',
};

/** 043: one person's emails, grouped by place and role. Each switch saves when it is changed. */
@Component({
  selector: 'app-notifications-page',
  standalone: true,
  imports: [NgTemplateOutlet, StatePanelComponent, HomeTextsComponent],
  template: `
    <div class="page-header"><h1 class="page-title">Notification settings</h1></div>
    @if (settings(); as s) {
      <p class="muted np__who">Emails go to {{ s.email }}. Changes are saved as you make them.</p>
      <p role="status">{{ moved() ? 'Your homes or roles changed. This page now shows the emails you can get.' : '' }}</p>
      @if (!s.groups.length) { <p>You don't get any emails that you can turn off.</p> }
      @for (group of s.groups; track key(group.audience, group.placeId)) {
        <section class="card" [attr.aria-labelledby]="'np-' + key(group.audience, group.placeId)">
          <h2 class="section-title" [id]="'np-' + key(group.audience, group.placeId)">{{ group.place }}</h2>
          <p class="muted np__role">{{ roles[group.audience] }}</p>
          <ul class="np__list">
            @for (item of group.items; track item.type) {
              <ng-container *ngTemplateOutlet="toggle; context: { $implicit: item }" />
            }
          </ul>
          @for (home of group.homes; track home.homeId) {
            <div class="np__home">
              <h3 class="section-title">Failed payments · {{ home.address }}</h3>
              <p class="field-help">When auto-pay fails or the bank returns a payment. There is one setting for the home: if you change it, it changes for everyone who lives there.</p>
              <ul class="np__list"><ng-container *ngTemplateOutlet="toggle; context: { $implicit: emailItem(home) }" /></ul>
              <app-home-texts [home]="home" (changed)="textsChanged(home.homeId, $event)" />
            </div>
          }
        </section>
      }
      <section class="card" aria-labelledby="np-always">
        <h2 class="section-title" id="np-always">Always on</h2>
        <p class="field-help np__role">You can't turn these off.</p>
        <ul class="np__always">
          @for (a of s.alwaysOn; track a.label) { <li><b>{{ a.label }}.</b> {{ a.reason }}</li> }
        </ul>
      </section>
    } @else {
      <app-state-panel [kind]="failed() ? 'error' : 'loading'" noun="your settings" (retry)="load()" />
    }

    <ng-template #toggle let-item>
      <li>
        <label class="np__toggle">
          <input type="checkbox" [checked]="item.on" (change)="change(item, $any($event.target))" />
          <span>{{ item.label }}<br /><span class="field-help">{{ item.description }}</span></span>
        </label>
        <p role="status" class="np__note" [class.field-error]="notes()[key(item.type, item.placeId)]?.failed">{{ notes()[key(item.type, item.placeId)]?.text }}</p>
      </li>
    </ng-template>
  `,
  styles: [`
    :host { display: flex; flex-direction: column; gap: 14px; }
    .card { padding: 16px; }
    .np__who { overflow-wrap: anywhere; }
    .np__role { margin: 4px 0 12px; }
    .np__list { list-style: none; display: grid; gap: 8px; }
    .np__toggle { display: flex; gap: 10px; align-items: flex-start; min-height: 44px; padding: 4px 0; cursor: pointer; overflow-wrap: anywhere; }
    .np__toggle input { width: 20px; height: 20px; flex: none; }
    .np__note { font-size: 12px; margin-left: 30px; }
    .np__home { display: grid; gap: 8px; margin-top: 20px; }
    .np__always { display: grid; gap: 8px; padding-left: 18px; }
  `],
})
export class NotificationsPageComponent implements OnInit {
  private readonly service = inject(NotificationSettingsService);
  readonly roles = ROLES;

  readonly settings = signal<NotificationSettings | null>(null);
  readonly failed = signal(false);
  /** What the last change of each switch came to. */
  readonly notes = signal<Record<string, { text: string; failed: boolean }>>({});
  /** A home or role ended while the page was open. */
  readonly moved = signal(false);

  /** Changes are saved one after the other, so the last click is what stays. */
  private saving: Promise<void> = Promise.resolve();
  private readonly clicks: Record<string, number> = {};

  ngOnInit(): void {
    void this.load();
  }

  key(a: string, b: string): string {
    return `${a}-${b}`;
  }

  async load(): Promise<void> {
    this.failed.set(false);
    try {
      this.settings.set(await this.service.load());
    } catch {
      this.failed.set(true);
    }
  }

  emailItem(home: HomeAlerts): NotificationItem {
    return { type: 'payment_failed', placeId: home.homeId, on: home.emailOn, label: 'By email', description: `Goes to the owner, ${home.ownerEmail}.` };
  }

  change(item: NotificationItem, box: HTMLInputElement): Promise<void> {
    const key = this.key(item.type, item.placeId);
    const on = box.checked;
    const click = this.clicks[key] = (this.clicks[key] ?? 0) + 1;
    this.note(key, null);
    return this.saving = this.saving.then(async () => {
      try {
        await this.service.set({ type: item.type, placeId: item.placeId, on });
        this.store(item.type, item.placeId, on);
        if (click === this.clicks[key]) this.note(key, { text: '✓ Saved', failed: false });
        if (item.type === 'payment_failed') await this.refreshTexts(item.placeId);
      } catch (err) {
        const code = refusalCodeOf(err);
        if (code === 'FORBIDDEN') {
          await this.load();
          this.moved.set(true);
        } else if (click === this.clicks[key]) {
          box.checked = this.current(item.type, item.placeId);
          const why = code === 'RATE_LIMITED' ? RATE_LIMITED_MESSAGE : 'Check your connection and try again.';
          this.note(key, { text: `⚠ Couldn't save. This is still ${box.checked ? 'on' : 'off'}. ${why}`, failed: true });
        }
      }
    });
  }

  /** 006 US3-AS9: a STOP reply may have turned the home's texts off since the page was opened. */
  private async refreshTexts(homeId: string): Promise<void> {
    try {
      const home = (await this.service.load()).groups.flatMap(g => g.homes).find(h => h.homeId === homeId);
      if (home) this.textsChanged(homeId, { on: home.textOn, phone: home.phone });
    } catch {
      // The change was saved. What the page says about texts is as old as it was.
    }
  }

  textsChanged(homeId: string, texts: { on: boolean; phone: string | null }): void {
    this.updateGroups(g => ({ ...g, homes: g.homes.map(h => h.homeId === homeId ? { ...h, textOn: texts.on, phone: texts.phone } : h) }));
  }

  private current(type: string, placeId: string): boolean {
    const groups = this.settings()!.groups;
    return groups.flatMap(g => g.homes).find(h => type === 'payment_failed' && h.homeId === placeId)?.emailOn
      ?? groups.flatMap(g => g.items).find(i => i.type === type && i.placeId === placeId)!.on;
  }

  private store(type: string, placeId: string, on: boolean): void {
    this.updateGroups(g => ({
      ...g,
      items: g.items.map(i => i.type === type && i.placeId === placeId ? { ...i, on } : i),
      homes: g.homes.map(h => type === 'payment_failed' && h.homeId === placeId ? { ...h, emailOn: on } : h),
    }));
  }

  private updateGroups(change: (g: NotificationGroup) => NotificationGroup): void {
    this.settings.update(s => s && { ...s, groups: s.groups.map(change) });
  }

  private note(key: string, note: { text: string; failed: boolean } | null): void {
    this.notes.update(n => ({ ...n, [key]: note ?? { text: '', failed: false } }));
  }
}
