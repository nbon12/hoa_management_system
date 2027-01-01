import { Component, ElementRef, Input, OnInit, inject } from '@angular/core';

/** 042: fills in a form and presses its button when a story opens, to show what comes next. */
@Component({ selector: 'story-fill', standalone: true, template: '<ng-content />' })
export class FillComponent implements OnInit {
  @Input() values: Record<string, string> = {};
  @Input() press = '';
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  ngOnInit(): void {
    setTimeout(() => {
      for (const [name, value] of Object.entries(this.values)) {
        const input = this.host.nativeElement.querySelector<HTMLInputElement>(`input[name="${name}"]`);
        if (!input) continue;
        input.value = value;
        input.dispatchEvent(new Event('input', { bubbles: true }));
      }
      [...this.host.nativeElement.querySelectorAll('button')].find(b => b.textContent?.trim() === this.press)?.click();
    }, 50);
  }
}
