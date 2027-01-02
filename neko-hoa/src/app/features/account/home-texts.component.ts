import { Component, ElementRef, EventEmitter, Injector, Input, Output, ViewChild, afterNextRender, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { HomeAlerts, NotificationSettingsService } from '../../core/services/notification-settings.service';
import { RATE_LIMITED_MESSAGE, SAVE_FAILED_MESSAGE, refusalCodeOf } from '../../shared/refusal-messages';
import { EditFormComponent, FieldControlDirective, FormError, FormFieldComponent } from '../../shared/patterns/form.component';

/** As the server checks it: a plus sign, then the country code and number. */
const E164 = /^\+[1-9]\d{1,14}$/;
const WRONG_NUMBER: FormError = { field: 'alertPhone', message: 'Enter the number with its country code, such as +19195551234.' };

/** 043 US3-AS4: turns a home's payment texts on, with a number and the person's consent, or off. */
@Component({
  selector: 'app-home-texts',
  standalone: true,
  imports: [FormsModule, EditFormComponent, FormFieldComponent, FieldControlDirective],
  template: `
    <div class="ht__row">
      <p class="ht__state">
        <b>By text: {{ home.textOn ? 'on, to ' + home.phone : 'off' }}</b><br />
        <span class="field-help">Goes to one mobile number for the home. It also gets the amount before auto-pay takes it.</span>
      </p>
      @if (!open()) {
        <button type="button" class="btn ht__btn" #button [disabled]="saving()" [attr.aria-label]="label + ' for ' + home.address" (click)="press()">{{ label }}</button>
      }
    </div>
    <p role="status" class="ht__note">{{ note() }}</p>
    @if (open()) {
      <app-edit-form submitLabel="Turn on texts" [label]="'Texts for ' + home.address" [errors]="errors()" [refusal]="refusal()" [saving]="saving()"
                     (submitted)="turnOn()" (cancelled)="close()">
        <div class="edit-form__grid">
          <app-form-field name="alertPhone" label="Mobile number" [wide]="true" help="With the country code, such as +19195551234.">
            <input class="field" appFieldControl type="tel" name="alertPhone" autocomplete="tel" [(ngModel)]="phone" />
          </app-form-field>
          <div class="field-help edit-form__wide">
            <p>By choosing “Turn on texts”: I agree to receive SMS payment alerts from NekoHOA. Msg &amp; data rates may apply. Reply STOP to opt out.</p>
            <p>Did you reply STOP to us before? Then text START to the same number first.</p>
          </div>
        </div>
      </app-edit-form>
    }
  `,
  styles: [`
    .ht__row { display: flex; flex-wrap: wrap; gap: 12px; align-items: center; min-height: 44px; }
    .ht__state { flex: 1 1 220px; overflow-wrap: anywhere; }
    .ht__btn { min-height: 44px; }
    .ht__note { font-size: 12px; }
  `],
})
export class HomeTextsComponent {
  private readonly settings = inject(NotificationSettingsService);
  private readonly injector = inject(Injector);
  @ViewChild('button') private button?: ElementRef<HTMLButtonElement>;

  @Input({ required: true }) home!: HomeAlerts;
  @Output() readonly changed = new EventEmitter<{ on: boolean; phone: string | null }>();

  phone = '';
  readonly open = signal(false);
  readonly saving = signal(false);
  readonly errors = signal<FormError[]>([]);
  readonly refusal = signal('');
  readonly note = signal('');

  get label(): string {
    return this.home.textOn ? 'Turn off texts' : 'Set up texts';
  }

  press(): void {
    this.note.set('');
    if (this.home.textOn) void this.turnOff();
    else {
      this.phone = this.home.phone ?? '';
      this.errors.set([]);
      this.refusal.set('');
      this.open.set(true);
    }
  }

  close(): void {
    this.open.set(false);
    this.focusButton();
  }

  async turnOn(): Promise<void> {
    if (this.saving()) return;
    this.refusal.set('');
    const phone = this.phone.trim();
    this.errors.set(E164.test(phone) ? [] : [WRONG_NUMBER]);
    if (this.errors().length) return;
    this.saving.set(true);
    try {
      this.changed.emit(await this.settings.setTexts(this.home.homeId, true, phone));
      this.note.set('✓ Saved');
      this.close();
    } catch (err) {
      const code = refusalCodeOf(err);
      if (code === 'VALIDATION_ERROR') this.errors.set([WRONG_NUMBER]);
      else this.refusal.set(this.failed(code));
    } finally {
      this.saving.set(false);
    }
  }

  private async turnOff(): Promise<void> {
    this.saving.set(true);
    try {
      this.changed.emit(await this.settings.setTexts(this.home.homeId, false, null));
      this.note.set('✓ Saved');
    } catch (err) {
      this.note.set(`⚠ Texts are still on. ${this.failed(refusalCodeOf(err))}`);
    } finally {
      this.saving.set(false);
      this.focusButton();
    }
  }

  private failed(code: string | null): string {
    if (code === 'RATE_LIMITED') return RATE_LIMITED_MESSAGE;
    return code === 'FORBIDDEN' ? 'You no longer have this home.' : SAVE_FAILED_MESSAGE;
  }

  private focusButton(): void {
    afterNextRender(() => this.button?.nativeElement.focus(), { injector: this.injector });
  }
}
