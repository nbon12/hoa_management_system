import { Component, inject, signal, computed, OnInit } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { CurrencyPipe, DatePipe } from '@angular/common';
import { PaymentsService, TransactionSummary } from '../../../core/services/payments.service';
import { Statement } from '../../../core/models';
import { formatPlainDate } from '../../../shared/date-format';
import { StatePanelComponent } from '../../../shared/patterns/state-panel.component';

@Component({
  selector: 'app-statement',
  standalone: true,
  imports: [FormsModule, RouterLink, CurrencyPipe, DatePipe, StatePanelComponent],
  template: `
    <!-- Header -->
    <div class="page-header">
      <div>
        <h1 class="page-title">Account <span class="hand">statement</span></h1>
        <p class="muted">Every charge and payment posted to your account.</p>
      </div>
      <div class="page-header__actions">
        <button class="btn btn--ghost">⎙ Print</button>
        <a routerLink="/app/payments/recurring" class="btn">Set up recurring</a>
        <a routerLink="/app/payments/one-time" class="btn btn--primary">Make payment</a>
      </div>
    </div>

    <!-- Filter bar -->
    <div class="card card--lav" style="display:flex;align-items:center;gap:12px;flex-wrap:wrap;">
      <div role="tablist" aria-label="Account views"
           style="display:flex;gap:6px;padding:3px;background:var(--paper);border-radius:999px;border:1.5px solid var(--ink);">
        <button class="tab" role="tab" [attr.aria-selected]="activeTab==='statement'" [class.tab--active]="activeTab==='statement'" (click)="switchTab('statement')" data-testid="tab-statement">Statement</button>
        <button class="tab" role="tab" [attr.aria-selected]="activeTab==='balance'" [class.tab--active]="activeTab==='balance'" (click)="switchTab('balance')" data-testid="tab-balance">Open balance</button>
        <button class="tab" role="tab" [attr.aria-selected]="activeTab==='payments'" [class.tab--active]="activeTab==='payments'" (click)="switchTab('payments')" data-testid="tab-payments">Payments</button>
      </div>
      <label class="field-label" style="margin:0;" for="statement-from">From</label>
      <input class="field field--dashed" type="date" id="statement-from" style="width:150px;" [(ngModel)]="startDate">
      <label class="muted" for="statement-to">to</label>
      <input class="field field--dashed" type="date" id="statement-to" style="width:150px;" [(ngModel)]="endDate">
      <button class="btn" (click)="refresh()">Show these dates</button>
      @if (statement(); as s) {
      <div style="margin-left:auto;text-align:right;" data-testid="statement-balance">
        <div class="field-label" style="margin:0;">Balance on {{ day(s.endDate) }}</div>
        <div class="mono" style="font-size:18px;font-weight:600;color:var(--rose);">{{ balance | currency }}</div>
      </div>
      }
    </div>

    <!-- Summary cards (only in statement view) -->
    @if (activeTab === 'balance' && statement()) {
      <div class="grid-3">
        <div class="card card--pink">
          <div class="field-label">Total charges</div>
          <div class="mono" style="font-size:22px;">{{ totalCharges | currency }}</div>
        </div>
        <div class="card card--lav">
          <div class="field-label">Total payments</div>
          <div class="mono" style="font-size:22px;">{{ totalPayments | currency }}</div>
        </div>
        <div class="card card--rose">
          <div class="field-label">Outstanding</div>
          <div class="mono" style="font-size:22px;color:var(--rose);">{{ balance | currency }}</div>
        </div>
      </div>
    }

    <!-- Search + filters (ledger views) -->
    @if (activeTab !== 'payments' && state() !== 'ready') {
      <app-state-panel [kind]="state() === 'error' ? 'error' : 'loading'" noun="your statement" (retry)="refresh()" />
    }
    @if (activeTab !== 'payments' && state() === 'ready') {
    <div class="card" style="padding:0;overflow:hidden;">
      <div style="padding:10px 14px;display:flex;gap:8px;align-items:center;border-bottom:1.5px dashed var(--line);">
        <input class="field field--dashed" placeholder="🔍 Search ledger…" aria-label="Search the statement" style="max-width:220px;" [(ngModel)]="searchTerm">
        <select class="field field--dashed" aria-label="Type" style="width:120px;" [(ngModel)]="typeFilter">
          <option value="">Type: All</option>
          <option value="Regular Assessment">Assessment</option>
          <option value="Payment">Payment</option>
          <option value="Late Fee">Late Fee</option>
          <option value="Other">Other</option>
        </select>
      </div>

      <!-- Table -->
      <div class="scroll-area" style="max-height:420px;">
        <table class="data-table">
          <caption class="sr-only">Account ledger: charges and payments with running balance</caption>
          <thead>
            <tr>
              <th scope="col">Type</th><th scope="col">Date</th><th scope="col">Doc #</th><th scope="col">Description</th>
              <th scope="col" class="num">Charge</th><th scope="col" class="num">Payment</th><th scope="col" class="num">Balance</th>
            </tr>
          </thead>
          <tbody>
            @for (row of filteredEntries(); track row.id) {
              <tr [style.background]="row.balance > 0 && !row.payment ? 'var(--pink)' : ''">
                <td>
                  <span class="pill"
                        [style.background]="row.payment ? 'var(--lav-2)' : 'var(--pink-2)'">
                    {{ row.payment ? 'payment' : 'charge' }}
                  </span>
                </td>
                <td>{{ row.date | date:'MM/dd/yy' }}</td>
                <td class="mono link" style="font-size:11px;">{{ row.docNumber }}</td>
                <td>{{ row.description }}</td>
                <td class="num">{{ row.charge ? (row.charge | currency) : '—' }}</td>
                <td class="num">{{ row.payment ? (row.payment | currency) : '—' }}</td>
                <td class="num" [style.color]="row.balance > 0 ? 'var(--rose)' : ''">
                  {{ row.balance | currency }}
                </td>
              </tr>
            }
            @empty {
              <tr><td colspan="7" style="text-align:center;padding:32px;color:var(--ink-mute);">No entries found.</td></tr>
            }
            @if (statement(); as s) { @if (s.openingBalance !== 0) {
              <tr data-testid="opening-balance">
                <td></td><td>{{ s.startDate | date:'MM/dd/yy' }}</td><td></td><td>Balance before these dates</td>
                <td class="num">—</td><td class="num">—</td><td class="num">{{ s.openingBalance | currency }}</td>
              </tr>
            } }
          </tbody>
        </table>
      </div>

      <!-- Totals footer -->
      <div style="padding:10px 14px;display:flex;gap:14px;justify-content:flex-end;background:var(--lav);border-top:1.5px solid var(--line);">
        <span class="muted" style="font-size:11px;">Total charges</span>
        <b class="mono">{{ totalCharges | currency }}</b>
        <span class="muted" style="font-size:11px;">Total payments</span>
        <b class="mono">{{ totalPayments | currency }}</b>
        <span class="muted" style="font-size:11px;">Balance</span>
        <b class="mono" style="color:var(--rose);">{{ balance | currency }}</b>
      </div>
    </div>
    }

    <!-- Payments tab: Stripe transaction history (read-only) -->
    @if (activeTab === 'payments') {
    <div class="card" style="padding:0;overflow:hidden;" data-testid="transactions-card">
      @if (txnLoading()) {
        <div class="muted" role="status" style="padding:32px;text-align:center;display:flex;align-items:center;justify-content:center;gap:8px;">
          <span class="spinner" aria-hidden="true"></span> Loading payment history…
        </div>
      } @else {
        <div class="scroll-area" style="max-height:460px;">
          <table class="data-table" data-testid="transactions-table">
            <caption class="sr-only">Stripe payment history: card and bank transactions, masked methods only</caption>
            <thead>
              <tr>
                <th scope="col">Date</th><th scope="col">Type</th><th scope="col">Method</th>
                <th scope="col" class="num">Amount</th><th scope="col" class="num">Fee</th><th scope="col" class="num">Total</th>
                <th scope="col">Status</th><th scope="col" class="num">Refunded</th>
              </tr>
            </thead>
            <tbody>
              @for (t of transactions(); track t.id) {
                <tr data-testid="txn-row">
                  <td>{{ t.createdAt | date:'MM/dd/yy' }}</td>
                  <td>
                    <span class="pill" [style.background]="t.isRecurring ? 'var(--lav-2)' : 'var(--pink-2)'">
                      {{ t.isRecurring ? 'auto-pay' : 'one-time' }}
                    </span>
                  </td>
                  <td class="mono" style="font-size:11px;">{{ t.maskedMethod }}</td>
                  <td class="num">{{ t.grossAmount | currency }}</td>
                  <td class="num">{{ t.feeAmount ? (t.feeAmount | currency) : '—' }}</td>
                  <td class="num">{{ t.total | currency }}</td>
                  <td><span class="pill">{{ t.status }}</span></td>
                  <td class="num" [style.color]="t.cumulativeRefundedAmount > 0 ? 'var(--rose)' : ''">
                    {{ t.cumulativeRefundedAmount > 0 ? (t.cumulativeRefundedAmount | currency) : '—' }}
                  </td>
                </tr>
              }
              @empty {
                <tr><td colspan="8" style="text-align:center;padding:32px;color:var(--ink-mute);" data-testid="txn-empty">
                  No payments yet. Your card and bank payments will appear here.
                </td></tr>
              }
            </tbody>
          </table>
        </div>
      }
    </div>
    }
  `
})
export class StatementComponent implements OnInit {
  private svc = inject(PaymentsService);

  activeTab  = 'statement';
  /** Empty until the first answer, which is for the last 12 months. */
  startDate  = '';
  endDate    = '';
  readonly day = formatPlainDate;

  readonly statement = signal<Statement | null>(null);
  readonly state     = signal<'loading' | 'ready' | 'error'>('loading');
  private _seq = 0;
  private _searchTerm = signal('');
  private _typeFilter = signal('');

  // Payments tab: Stripe transaction history, lazy-loaded the first time the tab is opened.
  transactions = signal<TransactionSummary[]>([]);
  txnLoading   = signal(false);
  private _txnLoaded = false;

  get searchTerm()          { return this._searchTerm(); }
  set searchTerm(v: string) { this._searchTerm.set(v); }
  get typeFilter()          { return this._typeFilter(); }
  set typeFilter(v: string) { this._typeFilter.set(v); }

  filteredEntries = computed(() => {
    const term = this._searchTerm();
    const type = this._typeFilter();
    let entries = this.statement()?.entries ?? [];
    if (term)
      entries = entries.filter(e =>
        e.description.toLowerCase().includes(term.toLowerCase()) ||
        e.docNumber.toLowerCase().includes(term.toLowerCase())
      );
    if (type)
      entries = entries.filter(e => e.type === type);
    return entries;
  });

  get balance(): number      { return this.statement()?.closingBalance ?? 0; }
  get totalCharges(): number { return this.statement()?.totalCharges ?? 0; }
  get totalPayments(): number{ return this.statement()?.totalPayments ?? 0; }

  ngOnInit() {
    return this.refresh();
  }

  async refresh() {
    const seq = ++this._seq;
    this.state.set('loading');
    try {
      const statement = await this.svc.getStatement(this.startDate, this.endDate);
      if (seq !== this._seq) return;
      this.statement.set(statement);
      this.startDate = statement.startDate;
      this.endDate = statement.endDate;
      this.state.set('ready');
    } catch {
      if (seq === this._seq) this.state.set('error');
    }
  }

  switchTab(tab: string) {
    this.activeTab = tab;
    // Defer the network call until the resident actually opens the Payments tab, and only once.
    if (tab === 'payments' && !this._txnLoaded) {
      this.loadTransactions();
    }
  }

  async loadTransactions() {
    this._txnLoaded = true;
    this.txnLoading.set(true);
    try {
      this.transactions.set(await this.svc.getTransactions());
    } finally {
      this.txnLoading.set(false);
    }
  }
}
