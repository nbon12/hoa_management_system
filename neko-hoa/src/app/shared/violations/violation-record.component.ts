import { Component, computed, input } from '@angular/core';
import { OwnerEmailState, ViolationDetail, ViolationEntry } from '../../core/services/violations.service';
import { formatDateTimeInZone, formatPlainDate } from '../date-format';

const EMAIL: Record<OwnerEmailState, string> = {
  sent: 'Email sent to the owner', waiting: 'The email is on its way', failed: "The email couldn't be delivered", noAddress: 'Not emailed: this home has no owner email',
};

/** 041: what a violation is about, as managers, board members and residents all see it. */
@Component({
  selector: 'app-violation-details',
  standalone: true,
  template: `
    <section class="card" aria-labelledby="violation-details">
      <h2 class="section-title" id="violation-details">Details</h2>
      <dl class="vd">
        <div><dt>Status</dt><dd>
          <span class="pill" [class.pill--ok]="v().status === 'closed'">{{ v().status === 'closed' ? 'Closed' : 'Open' }}</span>
          @if (v().overdue) {&ngsp;<span class="pill pill--warn">Overdue</span> }
          @if (v().ownerSaysFixed) {&ngsp;<span class="pill pill--ok">Owner says fixed</span> }
        </dd></div>
        <div><dt>Fix by</dt><dd>{{ day(v().fixBy) || 'No date' }}</dd></div>
        <div><dt>Category</dt><dd>{{ v().category }}</dd></div>
        <div><dt>Rule cited</dt><dd>{{ v().ruleCited || 'None given' }}</dd></div>
        <div><dt>Recorded</dt><dd>{{ day(v().recordedOn) }}</dd></div>
        @if (v().closedOn; as closed) { <div><dt>Closed</dt><dd>{{ day(closed) }}</dd></div> }
      </dl>
      @if (v().description; as text) { <h3 class="vd__seen">What we saw</h3><p class="vd__text">{{ text }}</p> }
    </section>
  `,
  styles: [`
    .vd { display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: 10px 16px; }
    .vd dt { font-size: 12px; color: var(--ink-soft); }
    .vd dd { margin: 0; overflow-wrap: anywhere; }
    .vd__seen { margin-top: 12px; font-size: inherit; }
    .vd__text { white-space: pre-line; overflow-wrap: anywhere; }
  `],
})
export class ViolationDetailsComponent {
  readonly v = input.required<ViolationDetail>();
  day(date: string | null): string { return date ? formatPlainDate(date) : ''; }
}

/** 041 FR-003: the history, newest first. */
@Component({
  selector: 'app-violation-history',
  standalone: true,
  template: `
    <section class="card" aria-labelledby="violation-history">
      <h2 class="section-title" id="violation-history">History</h2>
      @if (!v().entries.length) { <p class="muted">No history was kept when this violation was recorded.</p> }
      <ol class="vh">
        @for (e of entries(); track e.id) {
          <li><b>{{ e.what }}</b><p class="muted">{{ e.who }}</p>@if (e.text) { <p class="vh__text">{{ e.text }}</p> }@if (e.photos) { <p class="muted">{{ e.photos }}</p> }</li>
        }
      </ol>
    </section>
  `,
  styles: [`
    .vh { list-style: none; display: grid; gap: 12px; }
    .vh li { border-left: 3px solid var(--lav-2); padding-left: 10px; }
    .vh__text { white-space: pre-line; overflow-wrap: anywhere; }
  `],
})
export class ViolationHistoryComponent {
  readonly v = input.required<ViolationDetail>();
  readonly entries = computed(() => this.v().entries.map(e => {
    const photos = this.v().photos.filter(p => p.entryId === e.id).length;
    return {
      id: e.id, text: e.text, what: this.what(e), photos: photos ? `${photos} ${photos === 1 ? 'photo' : 'photos'} added` : '',
      // A reply names its author in the heading.
      who: [e.kind === 'replied' ? '' : e.authorName, formatDateTimeInZone(e.at, this.v().timeZoneId), e.email ? EMAIL[e.email] : ''].filter(Boolean).join(' · '),
    };
  }));

  private what(e: ViolationEntry): string {
    const fixBy = e.fixBy ? formatPlainDate(e.fixBy) : '';
    switch (e.kind) {
      case 'recorded': return `Violation recorded, to fix by ${fixBy}`;
      case 'message': return 'Message to the owner';
      case 'fixByChanged': return e.previousFixBy ? `Fix-by date changed from ${formatPlainDate(e.previousFixBy)} to ${fixBy}` : `Fix-by date set to ${fixBy}`;
      case 'closed': return 'Violation closed';
      case 'reopened': return `Violation reopened, to fix by ${fixBy}`;
      case 'replied': return `${e.authorName} replied${e.saysFixed ? ', and says it is fixed' : ''}`;
    }
  }
}
