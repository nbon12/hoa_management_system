import { TestBed, ComponentFixture } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { StatementComponent } from './statement.component';
import { PaymentsService, TransactionSummary } from '../../../core/services/payments.service';
import { LedgerEntry, Statement } from '../../../core/models';

// Newest first, as the service returns them.
const MOCK_LEDGER: LedgerEntry[] = [
  // 018: a won dispute's restored funds arrive as a Credit entry carrying a payment amount.
  { id: '5', date: '2026-03-10', description: 'Dispute won – funds restored – dp_1', type: 'Other',              charge: null, payment: 175,  balance: 125, docNumber: '' },
  { id: '4', date: '2026-03-01', description: 'Late Fee',                            type: 'Late Fee',           charge: 50,   payment: null, balance: 300, docNumber: 'LF202603' },
  { id: '3', date: '2026-02-01', description: 'Regular Assessment – February 2026', type: 'Regular Assessment', charge: 250,  payment: null, balance: 250, docNumber: 'RA202602' },
  { id: '2', date: '2026-01-05', description: 'Online Payment – Thank You',         type: 'Payment',            charge: null, payment: 250,  balance: 0,   docNumber: 'PMT202601' },
  { id: '1', date: '2026-01-01', description: 'Regular Assessment – January 2026', type: 'Regular Assessment', charge: 250,  payment: null, balance: 250, docNumber: 'RA202601' },
];
const MOCK_STATEMENT: Statement = {
  startDate: '2025-03-15', endDate: '2026-03-15', openingBalance: 0, totalCharges: 550, totalPayments: 425, closingBalance: 125, entries: MOCK_LEDGER,
};

// Masked methods only — TransactionDto never carries raw card/bank data (SC-001).
const MOCK_TRANSACTIONS: TransactionSummary[] = [
  { id: 't1', createdAt: '2026-01-05', grossAmount: 250, feeAmount: 5,    total: 255, cumulativeRefundedAmount: 0,  status: 'Succeeded', paymentMethod: 'card', maskedMethod: 'Visa •••• 4242', isRecurring: false },
  { id: 't2', createdAt: '2026-02-01', grossAmount: 250, feeAmount: 1.95, total: 251.95, cumulativeRefundedAmount: 50, status: 'Refunded',  paymentMethod: 'card', maskedMethod: 'Visa •••• 4242', isRecurring: true },
];

function makeMockPaymentsService(): Partial<PaymentsService> {
  return {
    getStatement:    jasmine.createSpy().and.returnValue(Promise.resolve(MOCK_STATEMENT)),
    getDrafts:       jasmine.createSpy().and.returnValue(Promise.resolve([])),
    getTransactions: jasmine.createSpy('getTransactions').and.returnValue(Promise.resolve(MOCK_TRANSACTIONS)),
  } as any;
}

describe('StatementComponent', () => {
  let fixture: ComponentFixture<StatementComponent>;
  let comp: StatementComponent;
  let el: HTMLElement;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports:   [StatementComponent],
      providers: [
        provideRouter([]),
        { provide: PaymentsService, useValue: makeMockPaymentsService() },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(StatementComponent);
    comp    = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    el = fixture.nativeElement;
  });

  it('should create', () => expect(comp).toBeTruthy());

  it('renders the page title', () => {
    expect(el.textContent?.toLowerCase()).toContain('statement');
  });

  it('renders the ledger table', () => {
    expect(el.querySelector('.data-table')).toBeTruthy();
  });

  it('shows all mock ledger entries by default', () => {
    expect(comp.filteredEntries().length).toBe(MOCK_LEDGER.length);
  });

  it('labels a row by its amount, so a Credit with a payment amount reads as a payment', () => {
    const rows = Array.from(el.querySelectorAll('tbody tr')) as HTMLElement[];
    const pill = (text: string) => rows.find(r => r.textContent?.includes(text))?.querySelector('.pill')?.textContent?.trim();
    expect(pill('Dispute won')).toBe('payment');
    expect(pill('Online Payment')).toBe('payment');
    expect(pill('Late Fee')).toBe('charge');
  });

  it('shows balance footer', () => {
    expect(el.textContent).toContain('Balance');
  });

  it('filteredEntries() returns all entries with empty search', () => {
    comp.searchTerm = '';
    comp.typeFilter = '';
    fixture.detectChanges();
    expect(comp.filteredEntries().length).toBeGreaterThan(0);
  });

  it('filteredEntries() filters by search term', () => {
    comp.searchTerm = 'Late Fee';
    fixture.detectChanges();
    const results = comp.filteredEntries();
    results.forEach(e => {
      expect(
        e.description.toLowerCase().includes('late fee') ||
        e.docNumber.toLowerCase().includes('late fee')
      ).toBeTrue();
    });
    expect(results.length).toBeLessThan(MOCK_LEDGER.length);
  });

  it('filteredEntries() filters by type', () => {
    comp.typeFilter = 'Payment';
    fixture.detectChanges();
    comp.filteredEntries().forEach(e => expect(e.type).toBe('Payment'));
  });

  it('totalCharges is positive', () => {
    expect(comp.totalCharges).toBeGreaterThan(0);
  });

  it('totalPayments is positive', () => {
    expect(comp.totalPayments).toBeGreaterThan(0);
  });

  const statements = () => (TestBed.inject(PaymentsService) as unknown as { getStatement: jasmine.Spy }).getStatement;
  async function settle() {
    await fixture.whenStable();
    fixture.detectChanges();
  }
  const button = (text: string) => Array.from(el.querySelectorAll('button')).find(b => b.textContent?.includes(text))!;

  // 039 US1-AS4: it used to show the balance after the oldest entry.
  it('shows the balance after the newest entry, and the totals of the period', () => {
    expect(el.querySelector('[data-testid="statement-balance"]')?.textContent).toContain('Balance on Mar 15, 2026');
    expect(el.querySelector('[data-testid="statement-balance"]')?.textContent).toContain('$125.00');
    expect([comp.totalCharges, comp.totalPayments]).toEqual([550, 425]);
    expect(el.querySelector('tbody tr')?.textContent).toContain('Dispute won');
  });

  it('opens on the last 12 months, then asks for the dates that are chosen', async () => {
    expect(statements()).toHaveBeenCalledOnceWith('', '');
    expect([comp.startDate, comp.endDate]).toEqual(['2025-03-15', '2026-03-15']);

    statements().and.resolveTo({ ...MOCK_STATEMENT, startDate: '2026-02-01', endDate: '2026-02-28', openingBalance: 75, closingBalance: 325, entries: [MOCK_LEDGER[2]] });
    comp.startDate = '2026-02-01';
    comp.endDate = '2026-02-28';
    button('Show these dates').click();
    await settle();

    expect(statements().calls.mostRecent().args).toEqual(['2026-02-01', '2026-02-28']);
    expect(el.querySelector('[data-testid="opening-balance"]')?.textContent).toContain('$75.00');
    expect(el.querySelector('[data-testid="statement-balance"]')?.textContent).toContain('$325.00');
    expect(el.querySelectorAll('tbody tr').length).toBe(2);
  });

  it('offers to try again when the statement couldn\'t be loaded, and shows no balance meanwhile', async () => {
    statements().and.rejectWith(new Error('offline'));
    comp.statement.set(null);
    button('Show these dates').click();
    await settle();
    expect(el.textContent).toContain("Couldn't load your statement.");
    expect(el.querySelector('[data-testid="statement-balance"]')).toBeNull();

    statements().and.resolveTo(MOCK_STATEMENT);
    button('Try again').click();
    await settle();
    expect(comp.filteredEntries().length).toBe(5);
  });

  it('shows Make payment button', () => {
    expect(el.textContent).toContain('Make payment');
  });

  describe('accessibility (T088 / WCAG 2.1 AA)', () => {
    it('exposes the view switcher as an ARIA tablist with aria-selected on the active tab', () => {
      const tablist = el.querySelector('[role="tablist"]');
      expect(tablist).toBeTruthy();
      expect(tablist?.getAttribute('aria-label')).toBeTruthy();

      const activeTab = el.querySelector('[data-testid="tab-statement"]');
      expect(activeTab?.getAttribute('role')).toBe('tab');
      expect(activeTab?.getAttribute('aria-selected')).toBe('true');
      expect(el.querySelector('[data-testid="tab-payments"]')?.getAttribute('aria-selected')).toBe('false');
    });

    it('gives the ledger table a caption and column-scoped headers', () => {
      const table = el.querySelector('.data-table');
      expect(table?.querySelector('caption')?.textContent?.toLowerCase()).toContain('ledger');
      const ths = Array.from(table?.querySelectorAll('thead th') ?? []);
      expect(ths.length).toBeGreaterThan(0);
      ths.forEach(th => expect(th.getAttribute('scope')).toBe('col'));
    });

    it('marks the transactions loading state as a live status region', async () => {
      comp.switchTab('payments');
      // Before whenStable the load is in flight, so the status spinner is showing.
      fixture.detectChanges();
      expect(el.querySelector('[data-testid="transactions-card"] [role="status"]')).toBeTruthy();
      await fixture.whenStable();
      fixture.detectChanges();

      const txnTable = el.querySelector('[data-testid="transactions-table"]');
      expect(txnTable?.querySelector('caption')).toBeTruthy();
      Array.from(txnTable?.querySelectorAll('thead th') ?? [])
        .forEach(th => expect(th.getAttribute('scope')).toBe('col'));
    });
  });

  describe('Payments tab (transaction history)', () => {
    function svc() {
      return TestBed.inject(PaymentsService) as unknown as { getTransactions: jasmine.Spy };
    }

    it('does not load transactions until the Payments tab is opened', () => {
      expect(svc().getTransactions).not.toHaveBeenCalled();
    });

    it('lazy-loads transactions the first time the Payments tab is opened, and only once', async () => {
      comp.switchTab('payments');
      await fixture.whenStable();
      fixture.detectChanges();

      expect(svc().getTransactions).toHaveBeenCalledTimes(1);
      expect(comp.transactions().length).toBe(MOCK_TRANSACTIONS.length);

      // Switching away and back must not refetch.
      comp.switchTab('statement');
      comp.switchTab('payments');
      await fixture.whenStable();
      expect(svc().getTransactions).toHaveBeenCalledTimes(1);
    });

    it('renders a row per transaction with masked method and refund column', async () => {
      comp.switchTab('payments');
      await fixture.whenStable();
      fixture.detectChanges();

      const rows = el.querySelectorAll('[data-testid="txn-row"]');
      expect(rows.length).toBe(MOCK_TRANSACTIONS.length);
      const table = el.querySelector('[data-testid="transactions-table"]') as HTMLElement;
      expect(table.textContent).toContain('Visa •••• 4242');
      expect(table.textContent).toContain('auto-pay');
      expect(table.textContent).toContain('one-time');
    });

    it('shows an empty state when there are no transactions', async () => {
      svc().getTransactions.and.returnValue(Promise.resolve([]));
      comp.switchTab('payments');
      await fixture.whenStable();
      fixture.detectChanges();

      expect(el.querySelector('[data-testid="txn-empty"]')).toBeTruthy();
      expect(el.querySelectorAll('[data-testid="txn-row"]').length).toBe(0);
    });

    it('hides the ledger search/filter card on the Payments tab (SC-001: no raw inputs anywhere)', async () => {
      comp.switchTab('payments');
      await fixture.whenStable();
      fixture.detectChanges();

      // The ledger card is gone, and there is certainly no card/account entry field.
      expect((el.textContent ?? '').toLowerCase()).not.toContain('search ledger');
      expect(el.querySelector('input[placeholder*="4242"]')).toBeNull();
    });
  });
});
