import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { AiConnectionService } from '../../core/services/ai-connection.service';
import { ToastService } from '../../core/services/toast.service';
import { ConnectAiPageComponent } from './connect-ai-page.component';
import { SERVER, aiProviders, connection, connections } from './ai-connections-testing';

describe('ConnectAiPageComponent (034 US3, US4)', () => {
  let service: jasmine.SpyObj<AiConnectionService>;

  beforeEach(() => {
    service = jasmine.createSpyObj<AiConnectionService>('AiConnectionService', ['list', 'disconnect']);
    service.list.and.resolveTo(connections());
    service.disconnect.and.resolveTo();
  });

  const open = () => render(ConnectAiPageComponent, { providers: aiProviders(service) });
  const pick = (name: string) => fireEvent.click(screen.getByRole('radio', { name }));

  // US4-S1
  it('shows the steps and the address for the assistant that is chosen', async () => {
    await open();
    await screen.findByText(SERVER);
    expect((screen.getByRole('radio', { name: 'Claude' }) as HTMLInputElement).checked).toBeTrue();
    expect(screen.getByText('Add custom connector')).toBeTruthy();
    expect(screen.getByRole('link', { name: /Open Claude connectors/ }).getAttribute('href')).toBe('https://claude.ai/customize/connectors');

    const expected: [string, string, string][] = [
      ['ChatGPT', 'Developer mode', SERVER],
      ['Claude Code', '/mcp', `claude mcp add --transport http nekohoa ${SERVER}`],
      ['Another app', 'Streamable HTTP', SERVER],
    ];
    for (const [assistant, label, value] of expected) {
      pick(assistant);
      expect(await screen.findByText(label)).withContext(assistant).toBeTruthy();
      expect(screen.getByText(value)).withContext(assistant).toBeTruthy();
      expect(screen.queryByText('Add custom connector')).withContext(assistant).toBeNull();
    }
  });

  // US4-S2
  it('copies the address and says so to a screen reader', async () => {
    const write = spyOn(navigator.clipboard, 'writeText').and.resolveTo();
    await open();
    fireEvent.click(await screen.findByRole('button', { name: 'Copy address' }));
    expect(await screen.findByRole('button', { name: 'Copied' })).toBeTruthy();
    expect(write).toHaveBeenCalledOnceWith(SERVER);
    expect(screen.getByRole('status').textContent).toBe('Copied.');
    pick('Claude Code');
    fireEvent.click(await screen.findByRole('button', { name: 'Copy command' }));
    await screen.findByRole('button', { name: 'Copied' });
    expect(write.calls.mostRecent().args).toEqual([`claude mcp add --transport http nekohoa ${SERVER}`]);
  });

  it('selects the address when the browser refuses to copy', async () => {
    spyOn(navigator.clipboard, 'writeText').and.rejectWith(new Error('no'));
    await open();
    fireEvent.click(await screen.findByRole('button', { name: 'Copy address' }));
    expect(await screen.findByText(/The text is selected/)).toBeTruthy();
    expect(getSelection()!.toString()).toBe(SERVER);
  });

  // US4-S3
  it('says so, and shows no steps, when AI connections are switched off', async () => {
    service.list.and.resolveTo(connections([], { enabled: false, serverUrl: null }));
    await open();
    expect(await screen.findByText(/isn't available right now/)).toBeTruthy();
    expect(screen.queryByRole('radiogroup')).toBeNull();
    expect(screen.queryByText('Connected apps')).toBeNull();
  });

  // US3-S1
  it('lists the connected apps', async () => {
    service.list.and.resolveTo(connections([connection(), connection({ id: 'a2', name: 'Claude Code', host: null, lastUsedAt: null })]));
    await open();
    const [first, second] = within(await screen.findByRole('region', { name: 'Connected apps' })).getAllByRole('listitem').map(i => i.textContent!);
    for (const part of ['Claude', 'claude.ai', 'Connected Dec 1, 2026', 'Last used Dec 20, 2026']) expect(first).toContain(part);
    for (const part of ['Claude Code', 'An app on your computer', 'Not used yet']) expect(second).toContain(part);
  });

  it('says when nothing is connected', async () => {
    await open();
    expect(await screen.findByText('Nothing is connected yet.')).toBeTruthy();
  });

  // US3-S2
  it('asks before disconnecting, then removes the app', async () => {
    service.list.and.resolveTo(connections([connection(), connection({ id: 'a2', name: 'Other app' })]));
    await open();
    fireEvent.click(await screen.findByRole('button', { name: 'Disconnect Claude' }));
    expect(service.disconnect).not.toHaveBeenCalled();
    fireEvent.click(within(screen.getByRole('dialog', { name: 'Disconnect Claude?' })).getByRole('button', { name: 'Disconnect' }));
    await screen.findByRole('button', { name: 'Disconnect Other app' });
    await new Promise(r => setTimeout(r));
    expect(service.disconnect).toHaveBeenCalledOnceWith('a1');
    expect(screen.queryByRole('button', { name: 'Disconnect Claude' })).toBeNull();
    expect(TestBed.inject(ToastService).toasts().map(t => t.message)).toEqual(['Claude is disconnected.']);
  });

  it('keeps the app listed when disconnecting fails, and treats an already ended one as gone', async () => {
    service.list.and.resolveTo(connections([connection()]));
    service.disconnect.and.rejectWith(new HttpErrorResponse({ status: 0 }));
    await open();
    fireEvent.click(await screen.findByRole('button', { name: 'Disconnect Claude' }));
    const confirm = within(screen.getByRole('dialog')).getByRole('button', { name: 'Disconnect' });
    fireEvent.click(confirm);
    expect(await screen.findByText("Couldn't disconnect it. Try again.")).toBeTruthy();
    service.disconnect.and.rejectWith(new HttpErrorResponse({ status: 404 }));
    fireEvent.click(confirm);
    expect(await screen.findByText('Nothing is connected yet.')).toBeTruthy();
  });

  it('offers a retry when it cannot load', async () => {
    service.list.and.returnValues(Promise.reject(new Error('offline')), Promise.resolve(connections()));
    await open();
    fireEvent.click(await screen.findByRole('button', { name: 'Try again' }));
    expect(await screen.findByText(SERVER)).toBeTruthy();
  });
});
