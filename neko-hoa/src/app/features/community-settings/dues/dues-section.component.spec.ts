import { provideRouter } from '@angular/router';
import { fireEvent, render, screen } from '@testing-library/angular';
import { DuesService, DuesSettings } from '../../../core/services/dues.service';
import { OLD_MILL, SAKURA, contextFor, refused } from '../../../../storybook/company-fixtures';
import { FEE, NO_FEE, duesSettings } from '../../../../storybook/dues-fixtures';
import { CommunitySettingsContext, SettingsMode } from '../community-settings-context';
import { DuesSectionComponent } from './dues-section.component';

describe('DuesSectionComponent (039 US2)', () => {
  let svc: jasmine.SpyObj<DuesService>;

  async function open(result: DuesSettings | object, settings = SAKURA, mode: SettingsMode = 'company') {
    svc = jasmine.createSpyObj<DuesService>('DuesService', ['get', 'save']);
    if ('lateFee' in result) svc.get.and.resolveTo(result as DuesSettings); else svc.get.and.rejectWith(result);
    const r = await render(DuesSectionComponent, {
      providers: [provideRouter([]), { provide: DuesService, useValue: svc }, { provide: CommunitySettingsContext, useValue: contextFor(settings, mode) }],
    });
    await settle(r);
    return r;
  }
  async function settle(r: { fixture: { whenStable(): Promise<unknown>; detectChanges(): void } }) {
    await r.fixture.whenStable();
    r.fixture.detectChanges();
  }
  const box = (name: RegExp) => screen.getByRole<HTMLInputElement>('textbox', { name });
  const type = (name: RegExp, value: string) => fireEvent.input(box(name), { target: { value } });
  const choose = (name: RegExp) => fireEvent.click(screen.getByRole('radio', { name }));
  const save = () => fireEvent.click(screen.getByRole('button', { name: 'Save late fee' }));

  it('US2-AS7: turns the fee on, and says from which dues it applies and when the next one can be charged', async () => {
    const r = await open(duesSettings(NO_FEE));
    expect(screen.queryByRole('textbox')).toBeNull();
    svc.save.and.resolveTo(duesSettings());
    choose(/^Yes/);
    r.fixture.detectChanges();
    expect(screen.getByText(/applies to dues charged from today on, not to homes that are already behind/)).toBeTruthy();
    type(/Days after/, '15');
    type(/^Late fee/, '$25.00');
    save();
    await settle(r);

    expect(svc.save).toHaveBeenCalledOnceWith('c-sh', { enabled: true, amount: 25, days: 15 });
    expect(screen.getByRole('status').textContent).toContain('Saved. The fee applies to dues charged from Jan 1, 2027. The next one can be charged on Jan 16, 2027.');
  });

  it('turns the fee off', async () => {
    const r = await open(duesSettings());
    expect([box(/Days after/).value, box(/^Late fee/).value]).toEqual(['15', '25.00']);
    svc.save.and.resolveTo(duesSettings({ ...FEE, enabled: false, appliesFrom: null, firstPossible: null }));
    choose(/^No/);
    save();
    await settle(r);

    expect(svc.save).toHaveBeenCalledOnceWith('c-sh', { enabled: false, amount: null, days: null });
    expect(screen.getByRole('status').textContent).toContain('No late fee is charged any more.');
  });

  it('US2-AS8: shows each problem at its field, and keeps what was typed', async () => {
    const r = await open(duesSettings());
    svc.save.and.rejectWith({ error: { code: 'VALIDATION_ERROR', message: 'x', errors: [{ field: 'days', message: 'Days must be 1 to 60.' }, { field: 'amount', message: 'The late fee must be $0.01 to $1,000.00, such as 25.00.' }] } });
    type(/Days after/, 'soon');
    type(/^Late fee/, '25.005');
    save();
    await settle(r);

    expect(svc.save).toHaveBeenCalledOnceWith('c-sh', { enabled: true, amount: 25.005, days: 0 });
    expect(screen.getByText('Fix 2 problems to continue')).toBeTruthy();
    expect([box(/Days after/).getAttribute('aria-invalid'), box(/Days after/).value]).toEqual(['true', 'soon']);
  });

  for (const [what, error, message] of [
    ['a lost connection', new Error('offline'), "Couldn't confirm that it was saved. Check your connection, then save again."],
    ['an archived community', { error: { code: 'COMMUNITY_ARCHIVED', message: "This community is archived, so it can't be changed." } }, "This community is archived, so it can't be changed."],
  ] as const) {
    it(`says why nothing was saved after ${what}`, async () => {
      const r = await open(duesSettings());
      svc.save.and.rejectWith(error);
      save();
      await settle(r);
      expect(screen.getByRole('alert').textContent).toContain(message);
      expect(screen.getByRole('status').textContent).toBe('');
    });
  }

  it('shows what homes are charged, and links to them', async () => {
    await open(duesSettings());
    expect(screen.getByText(/142 homes are charged \$26,765\.00 a month in total, each on its own due day\./)).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Change dues for a home' }).getAttribute('href')).toBe('/app/company/communities/c-sh/settings/homes');
  });

  it('says when charging starts in a community that isn\'t Active yet, and links within board mode', async () => {
    await open(duesSettings(NO_FEE, { homes: 1, monthlyTotal: 185 }), { ...SAKURA, status: 'Onboarding' }, 'board');
    expect(screen.getByText(/1 home is charged \$185\.00 a month, on its due day\.\s+Charging starts when the community is marked Active\./)).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Change dues for a home' }).getAttribute('href')).toBe('/app/board/settings/homes');
  });

  it('offers nothing to change in an archived community', async () => {
    await open(duesSettings(FEE, { canWrite: false }), OLD_MILL);
    expect(screen.getByText(/A late fee of \$25\.00 was charged 15 days after the dues\. This community is archived/)).toBeTruthy();
    expect(screen.queryByRole('button')).toBeNull();
  });

  it('reads the rule again when the community is archived or restored from the page header', async () => {
    const ctx = contextFor(SAKURA);
    svc = jasmine.createSpyObj<DuesService>('DuesService', ['get', 'save']);
    svc.get.and.resolveTo(duesSettings());
    const r = await render(DuesSectionComponent, { providers: [provideRouter([]), { provide: DuesService, useValue: svc }, { provide: CommunitySettingsContext, useValue: ctx }] });
    await settle(r);
    expect(screen.getByRole('button', { name: 'Save late fee' })).toBeTruthy();

    svc.get.and.resolveTo(duesSettings(FEE, { canWrite: false }));
    ctx.settings.set({ ...SAKURA, status: 'Archived' });
    r.fixture.detectChanges();
    await settle(r);
    expect(screen.queryByRole('button')).toBeNull();
    expect(screen.getByText(/This community is archived/)).toBeTruthy();

    svc.get.and.resolveTo(duesSettings());
    ctx.settings.set(SAKURA);
    r.fixture.detectChanges();
    await settle(r);
    expect(screen.getByRole('button', { name: 'Save late fee' })).toBeTruthy();
  });

  it('forgets a refusal when it reads the rule again', async () => {
    const ctx = contextFor(SAKURA);
    svc = jasmine.createSpyObj<DuesService>('DuesService', ['get', 'save']);
    svc.get.and.resolveTo(duesSettings(FEE));
    const archived = "This community is archived, so it can't be changed.";
    svc.save.and.rejectWith({ error: { code: 'COMMUNITY_ARCHIVED', message: archived } });
    const r = await render(DuesSectionComponent, { providers: [provideRouter([]), { provide: DuesService, useValue: svc }, { provide: CommunitySettingsContext, useValue: ctx }] });
    await settle(r);
    screen.getByRole('button', { name: 'Save late fee' }).click();
    await settle(r);
    expect(screen.getByText(archived)).toBeTruthy();

    ctx.settings.set({ ...SAKURA, status: 'Onboarding' });
    r.fixture.detectChanges();
    await settle(r);
    expect(screen.getByRole('button', { name: 'Save late fee' })).toBeTruthy();
    expect(screen.queryByText(archived)).toBeNull();
  });

  it('US2-AS9: says so when the server refuses', async () => {
    await open(refused(403, 'FORBIDDEN'));
    expect(screen.getByText("You don't have access to this.")).toBeTruthy();
  });

  it('offers to load again when it couldn\'t', async () => {
    const r = await open(new Error('offline'));
    svc.get.and.resolveTo(duesSettings());
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    await settle(r);
    expect(box(/^Late fee/).value).toBe('25.00');
  });
});
