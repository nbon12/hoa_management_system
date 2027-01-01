import { provideRouter } from '@angular/router';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { MyViolationsPage, ViolationsService } from '../../../core/services/violations.service';
import { refused } from '../../../../storybook/company-fixtures';
import { MY_VIOLATIONS, myViolationsPage } from '../../../../storybook/violations-fixtures';
import { ViolationsComponent } from './violations.component';

describe('ViolationsComponent (041 US2)', () => {
  let svc: jasmine.SpyObj<ViolationsService>;

  async function open(page: MyViolationsPage | object = myViolationsPage()) {
    svc = jasmine.createSpyObj<ViolationsService>('ViolationsService', ['mine']);
    if ('items' in page) svc.mine.and.resolveTo(page as MyViolationsPage); else svc.mine.and.rejectWith(page);
    const r = await render(ViolationsComponent, { providers: [provideRouter([]), { provide: ViolationsService, useValue: svc }] });
    await settle(r);
    return r;
  }
  async function settle(r: { fixture: { whenStable(): Promise<unknown>; detectChanges(): void } }) {
    await r.fixture.whenStable();
    r.fixture.detectChanges();
  }
  const names = (role: string) => screen.queryAllByRole(role).map(b => b.textContent!.trim());

  it("US2-AS1: lists the home's open violations, each with a way in", async () => {
    await open();
    expect(svc.mine).toHaveBeenCalledOnceWith('open', 0);
    expect(screen.getByRole('link', { name: 'Fence needs repair' }).getAttribute('href')).toBe('/app/community/violations/v-fence');
    expect(within(screen.getByRole('region', { name: 'At your home' })).getAllByRole('link').map(l => l.textContent)).toEqual(['Fence needs repair', 'Hedge over the sidewalk']);
    expect(screen.getByRole('button', { name: 'Open · 2' }).getAttribute('aria-pressed')).toBe('true');
    const hedge = screen.getByRole('link', { name: 'Hedge over the sidewalk' }).closest('tr')!;
    expect(hedge.textContent).toContain('Open Overdue');
    expect(hedge.textContent).toContain('Dec 28, 2026');
  });

  it('FR-014: has no control that does nothing', async () => {
    await open();
    expect(names('button')).toEqual(['Open · 2', 'Closed · 1', 'All · 3']);
    for (const gone of [/Filter/, /Export/, /Rules/, /Appeal/, /Most common/]) expect(screen.queryByText(gone)).toBeNull();
  });

  it('filters and pages on the server', async () => {
    const r = await open(myViolationsPage(MY_VIOLATIONS, { totalCount: 40 }));
    fireEvent.click(screen.getByRole('button', { name: /^Next/ }));
    expect(svc.mine.calls.mostRecent().args).toEqual(['open', 25]);
    await settle(r);
    fireEvent.click(screen.getByRole('button', { name: 'All · 3' }));
    expect(svc.mine.calls.mostRecent().args).toEqual(['all', 0]);
  });

  it('says when the home has none, and when none are open', async () => {
    const r = await open(myViolationsPage([], { openCount: 0, closedCount: 0 }));
    expect(screen.getByText('Your home has no violations.')).toBeTruthy();
    expect(names('button')).toEqual([]);
    r.fixture.componentInstance.page.set(myViolationsPage([], { openCount: 0 }));
    r.fixture.detectChanges();
    expect(screen.getByText('Your home has no open violations.')).toBeTruthy();
  });

  it('shows a failed load with a way to try again, and a refusal without one', async () => {
    const r = await open(new Error('offline'));
    svc.mine.and.rejectWith(refused(403, 'FORBIDDEN'));
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    await settle(r);
    expect(screen.getByText("You don't have access to this.")).toBeTruthy();
  });
});
