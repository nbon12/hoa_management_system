import { TestBed } from '@angular/core/testing';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { CommunitySettingsService, ResidentProperty } from '../../../core/services/community-settings.service';
import { ToastService } from '../../../core/services/toast.service';
import { RESIDENT_PROPERTY, refused } from '../../../../storybook/company-fixtures';
import { HomeResidentsComponent } from './home-residents.component';

describe('HomeResidentsComponent (038 US4-AS7)', () => {
  let settings: jasmine.SpyObj<CommunitySettingsService>;
  const JANE = RESIDENT_PROPERTY.residents[0];

  async function open(result: ResidentProperty | object = RESIDENT_PROPERTY, canWrite = true) {
    settings = jasmine.createSpyObj<CommunitySettingsService>('CommunitySettingsService', ['getResidentProperty', 'getRemovalPreview', 'removeResident']);
    if ('residents' in result) settings.getResidentProperty.and.resolveTo(result as ResidentProperty);
    else settings.getResidentProperty.and.rejectWith(result);
    settings.getRemovalPreview.and.resolveTo({ autopay: 'None', autopayReason: null, otherResidentsEmailed: 0 } as never);
    settings.removeResident.and.resolveTo({ removed: true, autopayCancelled: false } as never);
    const r = await render(HomeResidentsComponent, {
      inputs: { communityId: 'c-sh', homeId: 'p29', mode: 'board', canWrite },
      providers: [{ provide: CommunitySettingsService, useValue: settings }],
    });
    await settle(r);
    return r;
  }
  async function settle(r: { fixture: { whenStable(): Promise<unknown>; detectChanges(): void } }) {
    for (let i = 0; i < 3; i++) { await r.fixture.whenStable(); r.fixture.detectChanges(); }
  }
  afterEach(() => TestBed.inject(ToastService).clear());

  it('US4-AS7: lists the people who still have access, and removes one after a confirmation', async () => {
    const r = await open({ ...RESIDENT_PROPERTY, residents: [JANE] });
    expect(within(screen.getByRole('list', { name: 'Who can still see it' })).getByText('jane@example.com')).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: 'Remove Jane Alvarez from 711 Keystone Park Dr #29' }));
    await settle(r);
    expect(settings.removeResident).not.toHaveBeenCalled();
    const dialog = screen.getByRole('dialog', { name: 'Remove Jane Alvarez from 711 Keystone Park Dr #29?' });
    expect(within(dialog).queryByText(/shows “No resident”/)).toBeNull();
    settings.getResidentProperty.and.resolveTo({ ...RESIDENT_PROPERTY, residents: [] });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Remove resident' }));
    await settle(r);

    expect(settings.removeResident).toHaveBeenCalledOnceWith('c-sh', 'p29', 'u-jane');
    expect(TestBed.inject(ToastService).toasts().map(t => t.message)).toEqual(['Jane Alvarez was removed from 711 Keystone Park Dr #29.']);
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(screen.getByText('Nobody. It has no residents.')).toBeTruthy();
  });

  it('only lists them for someone who may not change the home', async () => {
    await open(RESIDENT_PROPERTY, false);
    expect(screen.getByText('Sam Ortiz')).toBeTruthy();
    expect(screen.queryByRole('button')).toBeNull();
  });

  it('closes a refused removal and reads the list again', async () => {
    const r = await open();
    settings.removeResident.and.rejectWith(refused(409, 'COMMUNITY_ARCHIVED'));
    fireEvent.click(screen.getByRole('button', { name: /Remove Jane/ }));
    await settle(r);
    fireEvent.click(screen.getByRole('button', { name: 'Remove resident' }));
    await settle(r);
    fireEvent.click(screen.getByRole('button', { name: 'Close' }));
    await settle(r);
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(settings.getResidentProperty).toHaveBeenCalledTimes(2);
  });

  it('says when they could not be loaded, and tries again', async () => {
    const r = await open(new Error('offline'));
    settings.getResidentProperty.and.resolveTo(RESIDENT_PROPERTY);
    expect(screen.getByRole('alert').textContent).toContain("Couldn't load its residents.");
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    await settle(r);
    expect(screen.getByText('Jane Alvarez')).toBeTruthy();
  });
});
