import { Component, ElementRef, Input, ViewChild } from '@angular/core';

/** 042: the frame of a page for someone who isn't signed in: the brand, a title and the content. */
@Component({
  selector: 'app-auth-card',
  standalone: true,
  template: `
    <div class="auth-page ac">
      <main class="card ac__card">
        <div class="ac__brand"><span class="logo-mark"></span><span class="hand ac__logo">NekoHOA</span></div>
        <h1 class="page-title" tabindex="-1" #title>{{ heading }}</h1>
        <ng-content />
      </main>
    </div>
  `,
  styles: [`
    .ac { align-items: center; justify-content: center; padding: 24px 16px; }
    .ac__card { width: 100%; max-width: 420px; display: flex; flex-direction: column; gap: 14px; padding: 28px 24px; }
    .ac__brand { display: flex; align-items: center; gap: 8px; }
    .ac__logo { font-size: 22px; font-weight: 700; }
    .ac__card h1:focus { outline: none; }
  `],
})
export class AuthCardComponent {
  @Input({ required: true }) heading = '';
  @ViewChild('title') private title?: ElementRef<HTMLElement>;

  /** For a page that changes what it shows, so that keyboards and screen readers start at the top of it. */
  focusTitle(): void {
    setTimeout(() => this.title?.nativeElement.focus());
  }
}
