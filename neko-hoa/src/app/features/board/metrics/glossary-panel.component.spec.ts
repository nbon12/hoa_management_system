import { fireEvent, render, screen } from '@testing-library/angular';
import { NUMBERS } from '../../../../storybook/board-home-fixtures';
import { GlossaryPanelComponent } from './glossary-panel.component';

describe('GlossaryPanelComponent (025 US4)', () => {
  const rows = NUMBERS.CommunityMetrics;
  const open = (target: string, close = jasmine.createSpy('close')) => render(GlossaryPanelComponent, { inputs: { descriptors: rows, target }, on: { close } });
  const entry = (id: string) => document.querySelector<HTMLElement>(`[data-glossary-id="${id}"]`)!;

  it('FR-034: has one definition per number, from the same descriptors', async () => {
    await open('late-30');
    expect(screen.getAllByRole('definition').map(d => d.textContent)).toEqual(rows.map(m => m.definitionText));
  });

  it('US4-S2, FR-033: opens at the number that was asked about, marks it and moves the focus there', async () => {
    // Inside a page, as it is used: Angular only runs a child's view hooks when its parent changes.
    const r = await render('<app-glossary-panel [descriptors]="rows" [target]="target" />', { imports: [GlossaryPanelComponent], componentProperties: { rows, target: 'late-60' } });
    expect(document.activeElement).toBe(entry('late-60'));
    expect(entry('late-60').classList).toContain('metric-glossary__item--target');
    expect(document.querySelectorAll('.metric-glossary__item--target').length).toBe(1);

    await r.rerender({ componentProperties: { rows, target: 'autopay' } });
    expect(document.activeElement).toBe(entry('autopay'));
    expect(entry('late-60').classList).not.toContain('metric-glossary__item--target');
  });

  it('closes on Esc and on its button', async () => {
    const close = jasmine.createSpy('close');
    await open('late-30', close);
    fireEvent.keyDown(screen.getByRole('dialog', { name: 'What the numbers mean' }), { key: 'Escape' });
    fireEvent.click(screen.getByRole('button', { name: 'Close the definitions' }));
    expect(close).toHaveBeenCalledTimes(2);
  });
});
