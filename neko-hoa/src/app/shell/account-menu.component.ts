import { Component, ElementRef, EventEmitter, HostListener, Input, Output, ViewChild, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CurrentUser } from '../core/models';

/**
 * 042 FR-013: the menu under the person's initials, for what concerns their account and not a home or
 * community. Its pages also have an address in the company area, so that the side menu stays the same.
 * Keyboard: as `app-company-menu`.
 */
@Component({
  selector: 'app-account-menu',
  standalone: true,
  imports: [RouterLink],
  template: `
    <button type="button" #button class="amenu__btn" aria-haspopup="menu" aria-controls="account-menu"
            [attr.aria-expanded]="open()"
            (click)="toggle()" (keydown.arrowdown)="openMenu($event)">
      <span class="avatar">{{ user.initials }}</span><span class="sr-only">, {{ user.firstName }} {{ user.lastName }}, your account</span><span class="amenu__arrow" aria-hidden="true">▾</span>
    </button>
    @if (open()) {
      <div class="amenu__panel" id="account-menu" (keydown)="onMenuKey($event)">
        <p class="amenu__who" id="account-menu-who"><b>{{ user.firstName }} {{ user.lastName }}</b><br /><span class="muted">{{ user.email }}</span></p>
        <ul role="menu" aria-labelledby="account-menu-who">
          @for (page of pages; track page.path) {
            <li role="none">
              <a role="menuitem" class="amenu__item" tabindex="-1" [routerLink]="(companyArea ? '/app/company/account/' : '/app/account/') + page.path" (click)="close(false)">{{ page.label }}</a>
            </li>
          }
          <li role="none"><button type="button" role="menuitem" class="amenu__item" tabindex="-1" (click)="signOut.emit()">Sign out</button></li>
        </ul>
      </div>
    }
  `,
  styles: [`
    :host { position: relative; display: inline-flex; }
    .amenu__btn {
      display: inline-flex; align-items: center; justify-content: center; gap: 4px; min-width: 44px; min-height: 44px; padding: 0 4px;
      border: none; border-radius: 12px; background: transparent; color: var(--ink); font: inherit; cursor: pointer;
    }
    .amenu__panel {
      position: absolute; right: 0; top: calc(100% + 4px); z-index: 50; min-width: 220px; max-width: calc(100vw - 32px);
      background: var(--paper); border: 1.5px solid var(--ink); border-radius: 12px; padding: 6px;
    }
    .amenu__panel ul { list-style: none; }
    .amenu__who { padding: 8px 10px; margin-bottom: 4px; border-bottom: 1px solid var(--line); overflow-wrap: anywhere; }
    .amenu__item {
      display: flex; align-items: center; width: 100%; min-height: 44px; padding: 8px 10px; border: none; border-radius: 8px;
      background: transparent; color: var(--ink); font: inherit; text-align: left; text-decoration: none; cursor: pointer;
    }
    .amenu__item:hover, .amenu__item:focus { background: var(--lav); outline: none; }
  `],
})
export class AccountMenuComponent {
  @Input({ required: true }) user!: CurrentUser;
  @Input() companyArea = false;
  @Output() readonly signOut = new EventEmitter<void>();

  @ViewChild('button', { static: true }) private button!: ElementRef<HTMLButtonElement>;
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  /** Each needs a route under `app/account/` and one under `app/company/account/`. */
  readonly pages = [{ label: 'Notification settings', path: 'notifications' }, { label: 'Password', path: 'password' }];
  readonly open = signal(false);

  toggle(): void {
    if (this.open()) this.close(true);
    else this.openMenu();
  }

  openMenu(event?: Event): void {
    event?.preventDefault();
    this.open.set(true);
    setTimeout(() => this.items()[0]?.focus());
  }

  close(returnFocus: boolean): void {
    this.open.set(false);
    if (returnFocus) this.button.nativeElement.focus();
  }

  onMenuKey(event: KeyboardEvent): void {
    const items = this.items();
    const index = items.indexOf(document.activeElement as HTMLElement);
    const move = (to: number) => { event.preventDefault(); items[(to + items.length) % items.length]?.focus(); };
    switch (event.key) {
      case 'ArrowDown': return move(index + 1);
      case 'ArrowUp': return move(index - 1);
      case 'Home': return move(0);
      case 'End': return move(items.length - 1);
      case 'Escape': event.preventDefault(); return this.close(true);
      case 'Tab': return this.close(false);
    }
  }

  @HostListener('document:click', ['$event'])
  onDocumentClick(event: MouseEvent): void {
    if (this.open() && !this.host.nativeElement.contains(event.target as Node)) this.close(false);
  }

  private items(): HTMLElement[] {
    return Array.from(this.host.nativeElement.querySelectorAll<HTMLElement>('.amenu__item'));
  }
}
