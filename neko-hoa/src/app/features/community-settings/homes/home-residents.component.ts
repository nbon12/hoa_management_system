import { Component, ElementRef, Injector, Input, OnInit, afterNextRender, inject, signal } from '@angular/core';
import { CommunitySettingsService, PropertyResident, ResidentProperty } from '../../../core/services/community-settings.service';
import { ToastService } from '../../../core/services/toast.service';
import { CommunitySettingsContext, SettingsMode } from '../community-settings-context';
import { ResidentChangeDialogComponent, ResidentChangeDone } from '../residents/resident-change-dialog.component';

/**
 * 038 US4-AS7: who can still see a retired home, and removing them. A retired home isn't in the
 * Residents area, where this is done for the others.
 */
@Component({
  selector: 'app-home-residents',
  standalone: true,
  imports: [ResidentChangeDialogComponent],
  providers: [CommunitySettingsContext],
  template: `
    <section class="card" aria-labelledby="hr-title">
      <h2 class="section-title" id="hr-title" tabindex="-1">Who can still see it</h2>
      @switch (state()) {
        @case ('loading') { <p class="muted" role="status">Loading residents…</p> }
        @case ('error') {
          <div role="alert">
            <p class="field-error">Couldn't load its residents.</p>
            <button type="button" class="btn" (click)="load()">Try again</button>
          </div>
        }
        @default {
          @if (property(); as p) {
            @if (p.residents.length) {
              <ul class="hr__people" aria-labelledby="hr-title">
                @for (r of p.residents; track r.userId) {
                  <li>
                    <div class="hr__person"><b>{{ r.name }}</b><span class="muted">{{ r.email }}</span></div>
                    @if (canWrite) { <button type="button" class="btn" [attr.aria-label]="'Remove ' + r.name + ' from ' + p.address" (click)="removing.set(r)">Remove</button> }
                  </li>
                }
              </ul>
            } @else { <p class="muted">Nobody. It has no residents.</p> }
          }
        }
      }
    </section>
    @if (removing(); as r) {
      <app-resident-change-dialog [communityId]="communityId" communityName="the community" [retired]="true" [change]="{ kind: 'remove', resident: r, property: property()! }"
                                  (done)="onRemoved($event)" (cancelled)="removing.set(null)" (closeAfterRefusal)="onRefused()" />
    }
  `,
  styles: [`
    .hr__people { list-style: none; display: flex; flex-direction: column; gap: 10px; margin-top: 10px; }
    .hr__people li { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 8px; }
    .hr__person { display: flex; flex-direction: column; min-width: 0; overflow-wrap: anywhere; }
  `],
})
export class HomeResidentsComponent implements OnInit {
  @Input({ required: true }) communityId = '';
  @Input({ required: true }) homeId = '';
  @Input({ required: true }) mode: SettingsMode = 'company';
  @Input() canWrite = false;

  private settings = inject(CommunitySettingsService);
  private toasts = inject(ToastService);
  private context = inject(CommunitySettingsContext);
  private injector = inject(Injector);
  private host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly state = signal<'loading' | 'ready' | 'error'>('loading');
  readonly property = signal<ResidentProperty | null>(null);
  readonly removing = signal<PropertyResident | null>(null);

  ngOnInit(): void {
    this.context.mode.set(this.mode);
    void this.load();
  }

  async load(): Promise<void> {
    this.state.set('loading');
    try {
      this.property.set(await this.settings.getResidentProperty(this.communityId, this.homeId));
      this.state.set('ready');
    } catch {
      this.state.set('error');
    }
  }

  onRemoved(done: ResidentChangeDone): void {
    this.toasts.show(done.message);
    this.onRefused();
  }

  /** The button that opened the dialog may be gone, so the heading takes the focus. */
  onRefused(): void {
    this.removing.set(null);
    void this.load();
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>('h2')?.focus(), { injector: this.injector });
  }
}
