import { Injectable } from '@angular/core';

/** An open PDF. Call `close` when done: the worker holds its memory. */
export interface OpenPdf {
  pageCount: number;
  /** Draws one page onto the canvas, `width` CSS pixels wide. */
  render(pageNumber: number, canvas: HTMLCanvasElement, width: number): Promise<void>;
  close(): void;
}

/**
 * 033: draws PDF pages with pdf.js. The site's CSP forbids framing the storage origin, and a frame
 * couldn't follow the page control anyway. pdf.js loads only when a PDF is opened; its worker and the
 * standard fonts are copied from the package at build time (angular.json).
 */
@Injectable({ providedIn: 'root' })
export class PdfRendererService {
  async open(data: ArrayBuffer): Promise<OpenPdf> {
    const pdfjs = await import('pdfjs-dist');
    const assets = new URL('assets/pdfjs/', document.baseURI).href;
    pdfjs.GlobalWorkerOptions.workerSrc = `${assets}pdf.worker.min.mjs`;
    // The worker takes ownership of the buffer, so it gets a copy. No eval: the CSP blocks it.
    const task = pdfjs.getDocument({ data: data.slice(0), standardFontDataUrl: `${assets}standard_fonts/`, isEvalSupported: false });
    const pdf = await task.promise;
    let drawing: { cancel(): void; promise: Promise<unknown> } | null = null;
    let latest = 0;
    return {
      pageCount: pdf.numPages,
      render: async (pageNumber, canvas, width) => {
        const request = ++latest;
        const page = await pdf.getPage(pageNumber);
        // One drawing per canvas: stop the current one and wait for it to let go.
        while (drawing && request === latest) {
          const previous = drawing;
          previous.cancel();
          await previous.promise.catch(() => undefined);
          if (drawing === previous) drawing = null;
        }
        if (request !== latest) return;
        const viewport = page.getViewport({ scale: width / page.getViewport({ scale: 1 }).width });
        const density = window.devicePixelRatio || 1;
        canvas.width = Math.floor(viewport.width * density);
        canvas.height = Math.floor(viewport.height * density);
        const context = canvas.getContext('2d')!;
        const current = page.render({ canvasContext: context, viewport, transform: density === 1 ? undefined : [density, 0, 0, density, 0, 0] });
        drawing = current;
        try {
          await current.promise;
        } catch (e) {
          // A newer page took over this canvas.
          if ((e as Error)?.name !== 'RenderingCancelledException') throw e;
        }
      },
      close: () => void task.destroy(),
    };
  }
}
