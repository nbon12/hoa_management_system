import { provideRouter } from '@angular/router';
import { fireEvent, render, screen } from '@testing-library/angular';
import { StatePanelComponent } from './state-panel.component';

// 037 US2-AS5: the five states name the thing listed and offer the next step.
describe('StatePanelComponent (037 US2-AS5)', () => {
  const show = (template: string, componentProperties = {}) =>
    render(template, { imports: [StatePanelComponent], providers: [provideRouter([])], componentProperties });

  it('says what is loading, to screen readers', async () => {
    await show('<app-state-panel kind="loading" noun="homes" />');
    expect(screen.getByRole('status').textContent!.trim()).toBe('Loading homes…');
  });

  it('says what failed, as an alert, and tries again', async () => {
    const retry = jasmine.createSpy();
    await show('<app-state-panel kind="error" noun="homes" (retry)="retry()" />', { retry });
    expect(screen.getByRole('alert').textContent).toContain("Couldn't load homes.");
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    expect(retry).toHaveBeenCalledTimes(1);
    // The button goes away once the page is loading, so the focus has moved off it.
    expect((document.activeElement as HTMLElement).classList).toContain('state-panel__area');
  });

  it('says nothing matches, and clears', async () => {
    const clear = jasmine.createSpy();
    await show('<app-state-panel kind="no-match" noun="homes" (clear)="clear()" />', { clear });
    expect(screen.getByRole('status').textContent).toContain('No homes match your search and filters.');
    fireEvent.click(screen.getByRole('button', { name: 'Clear search and filters' }));
    expect(clear).toHaveBeenCalledTimes(1);
  });

  it('says what is missing, with the projected next step', async () => {
    await show('<app-state-panel kind="empty" noun="homes" detail="Add the first one."><button>Add a home</button></app-state-panel>');
    expect(screen.getByText('There are no homes yet.')).toBeTruthy();
    expect(screen.getByText('Add the first one.')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Add a home' })).toBeTruthy();
  });

  it('refuses without naming what was asked for, and links to the start page', async () => {
    await show('<app-state-panel kind="denied" noun="homes of Willow Bend" heading="Willow Bend" detail="Willow Bend" />');
    const alert = screen.getByRole('alert');
    expect(alert.textContent).toContain("You don't have access to this.");
    expect(alert.textContent).not.toContain('Willow Bend');
    expect(screen.getByRole('link', { name: 'Go to my start page' }).getAttribute('href')).toBe('/app');
  });
});
