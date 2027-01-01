import { Component, signal } from '@angular/core';
import { render, screen, fireEvent } from '@testing-library/angular';
import { until } from '../../features/board/architectural/arc-testing';
import { EditFormComponent } from '../patterns/form.component';
import { PhotoInputComponent } from './photo-input.component';
import { LONGEST_SIDE, shrinkPhoto } from './shrink-photo';

async function picture(name: string, width: number, height: number, type = 'image/jpeg'): Promise<File> {
  const canvas = Object.assign(document.createElement('canvas'), { width, height });
  canvas.getContext('2d')!.fillRect(0, 0, width, height);
  return new File([await new Promise<Blob>(done => canvas.toBlob(b => done(b!), type))], name, { type });
}

describe('shrinkPhoto (041 FR-007)', () => {
  async function size(file: File) {
    const bitmap = await createImageBitmap(file);
    return [bitmap.width, bitmap.height];
  }

  it('brings a large photo down, keeping its shape, and leaves a small one its size', async () => {
    const large = await shrinkPhoto(await picture('front.large.png', 3000, 1500, 'image/png'));
    expect([large.name, large.type]).toEqual(['front.large.jpg', 'image/jpeg']);
    expect(await size(large)).toEqual([LONGEST_SIDE, LONGEST_SIDE / 2]);
    expect(await size(await shrinkPhoto(await picture('a.jpg', 40, 30)))).toEqual([40, 30]);
  });

  it('leaves out what a phone stores in a photo, such as the place', async () => {
    const original = new Uint8Array(await (await picture('a.jpg', 8, 8)).arrayBuffer());
    const note = new TextEncoder().encode('Exif\0\0GPS 35.79N 78.78W');
    const withPlace = new File([original.slice(0, 2), new Uint8Array([0xff, 0xe1, 0, note.length + 2]), note, original.slice(2)], 'a.jpg', { type: 'image/jpeg' });
    expect(await withPlace.text()).toContain('GPS 35.79N');
    expect(await (await shrinkPhoto(withPlace)).text()).not.toContain('GPS');
  });
});

describe('PhotoInputComponent (041 FR-007)', () => {
  @Component({
    standalone: true, imports: [EditFormComponent, PhotoInputComponent],
    template: `<app-edit-form submitLabel="Save" [errors]="errors()"><app-photo-input [max]="2" note="The owner sees them." (photosChange)="names = nameAll($event)" (workingChange)="working.push($event)" /></app-edit-form>`,
  })
  class HostComponent {
    errors = signal<{ field: string; message: string }[]>([]);
    names: string[] = [];
    working: boolean[] = [];
    nameAll(files: readonly File[]) { return files.map(f => f.name); }
  }

  async function open() {
    const r = await render(HostComponent);
    const host = r.fixture.componentInstance;
    const choose = async (...files: File[]) => {
      const list = new DataTransfer();
      files.forEach(f => list.items.add(f));
      const input = screen.getByLabelText<HTMLInputElement>(/^Photos/);
      input.files = list.files;
      const done = host.working.length + 2;
      fireEvent.change(input);
      // The browser shrinks each photo, which takes a busy machine seconds.
      await until(() => host.working.length >= done, 15_000);
      r.fixture.detectChanges();
    };
    return { r, host, choose };
  }

  it('adds photos, lists them by name and removes one', async () => {
    const { r, host, choose } = await open();
    expect(screen.getByText('JPG or PNG, up to 2 photos. The owner sees them.')).toBeTruthy();
    await choose(await picture('front.png', 20, 20, 'image/png'), await picture('side.jpg', 20, 20));
    expect(host.names).toEqual(['front.jpg', 'side.jpg']);
    expect(host.working).toEqual([true, false]);
    expect(screen.getByText('2 photos added')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Remove front.jpg' }));
    r.fixture.detectChanges();
    expect(host.names).toEqual(['side.jpg']);
    expect(document.activeElement).toBe(screen.getByLabelText(/^Photos/));
  }, 20_000);

  it('names what it leaves out, and keeps the rest', async () => {
    const { host, choose } = await open();
    await choose(new File(['x'], 'plan.pdf', { type: 'application/pdf' }), await picture('a.jpg', 9, 9));
    expect(screen.getByText('“plan.pdf” isn\'t a JPG or PNG photo.')).toBeTruthy();
    expect(host.names).toEqual(['a.jpg']);
    await choose(new File(['not a picture'], 'broken.jpg', { type: 'image/jpeg' }));
    expect(screen.getByText("“broken.jpg” couldn't be read as a photo.")).toBeTruthy();
    await choose(await picture('b.jpg', 9, 9), await picture('c.jpg', 9, 9));
    expect(screen.getByText('Add at most 2 photos.')).toBeTruthy();
    expect(host.names).toEqual(['a.jpg', 'b.jpg']);
  }, 20_000);

  it("shows the server's problem with the photos", async () => {
    const { r, host } = await open();
    host.errors.set([{ field: 'photos', message: 'These photos are too large together.' }]);
    r.fixture.detectChanges();
    expect(screen.getByLabelText(/^Photos/).getAttribute('aria-invalid')).toBe('true');
    // Once in the form's summary, and once at the field.
    expect(screen.getAllByText('These photos are too large together.').length).toBe(2);
  });
});
