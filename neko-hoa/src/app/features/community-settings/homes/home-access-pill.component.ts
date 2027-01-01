import { Component, Input } from '@angular/core';
import { Home } from '../../../core/services/homes.service';

/** 038: whether anyone can see the home in the app, in words. */
@Component({
  selector: 'app-home-access-pill',
  standalone: true,
  template: `<span class="pill" [class.pill--ok]="label === 'Has access'" [class.pill--warn]="label === 'No resident' || label === 'Invitation expired'">{{ label }}</span>`,
})
export class HomeAccessPillComponent {
  @Input({ required: true }) home!: Pick<Home, 'retired' | 'access'>;

  get label(): string {
    if (this.home.retired) return 'Retired';
    return { HasAccess: 'Has access', Invited: 'Invited', InvitationExpired: 'Invitation expired', NoResident: 'No resident' }[this.home.access];
  }
}
