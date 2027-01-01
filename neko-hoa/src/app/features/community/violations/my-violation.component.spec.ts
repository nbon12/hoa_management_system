import { HttpErrorResponse } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { ViolationDetail, ViolationsService } from '../../../core/services/violations.service';
import { until } from '../../board/architectural/arc-testing';
import { refused } from '../../../../storybook/company-fixtures';
import { CLOSED, MOVED, PICTURE, RECORDED, REPLIED, SAID_FIXED, asResident, entry, violationDetail, violationRoute } from '../../../../storybook/violations-fixtures';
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

  it('US2-AS1, US3-AS5: shows category, status, date and, newest first, what each person did and when', async () => {
    const closed = entry('closed', '2026-12-20T15:00:00Z', { authorName: 'Sam Okafor', text: 'Thank you.' });
    const reopened = entry('reopened', '2026-12-21T15:00:00Z', { authorName: 'Ana Ruiz', text: 'It fell down.', previousFixBy: '2027-01-15', fixBy: '2027-01-29' });
    await open(asResident(violationDetail({ fixBy: '2027-01-29', entries: [reopened, closed, MOVED, REPLIED, RECORDED] })));
    const facts = within(screen.getByRole('region', { name: 'Details' })).getAllByRole('definition').map(d => d.textContent!.trim());
    expect(facts.slice(0, 3)).toEqual(['Open', 'Jan 29, 2027', 'Maintenance']);
    const history = within(screen.getByRole('region', { name: 'History' })).getAllByRole('listitem').map(li => [...li.children].slice(0, 2).map(c => c.textContent));
    expect(history).toEqual([
      ['Violation reopened, to fix by Jan 29, 2027', 'Ana Ruiz · Dec 21, 2026, 10:00 AM EST'],
      ['Violation closed', 'Sam Okafor · Dec 20, 2026, 10:00 AM EST'],
      ['Fix-by date changed from Jan 8, 2027 to Jan 15, 2027', 'Rosa Valdez · Dec 19, 2026, 9:20 AM EST'],
      ['June Hale replied', 'Dec 18, 2026, 4:12 PM EST'],
      ['Violation recorded, to fix by Jan 8, 2027', 'Rosa Valdez · Dec 16, 2026, 10:01 AM EST'],
    ]);
  });

  for (const [what, message, count] of [['only a message', 'On it.', 0], ['only a photo', '', 1]] as const) {
    it(`US2-AS4: sends ${what}`, async () => {
      const r = await open();
      if (message) write(message);
      r.fixture.componentInstance.photos = Array.from({ length: count }, () => new File(['x'], 'a.jpg'));
      await send(r);
      const [, reply, photos] = svc.reply.calls.mostRecent().args;
      expect([reply.message, reply.fixed, photos.length]).toEqual([message, false, count]);
      expect(screen.getByText('Your reply was sent to your Community Manager.')).toBeTruthy();
    });
  }

  it('US2-AS5: after "Yes, it is fixed" it stays open, and I can still reply', async () => {
    await open(FIXED);
    const details = within(screen.getByRole('region', { name: 'Details' }));
    expect(details.getByText('Open')).toBeTruthy();
    expect(details.getByText('Owner says fixed')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Send reply' })).toBeTruthy();
  });

  it('US2-AS7: takes at most 5 photos, and only JPG or PNG', async () => {
    const r = await open();
    const canvas = Object.assign(document.createElement('canvas'), { width: 8, height: 8 });
    canvas.getContext('2d')!.fillRect(0, 0, 8, 8);
    const blob = await new Promise<Blob>(done => canvas.toBlob(b => done(b!), 'image/png'));
    const choose = async (...files: File[]) => {
      const list = new DataTransfer();
      files.forEach(f => list.items.add(f));
      const input = screen.getByLabelText<HTMLInputElement>(/^Photos/, { selector: 'input' });
      input.files = list.files;
      fireEvent.change(input);
      // The browser shrinks each photo, which takes a busy machine seconds.
      await until(() => !r.fixture.componentInstance.preparing(), 15_000);
      await settle(r);
    };
    await choose(new File(['x'], 'plan.pdf', { type: 'application/pdf' }));
    expect(screen.getByText('“plan.pdf” isn\'t a JPG or PNG photo.')).toBeTruthy();
    await choose(...Array.from({ length: 6 }, (_, n) => new File([blob], `${n}.png`, { type: 'image/png' })));
    expect(screen.getByText('Add at most 5 photos.')).toBeTruthy();
    expect(r.fixture.componentInstance.photos.length).toBe(5);
    expect(screen.getByLabelText<HTMLTextAreaElement>(/^Message/).maxLength).toBe(2000);
  }, 20_000);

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
