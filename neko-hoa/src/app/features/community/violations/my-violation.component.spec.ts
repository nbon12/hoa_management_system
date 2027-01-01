import { HttpErrorResponse } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { ViolationDetail, ViolationsService } from '../../../core/services/violations.service';
import { refused } from '../../../../storybook/company-fixtures';
import { CLOSED, PICTURE, RECORDED, SAID_FIXED, asResident, violationDetail, violationRoute } from '../../../../storybook/violations-fixtures';
import { MyViolationComponent } from './my-violation.component';

describe('MyViolationComponent (041 US2)', () => {
  let svc: jasmine.SpyObj<ViolationsService>;
  const MINE = asResident(violationDetail());
  const FIXED = asResident(violationDetail({ ownerSaysFixed: true, entries: [SAID_FIXED, RECORDED], photos: [] }));

  async function open(v: ViolationDetail | object = MINE) {
    svc = jasmine.createSpyObj<ViolationsService>('ViolationsService', ['getMine', 'reply', 'myPhoto']);
    if ('version' in v) svc.getMine.and.resolveTo(v as ViolationDetail); else svc.getMine.and.rejectWith(v);
    svc.reply.and.resolveTo(FIXED);
    svc.myPhoto.and.resolveTo(PICTURE);
    const r = await render(MyViolationComponent, { providers: [provideRouter([]), violationRoute('v-fence'), { provide: ViolationsService, useValue: svc }] });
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
  const write = (text: string) => fireEvent.input(screen.getByLabelText(/^Message/), { target: { value: text } });
  const send = async (r: Rendered) => { fireEvent.click(screen.getByRole('button', { name: 'Send reply' })); await settle(r); };

  it('US2-AS1, US2-AS3: shows what to fix, where and by when, with the photos and the whole history', async () => {
    await open();
    expect(screen.getByText('3 Harbor Court, Unit B. Please fix this by Jan 15, 2027.')).toBeTruthy();
    expect(screen.getByText('Community rules (CC&R) 7.3, Fences and walls')).toBeTruthy();
    expect(within(screen.getByRole('region', { name: 'History' })).getAllByRole('listitem').length).toBe(3);
    expect(screen.queryByText(/Email sent/)).toBeNull();
    expect(svc.myPhoto.calls.allArgs()).toEqual([['v-fence', 'ph-1'], ['v-fence', 'ph-2']]);
    expect(screen.getByRole('button', { name: /^Photo 2, from June Hale/ })).toBeTruthy();
  });

  it('US2-AS4, US2-AS5: sends a message, photos and that it is fixed, then shows a new empty form', async () => {
    const r = await open();
    write('Both panels are back up.');
    const photo = new File(['x'], 'a.jpg');
    r.fixture.componentInstance.photos = [photo];
    fireEvent.click(screen.getByRole('radio', { name: /Yes, it is fixed/ }));
    await send(r);

    const [id, reply, photos] = svc.reply.calls.mostRecent().args;
    expect(id).toBe('v-fence');
    expect(reply.id).toMatch(/^[0-9a-f-]{36}$/);
    expect(reply).toEqual({ id: reply.id, message: 'Both panels are back up.', fixed: true });
    expect(photos).toEqual([photo]);
    expect(screen.getByText('Your reply was sent to your Community Manager.')).toBeTruthy();
    expect(screen.getByText(/You said this is fixed/)).toBeTruthy();
    expect(document.activeElement?.textContent).toContain('Your reply was sent');
    expect(screen.getByLabelText<HTMLTextAreaElement>(/^Message/).value).toBe('');
    expect(screen.getByRole<HTMLInputElement>('radio', { name: 'Not yet' }).checked).toBe(true);

    write('One more thing.');
    await send(r);
    const second = svc.reply.calls.mostRecent().args[1];
    expect([second.message, second.fixed, second.id === reply.id]).toEqual(['One more thing.', false, false]);
  });

  it('US2-AS4: tries again with the same id after a lost answer, and keeps what was typed', async () => {
    const r = await open();
    write('Hello');
    svc.reply.and.rejectWith(new Error('offline'));
    await send(r);
    expect(screen.getByText("Couldn't save. Check your connection and try again.")).toBeTruthy();
    expect(screen.getByLabelText<HTMLTextAreaElement>(/^Message/).value).toBe('Hello');
    await send(r);
    const ids = svc.reply.calls.allArgs().map(a => a[1].id);
    expect(ids[0]).toBe(ids[1]);
  });

  it('US2-AS7: names an empty reply, photos that are not ready and what the server found', async () => {
    const r = await open();
    write('   ');
    await send(r);
    expect(screen.getAllByText('Write a message or add a photo.').length).toBe(2);
    r.fixture.componentInstance.preparing.set(true);
    await send(r);
    expect(screen.getAllByText('Wait until the photos are ready, then try again.').length).toBeGreaterThan(1);
    expect(svc.reply).not.toHaveBeenCalled();
    r.fixture.componentInstance.preparing.set(false);
    write('Hi');
    svc.reply.and.rejectWith(new HttpErrorResponse({ status: 422, error: { code: 'VALIDATION_ERROR', errors: [{ field: 'photos', message: 'Too large.' }] } }));
    await send(r);
    expect(screen.getByLabelText(/^Photos/, { selector: 'input' }).getAttribute('aria-invalid')).toBe('true');
  });

  it('US2-AS6: a closed violation says when, and takes no reply', async () => {
    await open(asResident(CLOSED));
    expect(screen.getByText('This violation was closed on Jan 9, 2027. You have nothing more to do.')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Send reply' })).toBeNull();
  });

  it('US2-AS6: closed while I was writing: says so and keeps my words on the page', async () => {
    const r = await open();
    write('Both panels are back up.');
    svc.reply.and.rejectWith(refused(409, 'VIOLATION_CLOSED'));
    svc.getMine.and.resolveTo(asResident(CLOSED));
    await send(r);
    expect(screen.getByText(/closed while you were writing/)).toBeTruthy();
    expect(screen.getByText('Both panels are back up.')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Send reply' })).toBeNull();
  });

  it('says when it is overdue', async () => {
    await open(asResident(violationDetail({ overdue: true })));
    expect(screen.getByText('This was due by Jan 15, 2027. Please fix it, or reply to say when you will.')).toBeTruthy();
    expect(screen.queryByText(/Please fix this by/)).toBeNull();
  });

  it("US2-AS2, US2-AS8: names nothing when it isn't mine, or isn't any more", async () => {
    const r = await open();
    write('Hi');
    svc.reply.and.rejectWith(refused(403, 'FORBIDDEN'));
    await send(r);
    expect(screen.getByText("You don't have access to this.")).toBeTruthy();
    expect(screen.queryByText('Fence needs repair')).toBeNull();
    svc.getMine.and.rejectWith(new Error('offline'));
    await r.fixture.componentInstance.load();
    await settle(r);
    svc.getMine.and.rejectWith(refused(403, 'FORBIDDEN'));
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    await settle(r);
    expect(screen.getByText("You don't have access to this.")).toBeTruthy();
  });
});
