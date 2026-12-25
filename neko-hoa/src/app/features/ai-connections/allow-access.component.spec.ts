import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { AiConnectionService } from '../../core/services/ai-connection.service';
import { AllowAccessComponent } from './allow-access.component';
import { QUERY, access, aiProviders } from './ai-connections-testing';

describe('AllowAccessComponent (034 US1)', () => {
  let service: jasmine.SpyObj<AiConnectionService>;
  let leave: jasmine.Spy;
  const logout = jasmine.createSpy('logout');
  const REQUEST = {
    clientId: QUERY.client_id, redirectUri: QUERY.redirect_uri, responseType: 'code', codeChallenge: 'abc', codeChallengeMethod: 'S256',
    scope: QUERY.scope, resource: QUERY.resource, state: 's1',
  };

  beforeEach(() => {
    service = jasmine.createSpyObj<AiConnectionService>('AiConnectionService', ['check', 'answer']);
    service.check.and.resolveTo(access());
    service.answer.and.resolveTo('https://claude.ai/cb?code=x');
    leave = jasmine.createSpy('leave');
  });

  async function open(query: Record<string, string> = QUERY) {
    const r = await render(AllowAccessComponent, { providers: aiProviders(service, query, { logout }) });
    r.fixture.componentInstance.leave = leave;
    return r;
  }
  const refused = (status: number, message?: string) => new HttpErrorResponse({ status, error: message ? { message } : null });

  // US1-S3
  it('shows who asks, where the access goes, what it covers and what it cannot do', async () => {
    await open();
    expect(await screen.findByRole('heading', { name: 'Allow Claude to read your documents?' })).toBeTruthy();
    expect(service.check).toHaveBeenCalledOnceWith(REQUEST);
    expect(screen.getByText(/Access will be sent to/).textContent).toBe('Access will be sent to claude.ai.');
    expect(within(screen.getByRole('main')).getAllByRole('listitem').map(i => i.textContent)).toEqual(['Maple CourtOwner and board documents', 'Juniper Ridge MasterOwner documents']);
    expect(screen.getByText(/change anything/)).toBeTruthy();
    expect(screen.getByText('pat@example.test')).toBeTruthy();
    expect(leave).not.toHaveBeenCalled();
  });

  // US1-S4, US1-S5
  for (const [button, allow] of [['Allow', true], ["Don't allow", false]] as const)
    it(`"${button}" answers the request and goes back to the app`, async () => {
      await open();
      fireEvent.click(await screen.findByRole('button', { name: button }));
      expect(await screen.findByText('Taking you back to claude.ai…')).toBeTruthy();
      expect(service.answer).toHaveBeenCalledOnceWith(REQUEST, allow);
      expect(leave).toHaveBeenCalledOnceWith('https://claude.ai/cb?code=x');
    });

  // US1-S6
  it('explains a request that cannot be used, offers no Allow button and goes nowhere', async () => {
    service.check.and.rejectWith(refused(422, "The return address isn't registered to this app."));
    await open();
    expect(await screen.findByRole('heading', { name: "This request can't be used" })).toBeTruthy();
    expect(screen.getByText("The return address isn't registered to this app.")).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Allow' })).toBeNull();
    expect(leave).not.toHaveBeenCalled();
  });

  it('explains when the address carries no request, or connections are switched off', async () => {
    service.check.and.rejectWith(refused(400));
    const first = await open({});
    expect(await screen.findByText(/didn't send a complete request/)).toBeTruthy();
    first.fixture.destroy();
    TestBed.resetTestingModule();
    service.check.and.rejectWith(refused(404));
    await open();
    expect(await screen.findByText(/isn't available right now/)).toBeTruthy();
  });

  // US1-S7
  it('warns about an app on this computer', async () => {
    service.check.and.resolveTo(access({ clientName: 'Claude Code', sentTo: 'localhost', isLocalApp: true }));
    await open();
    expect(await screen.findByText(/Allow it only if you just started connecting an app there/)).toBeTruthy();
    expect(screen.queryByText(/Access will be sent to/)).toBeNull();
  });

  it('cannot be allowed when there is nothing to share', async () => {
    service.check.and.resolveTo(access({ communities: [] }));
    await open();
    expect(await screen.findByText(/There is nothing to share yet/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Allow' })).toBeNull();
    expect(screen.getByRole('button', { name: "Don't allow" })).toBeTruthy();
  });

  it('signs out and comes back to the same request with another account', async () => {
    await open();
    const router = TestBed.inject(Router);
    spyOnProperty(router, 'url').and.returnValue('/connect?client_id=c');
    const navigate = spyOn(router, 'navigate').and.resolveTo(true);
    fireEvent.click(await screen.findByRole('button', { name: 'Use another account' }));
    expect(logout).toHaveBeenCalled();
    expect(navigate).toHaveBeenCalledOnceWith(['/login'], { queryParams: { returnUrl: '/connect?client_id=c' } });
  });

  it('can be tried again after a failure, before and after the decision', async () => {
    service.check.and.returnValues(Promise.reject(refused(0)), Promise.resolve(access()));
    service.answer.and.rejectWith(refused(500));
    await open();
    fireEvent.click(within(await screen.findByRole('alert')).getByRole('button', { name: 'Try again' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Allow' }));
    expect(await screen.findByText(/That didn't work/)).toBeTruthy();
    expect((screen.getByRole('button', { name: 'Allow' }) as HTMLButtonElement).disabled).toBeFalse();
    expect(leave).not.toHaveBeenCalled();
  });
});
