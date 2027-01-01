import { fireEvent, render, screen, within } from '@testing-library/angular';
import { HomesService, OwnerInvitationsPreview } from '../../../core/services/homes.service';
import { refused } from '../../../../storybook/company-fixtures';
import { InviteOwnersComponent } from './invite-owners.component';

describe('InviteOwnersComponent (038 US3)', () => {
  let svc: jasmine.SpyObj<HomesService>;
  let changed: jasmine.Spy;
  let host: HTMLElement;

  async function open(preview: OwnerInvitationsPreview | Error) {
    svc = jasmine.createSpyObj<HomesService>('HomesService', ['ownerInvitations', 'inviteOwners']);
    if (preview instanceof Error) svc.ownerInvitations.and.rejectWith(preview); else svc.ownerInvitations.and.resolveTo(preview);
    changed = jasmine.createSpy('changed');
    const r = await render(InviteOwnersComponent, { inputs: { communityId: 'c-sh', communityName: 'Willow Bend' }, on: { changed }, providers: [{ provide: HomesService, useValue: svc }] });
    host = r.container as HTMLElement;
    await r.fixture.componentInstance.ask();
    r.fixture.detectChanges();
    return r;
  }
  async function confirm(r: Awaited<ReturnType<typeof open>>) {
    fireEvent.click(screen.getByRole('button', { name: 'Invite owners' }));
    await r.fixture.whenStable();
    r.fixture.detectChanges();
  }
  const lines = () => within(host).getAllByRole('listitem').map(li => li.textContent!.trim());

  it('US3-AS2: says how many would be invited, how many have no email, and when, before inviting anyone', async () => {
    const r = await open({ ready: 7, noEmail: 2, sendsNow: true });

    expect(screen.getByRole('dialog', { name: 'Invite 7 owners?' })).toBeTruthy();
    expect(lines()).toEqual(['The owners of 7 homes with no resident get an email now.', 'The links in them work for 72 hours.',
      "2 homes have no owner email, so their owners aren't invited. Add the emails first, or invite them later.", 'Expired invitations are replaced with new ones.']);
    fireEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    r.fixture.detectChanges();
    expect(svc.inviteOwners).not.toHaveBeenCalled();
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('US3-AS2: says that invitations wait while the community is being set up', async () => {
    const r = await open({ ready: 1, noEmail: 1, sendsNow: false });
    expect(screen.getByRole('dialog', { name: 'Invite 1 owner?' })).toBeTruthy();
    expect(lines().slice(0, 3)).toEqual(['1 invitation is saved now.', 'They are emailed when Willow Bend is marked Active.',
      "1 home has no owner email, so its owner isn't invited. Add the email first, or invite them later."]);

    svc.inviteOwners.and.resolveTo({ invited: 1, leftOut: [], next: null });
    await confirm(r);
    expect(screen.getByRole('status').textContent).toContain('1 owner will be invited when Willow Bend is marked Active.');
  });

  it('US3-AS4: goes through every batch, and names each owner left out with the reason', async () => {
    const r = await open({ ready: 53, noEmail: 0, sendsNow: true });
    svc.inviteOwners.and.returnValues(
      Promise.resolve({ invited: 49, leftOut: [{ homeId: 'a', address: '40 Lantern Way', reason: "You can't invite yourself." }], next: 'h50' }),
      Promise.resolve({ invited: 2, leftOut: [{ homeId: 'b', address: '41 Lantern Way', reason: 'Too many emails.' }], next: null }));

    await confirm(r);

    expect(svc.inviteOwners.calls.allArgs()).toEqual([['c-sh', null], ['c-sh', 'h50']]);
    expect(screen.getByText('51 owners were invited.')).toBeTruthy();
    expect(screen.getByText("2 owners weren't invited.")).toBeTruthy();
    expect(lines()).toEqual(["40 Lantern Way: You can't invite yourself.", '41 Lantern Way: Too many emails.']);
    expect(changed).toHaveBeenCalledTimes(1);
  });

  it('shows how far it is, and doesn\'t start twice', async () => {
    const r = await open({ ready: 60, noEmail: 0, sendsNow: true });
    svc.inviteOwners.and.returnValues(Promise.resolve({ invited: 50, leftOut: [], next: 'h50' }), new Promise(() => undefined));
    fireEvent.click(screen.getByRole('button', { name: 'Invite owners' }));
    await new Promise(done => setTimeout(done));
    r.fixture.detectChanges();

    expect(screen.getByRole('status').textContent).toBe('Inviting owners… 50 of 60 homes done.');
    await r.fixture.componentInstance.ask();
    expect(svc.ownerInvitations).toHaveBeenCalledTimes(1);
  });

  for (const [err, text] of [[refused(429, 'RATE_LIMITED'), 'Too many requests. Wait a few minutes, then try again.'], [new Error('offline'), 'The connection was lost.']] as const) {
    it(`stopped halfway (${text}), keeps what was done and says how to go on`, async () => {
      const r = await open({ ready: 60, noEmail: 0, sendsNow: true });
      svc.inviteOwners.and.returnValues(Promise.resolve({ invited: 50, leftOut: [], next: 'h50' }), Promise.reject(err));
      await confirm(r);
      expect(screen.getByText('50 owners were invited.')).toBeTruthy();
      expect(screen.getByRole('alert').textContent).toContain(`${text} Choose “Invite owners” again to invite the rest.`);
      expect(changed).toHaveBeenCalled();
    });
  }

  it('says when there is nobody to invite', async () => {
    await open({ ready: 0, noEmail: 2, sendsNow: true });
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(screen.getByRole('alert').textContent).toContain('There is nobody to invite yet. 2 homes have no owner email');
  });

  it('says when it couldn\'t check', async () => {
    await open(new Error('offline'));
    expect(screen.getByRole('alert').textContent).toContain("Couldn't check who can be invited.");
  });
});
