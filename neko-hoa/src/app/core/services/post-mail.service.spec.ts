import { TestBed } from '@angular/core/testing';
import { PostMailService } from './post-mail.service';
import { PostsService } from './posts.service';

describe('PostMailService (040 US3, FR-010)', () => {
  let svc: PostMailService;
  let sendEmails: jasmine.Spy;
  const POST = { id: 'p1', title: 'Pool opens', emailedCount: 131 };
  const turn = (sent: number, failed = 0) => Promise.resolve({ total: 131, sent, failed, remaining: 131 - sent - failed });

  beforeEach(() => {
    sendEmails = jasmine.createSpy();
    TestBed.configureTestingModule({ providers: [{ provide: PostsService, useValue: { sendEmails } }] });
    svc = TestBed.inject(PostMailService);
  });

  it('asks again until none remain, and says how far it is', async () => {
    const seen: number[] = [];
    sendEmails.and.callFake(() => { seen.push(svc.state()!.sent); return turn([50, 100, 128][seen.length - 1], seen.length === 3 ? 3 : 0); });
    await svc.send('c-1', POST);
    expect(seen).toEqual([0, 50, 100]);
    expect(sendEmails.calls.allArgs()).toEqual([['c-1', 'p1'], ['c-1', 'p1'], ['c-1', 'p1']]);
    expect(svc.state()).toEqual({ title: 'Pool opens', total: 131, sent: 128, failed: 3, phase: 'done' });
  });

  it('leaves the rest to the server when the connection fails or nothing moves', async () => {
    sendEmails.and.returnValues(turn(50), Promise.reject(new Error('offline')));
    await svc.send('c-1', POST);
    expect(svc.state()).toEqual(jasmine.objectContaining({ sent: 50, phase: 'waiting' }));

    sendEmails.and.callFake(() => turn(50));
    await svc.send('c-1', POST);
    expect(svc.state()?.phase).toBe('waiting');
    expect(sendEmails).toHaveBeenCalledTimes(4);
  });

  it('does nothing when nobody is emailed', async () => {
    await svc.send('c-1', { ...POST, emailedCount: 0 });
    expect(sendEmails).not.toHaveBeenCalled();
    expect(svc.state()).toBeNull();
  });

  it('US4-AS5: sends the emails to people who are going without a message, until none remain or nothing moves', async () => {
    sendEmails.and.returnValues(turn(100), turn(131));
    await svc.sendQuietly('c-1', 'e1');
    expect(sendEmails).toHaveBeenCalledTimes(2);
    sendEmails.and.returnValue(turn(100));
    await svc.sendQuietly('c-1', 'e1');
    expect(sendEmails).toHaveBeenCalledTimes(4);
    sendEmails.and.rejectWith(new Error('offline'));
    await svc.sendQuietly('c-1', 'e1');
    expect(svc.state()).toBeNull();
  });

  it('a newer post takes over the message', async () => {
    let finish!: (v: unknown) => void;
    sendEmails.and.returnValues(new Promise(ok => { finish = ok; }), turn(131));
    const first = svc.send('c-1', POST);
    await svc.send('c-1', { ...POST, id: 'p2', title: 'Newer' });
    finish({ total: 131, sent: 131, failed: 0, remaining: 0 });
    await first;
    expect(svc.state()).toEqual(jasmine.objectContaining({ title: 'Newer', phase: 'done' }));
  });

  it('keeps the message while sending, and drops it once it was seen', async () => {
    let finish!: (v: unknown) => void;
    sendEmails.and.returnValue(new Promise(ok => { finish = ok; }));
    const sending = svc.send('c-1', POST);
    svc.seen();
    expect(svc.state()?.phase).toBe('sending');
    finish({ total: 131, sent: 131, failed: 0, remaining: 0 });
    await sending;
    svc.seen();
    expect(svc.state()).toBeNull();
  });
});
