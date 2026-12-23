import { Component, ElementRef, effect, inject, input, output, signal, viewChild } from '@angular/core';
import { OpenPdf, PdfRendererService } from './pdf-renderer.service';

/** 033: one page of a PDF, drawn to fit its column. */
@Component({
  selector: 'app-pdf-page',
  standalone: true,
  template: `
    <div #frame class="pdf">
      @if (failed()) {
        <p class="field-error" role="alert">This PDF can't be shown here. Use “Open PDF” instead.</p>
      }
      <canvas #canvas role="img" [attr.aria-label]="'Page ' + page() + ' of the PDF'" [class.pdf__hidden]="failed()"></canvas>
    </div>
  `,
  styles: [`
    .pdf { width: 100%; }
    canvas { display: block; width: 100%; height: auto; background: #fff; border: 1px solid var(--line); border-radius: 6px; }
    .pdf__hidden { display: none; }
  `],
})
export class PdfPageComponent {
  private renderer = inject(PdfRendererService);
  readonly data = input<ArrayBuffer | null>(null);
  readonly page = input(1);
  /** Emits how many pages the PDF has once it is open. */
  readonly opened = output<number>();
  readonly failed = signal(false);
  private readonly pdf = signal<OpenPdf | null>(null);
  private readonly frame = viewChild.required<ElementRef<HTMLElement>>('frame');
  private readonly canvas = viewChild.required<ElementRef<HTMLCanvasElement>>('canvas');

  constructor() {
    effect(onCleanup => {
      const data = this.data();
      let stale = false;
      let opened: OpenPdf | null = null;
      onCleanup(() => {
        stale = true;
        opened?.close();
      });
      if (!data) return;
      this.renderer.open(data).then(
        pdf => {
          opened = pdf;
          if (stale) pdf.close();
          else {
            this.failed.set(false);
            this.pdf.set(pdf);
            this.opened.emit(pdf.pageCount);
          }
        },
        () => { if (!stale) this.failed.set(true); });
    });
    effect(() => {
      const pdf = this.pdf();
      const page = this.page();
      if (!pdf || page < 1 || page > pdf.pageCount) return;
      const width = this.frame().nativeElement.clientWidth || 600;
      this.failed.set(false);
      pdf.render(page, this.canvas().nativeElement, width).catch(() => this.failed.set(true));
    });
  }
}
