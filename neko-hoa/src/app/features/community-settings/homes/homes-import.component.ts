import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { HomesService } from '../../../core/services/homes.service';
import { ToastService } from '../../../core/services/toast.service';
import { RATE_LIMITED_MESSAGE, refusalCodeOf, serverMessageOf } from '../../../shared/refusal-messages';
import { FileImportComponent, ImportCheck, ImportStep } from '../../../shared/patterns/file-import.component';
import { StatePanelComponent } from '../../../shared/patterns/state-panel.component';
import { injectSettingsAddress } from '../settings-address';

/**
 * 038 US2: import homes from a CSV, all or nothing. The server checks the file and keeps nothing, so
 * saving sends the same file again; it is refused if the community changed in between.
 */
@Component({
  selector: 'app-homes-import',
  standalone: true,
  imports: [RouterLink, FileImportComponent, StatePanelComponent],
  template: `
    <nav aria-label="Breadcrumb">
      <ol class="hi__crumbs">
        <li><a class="link" [routerLink]="address.base()">Community settings</a></li>
        <li><span aria-hidden="true">› </span><a class="link" [routerLink]="list()">Homes</a></li>
        <li><span aria-hidden="true">› </span><span aria-current="page">Import homes</span></li>
      </ol>
    </nav>
    <h1 class="page-title">Import homes</h1>
    @if (denied()) {
      <app-state-panel kind="denied" noun="homes" />
    } @else {
      <section class="card" aria-label="Your file">
        <app-file-import nounOne="home" noun="homes" templateHref="assets/homes-template.csv" templateName="homes-template.csv"
                         [step]="step()" [check]="check()" [refusal]="refusal()"
                         (fileChosen)="checkFile($event)" (saved)="save()" (reset)="startAgain()" />
      </section>
      <section class="card" aria-labelledby="hi-columns">
        <h2 class="section-title" id="hi-columns">What goes in each column</h2>
        <dl class="hi__facts">
          <div><dt>Address, City, State, ZIP</dt><dd>Where the home is. Put the unit in Address. State is two letters.</dd></div>
          <div><dt>Owner, Second owner</dt><dd>A person or a company. Second owner can be empty.</dd></div>
          <div><dt>Owner email</dt><dd>Used to invite the owner. Can be empty.</dd></div>
          <div><dt>Monthly dues, Due day</dt><dd>Dollars, such as 185.00, and a day from 1 to 28.</dd></div>
        </dl>
      </section>
    }
  `,
  styles: [`
    :host { display: flex; flex-direction: column; gap: 14px; }
    .hi__crumbs { list-style: none; display: flex; flex-wrap: wrap; gap: 6px; color: var(--ink-soft); }
    .hi__facts { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(200px, 100%), 1fr)); gap: 10px 16px; margin-top: 10px; }
    .hi__facts dt { font-weight: 600; }
  `],
})
export class HomesImportComponent {
  private router = inject(Router);
  private homes = inject(HomesService);
  private toasts = inject(ToastService);
  readonly address = injectSettingsAddress();
  readonly list = computed(() => [...this.address.base(), 'homes']);

  readonly step = signal<ImportStep>('choose');
  readonly check = signal<ImportCheck | null>(null);
  readonly refusal = signal('');
  readonly denied = signal(false);
  private file: File | null = null;
  /** The person went somewhere else while the file was being saved, so don't pull them back. */
  private gone = false;

  constructor() {
    inject(DestroyRef).onDestroy(() => { this.gone = true; });
    // Board mode with several managed communities and none chosen: choose one first.
    if (!this.address.communityId()) void this.router.navigate(['/app/board/communities']);
  }

  async checkFile(file: File): Promise<void> {
    const communityId = this.address.communityId();
    if (!communityId) return;
    this.file = file;
    this.refusal.set('');
    this.step.set('checking');
    try {
      this.check.set(await this.homes.checkFile(communityId, file));
      this.step.set('review');
    } catch (err) {
      this.step.set('choose');
      this.refuse(err, "Couldn't check the file. Check your connection and choose it again.");
    }
  }

  async save(): Promise<void> {
    const communityId = this.address.communityId();
    if (!communityId || !this.file) return;
    this.refusal.set('');
    this.step.set('saving');
    try {
      const { added } = await this.homes.importFile(communityId, this.file);
      this.toasts.show(`${added === 1 ? '1 home was' : `${added} homes were`} added. Next, invite the owners.`);
      if (!this.gone) void this.router.navigate(this.list());
    } catch (err) {
      const found = (err as { error?: { check?: ImportCheck } | null } | null)?.error?.check;
      if (found) this.check.set(found);
      else this.refuse(err, "Couldn't add the homes. Check your connection and try again.");
      this.step.set('review');
    }
  }

  startAgain(): void {
    this.file = null;
    this.check.set(null);
    this.refusal.set('');
    this.step.set('choose');
  }

  private refuse(err: unknown, otherwise: string): void {
    const code = refusalCodeOf(err);
    if (code === 'FORBIDDEN') this.denied.set(true);
    else this.refusal.set(code === 'RATE_LIMITED' ? RATE_LIMITED_MESSAGE : (code && serverMessageOf(err)) || otherwise);
  }
}
