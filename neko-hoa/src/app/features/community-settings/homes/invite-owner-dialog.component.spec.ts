import { fireEvent, render, screen } from '@testing-library/angular';
import { CommunitySettingsService } from '../../../core/services/community-settings.service';
import { refused } from '../../../../storybook/company-fixtures';
import { HOMES, RETIRED } from '../../../../storybook/homes-fixtures';
import { InviteOwnerDialogComponent, canInviteOwner } from './invite-owner-dialog.component';

describe('InviteOwnerDialogComponent (038 US3-AS5)', () => {
  const PRIYA = HOMES[2];

  async function open(sendsNow = true) {
    const svc = jasmine.createSpyObj<CommunitySettingsService>('CommunitySettingsService', ['inviteResident']);
    svc.inviteResident.and.resolveTo({ invitationId: 'i', state: 'Pending', expiresAt: null });
    const [invited, dismissed] = [jasmine.createSpy('invited'), jasmine.createSpy('dismissed')];
    const r = await render(InviteOwnerDialogComponent, {
      inputs: { communityId: 'c-sh', communityName: 'Willow Bend', home: PRIYA, sendsNow }, on: { invited, dismissed }, providers: [{ provide: CommunitySettingsService, useValue: svc }],
    });
    const press = async (name: string) => { fireEvent.click(screen.getByRole('button', { name })); await r.fixture.whenStable(); r.fixture.detectChanges(); };
    return { svc, invited, dismissed, press };
  }

  it('says who gets the email, and sends it once confirmed', async () => {
    const { svc, invited, press } = await open();
    expect(screen.getByRole('dialog', { name: 'Invite the owner of 16 Lantern Way?' })).toBeTruthy();
    expect(screen.getByText('Priya Raman gets an email at priya@example.com.')).toBeTruthy();
    expect(svc.inviteResident).not.toHaveBeenCalled();

    await press('Invite owner');

    expect(svc.inviteResident).toHaveBeenCalledOnceWith('c-sh', 'h16', 'priya@example.com');
    expect(invited).toHaveBeenCalledOnceWith('Priya Raman was invited.');
  });

  it('says that the email waits while the community is being set up', async () => {
    const { invited, press } = await open(false);
    expect(screen.getByText('Priya Raman gets an email at priya@example.com when Willow Bend is marked Active.')).toBeTruthy();
    await press('Invite owner');
    expect(invited).toHaveBeenCalledOnceWith('Priya Raman will be invited when Willow Bend is marked Active.');
  });

  it('shows a refusal that trying again can\'t fix, with only Close', async () => {
    const { svc, dismissed, press } = await open();
    svc.inviteResident.and.rejectWith({ error: { code: 'SELF_GRANT_NOT_ALLOWED', message: "You can't give yourself a home." } });
    await press('Invite owner');
    expect(screen.getByRole('alert').textContent).toContain("You can't give yourself a home.");
    await press('Close');
    expect(dismissed).toHaveBeenCalled();
  });

  for (const [err, text] of [[refused(429, 'RATE_LIMITED'), 'Too many requests'], [new Error('offline'), "Couldn't send the invitation."]] as const) {
    it(`can try again after: ${text}`, async () => {
      const { svc, invited, press } = await open();
      svc.inviteResident.and.rejectWith(err);
      await press('Invite owner');
      expect(screen.getByRole('alert').textContent).toContain(text);
      svc.inviteResident.and.resolveTo({ invitationId: 'i', state: 'Pending', expiresAt: null });
      await press('Invite owner');
      expect(invited).toHaveBeenCalled();
    });
  }

  it('is offered only for a current home that nobody has or was invited to', () => {
    expect([...HOMES, RETIRED].filter(canInviteOwner).map(h => h.homeId)).toEqual(['h16', 'h18', 'h22']);
  });
});
