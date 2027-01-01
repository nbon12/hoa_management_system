import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { fireEvent, render, screen } from '@testing-library/angular';
import { AuthService } from '../../../core/services/auth.service';
import { HomesService } from '../../../core/services/homes.service';
import { ToastService } from '../../../core/services/toast.service';
import { ViolationDetail, ViolationsService } from '../../../core/services/violations.service';
import { authServiceStub, refused } from '../../../../storybook/company-fixtures';
import { HOMES, RECORDED, ROSA, violationDetail, violationRoute } from '../../../../storybook/violations-fixtures';
import { RecordViolationComponent } from './record-violation.component';

describe('RecordViolationComponent (041 US1)', () => {
  let svc: jasmine.SpyObj<ViolationsService>;
  let homes: jasmine.SpyObj<HomesService>;
  let navigate: jasmine.Spy;

  async function open() {
    svc = jasmine.createSpyObj<ViolationsService>('ViolationsService', ['record']);
    homes = jasmine.createSpyObj<HomesService>('HomesService', ['list']);
    svc.record.and.resolveTo(violationDetail());
    homes.list.and.resolveTo({ items: HOMES, total: 3, limit: 25, offset: 0 } as never);
    const r = await render(RecordViolationComponent, {
      providers: [provideRouter([]), violationRoute(), { provide: ViolationsService, useValue: svc }, { provide: HomesService, useValue: homes }, { provide: AuthService, useValue: authServiceStub(ROSA) }],
      configureTestBed: bed => { navigate = spyOn(bed.inject(Router), 'navigate').and.resolveTo(true); },
    });
    await settle(r);
    return r;
  }
  type Rendered = Awaited<ReturnType<typeof open>>;
  async function settle(r: { fixture: { whenStable(): Promise<unknown>; detectChanges(): void } }) {
    await r.fixture.whenStable();
    r.fixture.detectChanges();
    await new Promise(done => setTimeout(done));
    r.fixture.detectChanges();
  }
  const type = (label: RegExp, value: string) => fireEvent.input(screen.getByLabelText(label), { target: { value } });
  const press = async (r: Rendered, name: string) => { fireEvent.click(screen.getByRole('button', { name })); await settle(r); };
  const pick = async (r: Rendered, search: string, name: RegExp) => {
    fireEvent.input(screen.getByRole('combobox', { name: 'Home' }), { target: { value: search } });
    await settle(r);
    fireEvent.click(screen.getByRole('option', { name }));
    await settle(r);
  };
  const toasts = () => TestBed.inject(ToastService).toasts().map(t => t.message);
  afterEach(() => TestBed.inject(ToastService).clear());

  it('US1-AS1: records what was entered for the home that was found, then opens it', async () => {
    const r = await open();
    await pick(r, 'juniper', /3 Harbor Court, Unit B/);
    expect(homes.list).toHaveBeenCalledWith('c-sh', { search: 'juniper', filter: 'current' });
    fireEvent.change(screen.getByLabelText(/^Category/), { target: { value: 'Noise' } });
    type(/^Fix by/, '2027-01-08');
    type(/^Title/, 'Fence needs repair');
    type(/^Rule cited/, 'CC&R 7.3');
    type(/^What you saw/, 'Two panels are down.');
    const photo = new File(['x'], 'a.jpg');
    r.fixture.componentInstance.photos = [photo];

    await press(r, 'Record and email the owner');

    const [community, input, photos] = svc.record.calls.mostRecent().args;
    expect(community).toBe('c-sh');
    expect(input.id).toMatch(/^[0-9a-f-]{36}$/);
    expect(input).toEqual({ id: input.id, homeId: 'h-3b', category: 'Noise', title: 'Fence needs repair', ruleCited: 'CC&R 7.3', description: 'Two panels are down.', fixBy: '2027-01-08' });
    expect(photos).toEqual([photo]);
    expect(toasts()).toEqual(['“Fence needs repair” is recorded. The owner was emailed.']);
    expect(navigate).toHaveBeenCalledWith(['/app/board/violations', 'v-fence']);
  });

  it('US1-AS5: says before saving that a home has no owner email, and after saving that nobody was emailed', async () => {
    const r = await open();
    svc.record.and.resolveTo(violationDetail({ entries: [{ ...RECORDED, email: 'noAddress' }] }));
    await pick(r, '9 Lan', /9 Lantern Way/);
    expect(screen.getByText(/This home has no owner email/)).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Add one under Homes' }).getAttribute('href')).toBe('/app/board/settings/homes/h-9');
    await press(r, 'Record violation');
    expect(toasts()).toEqual(["“Fence needs repair” is recorded. The owner wasn't emailed, because this home has no owner email."]);
  });

  it('US1-AS3: names each problem at its field and keeps what was typed', async () => {
    const r = await open();
    type(/^Title/, 'Fence');
    svc.record.and.rejectWith(new HttpErrorResponse({ status: 422, error: { code: 'VALIDATION_ERROR', errors: [{ field: 'homeId', message: 'Choose a home.' }, { field: 'fixBy', message: 'Choose a date.' }] } }));
    await press(r, 'Record and email the owner');
    const home = screen.getByRole('combobox', { name: 'Home' });
    expect(home.getAttribute('aria-invalid')).toBe('true');
    expect(screen.getByLabelText(/^Fix by/).getAttribute('aria-invalid')).toBe('true');
    expect(screen.getByLabelText<HTMLInputElement>(/^Title/).value).toBe('Fence');
    fireEvent.click(screen.getByRole('link', { name: 'Choose a home.' }));
    expect(document.activeElement).toBe(home);
    expect(navigate).not.toHaveBeenCalledWith(['/app/board/violations', 'v-fence']);
  });

  it('US1-AS4: tries again with the same id after a lost answer', async () => {
    const r = await open();
    svc.record.and.rejectWith(new Error('offline'));
    await press(r, 'Record and email the owner');
    expect(screen.getByText("Couldn't save. Check your connection and try again.")).toBeTruthy();
    await press(r, 'Record and email the owner');
    const ids = svc.record.calls.allArgs().map(a => a[1].id);
    expect(ids.length).toBe(2);
    expect(ids[0]).toBe(ids[1]);
  });

  it('waits for photos that are still being prepared, and sends once', async () => {
    const r = await open();
    r.fixture.componentInstance.preparing.set(true);
    await press(r, 'Record and email the owner');
    expect(svc.record).not.toHaveBeenCalled();
    expect(screen.getAllByText('Wait until the photos are ready, then try again.').length).toBe(2);
    r.fixture.componentInstance.preparing.set(false);
    svc.record.and.returnValue(new Promise<ViolationDetail>(() => undefined));
    await press(r, 'Record and email the owner');
    await r.fixture.componentInstance.save();
    expect(svc.record).toHaveBeenCalledTimes(1);
  });

  it('US1-AS8, US1-AS9: shows a refusal', async () => {
    const r = await open();
    svc.record.and.rejectWith(new HttpErrorResponse({ status: 409, error: { code: 'HOME_RETIRED', message: 'This home is retired.' } }));
    await press(r, 'Record and email the owner');
    expect(screen.getByText('This home is retired.')).toBeTruthy();
    svc.record.and.rejectWith(refused(403, 'FORBIDDEN'));
    await press(r, 'Record and email the owner');
    expect(screen.getByText("You don't have access to this.")).toBeTruthy();
  });

  it('says when the homes could not be loaded, and goes back on Cancel', async () => {
    const r = await open();
    homes.list.and.rejectWith(new Error('offline'));
    fireEvent.input(screen.getByRole('combobox', { name: 'Home' }), { target: { value: 'x' } });
    await settle(r);
    expect(screen.getByText("The homes couldn't be loaded. Type again to try again.")).toBeTruthy();
    await press(r, 'Cancel');
    expect(navigate).toHaveBeenCalledWith(['/app/board/violations']);
  });
});
