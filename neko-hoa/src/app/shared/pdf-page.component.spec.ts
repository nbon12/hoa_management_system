import { render, screen } from '@testing-library/angular';
import { until } from '../features/board/architectural/arc-testing';
import { PdfPageComponent } from './pdf-page.component';
import { OpenPdf, PdfRendererService } from './pdf-renderer.service';

/** A two-page PDF: page 1 has a black square, page 2 is empty. */
export function tinyPdf(): ArrayBuffer {
  const square = '0 0 100 100 re f';
  const objects = [
    '<</Type/Catalog/Pages 2 0 R>>',
    '<</Type/Pages/Kids[3 0 R 4 0 R]/Count 2>>',
    '<</Type/Page/Parent 2 0 R/MediaBox[0 0 100 100]/Contents 5 0 R/Resources<<>>>>',
    '<</Type/Page/Parent 2 0 R/MediaBox[0 0 100 200]/Resources<<>>>>',
    `<</Length ${square.length}>>stream\n${square}\nendstream`,
  ];
  let text = '%PDF-1.4\n';
  const offsets = objects.map((o, i) => {
    const at = text.length;
    text += `${i + 1} 0 obj${o}endobj\n`;
    return at;
  });
  const xref = text.length;
  text += `xref\n0 6\n0000000000 65535 f \n${offsets.map(o => `${String(o).padStart(10, '0')} 00000 n \n`).join('')}trailer<</Size 6/Root 1 0 R>>\nstartxref\n${xref}\n%%EOF`;
  return new TextEncoder().encode(text).buffer as ArrayBuffer;
}

const pixel = (c: HTMLCanvasElement) => Array.from(c.getContext('2d')!.getImageData(c.width / 2, c.height / 2, 1, 1).data.slice(0, 3));

describe('PDF pages (033 US3)', () => {
  it('draws the requested page of a real PDF, and can be asked for another', async () => {
    const pdf = await new PdfRendererService().open(tinyPdf());
    const canvas = document.createElement('canvas');
    expect(pdf.pageCount).toBe(2);
    await pdf.render(1, canvas, 100);
    expect(pixel(canvas)).toEqual([0, 0, 0]);
    await pdf.render(2, canvas, 100);
    expect(pixel(canvas)).toEqual([255, 255, 255]);
    expect(canvas.height).toBe(canvas.width * 2);
    pdf.close();
  });

  it('draws only the last page asked for when asked twice at once', async () => {
    const pdf = await new PdfRendererService().open(tinyPdf());
    const canvas = document.createElement('canvas');
    await Promise.all([pdf.render(1, canvas, 100), pdf.render(2, canvas, 100), pdf.render(1, canvas, 100), pdf.render(2, canvas, 100)]);
    expect(pixel(canvas)).toEqual([255, 255, 255]);
    expect(canvas.height).toBe(canvas.width * 2);
    pdf.close();
  });

  it('shows the next page after one that could not be drawn', async () => {
    const pdf = fake();
    pdf.render.and.returnValues(Promise.reject(new Error('bad page')), Promise.resolve());
    const r = await render(PdfPageComponent, {
      inputs: { data: new ArrayBuffer(1), page: 1 },
      providers: [{ provide: PdfRendererService, useValue: { open: () => Promise.resolve(pdf) } }],
    });
    await screen.findByRole('alert');
    await r.rerender({ inputs: { page: 2 }, partialUpdate: true });
    await until(() => screen.queryByRole('alert') === null);
    expect(screen.getByRole('img', { name: 'Page 2 of the PDF' }).classList).not.toContain('pdf__hidden');
  });

  function fake() {
    const pdf: jasmine.SpyObj<OpenPdf> = jasmine.createSpyObj<OpenPdf>('OpenPdf', ['render', 'close'], { pageCount: 3 });
    pdf.render.and.resolveTo();
    return pdf;
  }

  it('follows the page, and closes the file when it goes', async () => {
    const pdf = fake();
    const counts: number[] = [];
    const r = await render(PdfPageComponent, {
      inputs: { data: new ArrayBuffer(1), page: 1 },
      on: { opened: count => counts.push(count) },
      providers: [{ provide: PdfRendererService, useValue: { open: () => Promise.resolve(pdf) } }],
    });
    await until(() => pdf.render.calls.count() === 1);
    expect(counts).toEqual([3]);
    await r.rerender({ inputs: { page: 2 }, partialUpdate: true });
    await until(() => pdf.render.calls.count() === 2);
    expect(pdf.render.calls.allArgs().map(a => a[0])).toEqual([1, 2]);
    expect(screen.getByRole('img', { name: 'Page 2 of the PDF' })).toBeTruthy();
    r.fixture.destroy();
    expect(pdf.close).toHaveBeenCalled();
  });

  it('says so when the file cannot be shown', async () => {
    await render(PdfPageComponent, {
      inputs: { data: new ArrayBuffer(1), page: 1 },
      providers: [{ provide: PdfRendererService, useValue: { open: () => Promise.reject(new Error('bad')) } }],
    });
    expect((await screen.findByRole('alert')).textContent).toContain("can't be shown here");
  });
});
