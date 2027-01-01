import { Component, ElementRef, computed, input, output, signal, viewChild } from '@angular/core';
import { FieldControlDirective, FormFieldComponent } from '../patterns/form.component';
import { shrinkPhoto } from './shrink-photo';

const MAX_BYTES = 10 * 1024 * 1024;

/**
 * 041 FR-007: choose photos for a violation or a reply, inside `app-edit-form`, whose `photos` error it shows.
 * Each one is made smaller right away. The server checks them again.
 */
@Component({
  selector: 'app-photo-input',
  standalone: true,
  imports: [FormFieldComponent, FieldControlDirective],
  template: `
    <app-form-field name="photos" label="Photos" [optional]="true" [help]="help()" [error]="problem()" [wide]="true">
      <input class="field" type="file" accept="image/jpeg,image/png" multiple appFieldControl #picker (change)="choose(picker)" />
    </app-form-field>
    <div role="status">
      @if (working()) { <p class="muted">Preparing photos…</p> }
      @else if (photos().length) { <p class="form-field__label">{{ photos().length === 1 ? '1 photo added' : photos().length + ' photos added' }}</p> }
    </div>
    @if (photos().length) {
      <ul class="photo-input__list">
        @for (p of photos(); track p) {
          <li><span>{{ p.name }}</span><button type="button" class="btn" [attr.aria-label]="'Remove ' + p.name" (click)="remove(p)">Remove</button></li>
        }
      </ul>
    }
  `,
  styles: [`
    :host { display: grid; gap: 8px; }
    .photo-input__list { list-style: none; display: grid; gap: 6px; }
    .photo-input__list li { display: flex; flex-wrap: wrap; gap: 10px; align-items: center; }
  `],
  host: { class: 'edit-form__wide' },
})
export class PhotoInputComponent {
  readonly max = input.required<number>();
  /** Who sees them: "The owner sees them." */
  readonly note = input('');
  readonly photosChange = output<readonly File[]>();
  /** True while photos are being made smaller, when the form must not be sent yet. */
  readonly workingChange = output<boolean>();

  readonly help = computed(() => `JPG or PNG, up to ${this.max()} photos. ${this.note()}`.trim());
  readonly photos = signal<readonly File[]>([]);
  readonly problem = signal('');
  readonly working = signal(false);
  private readonly picker = viewChild.required<ElementRef<HTMLInputElement>>('picker');

  async choose(picker: HTMLInputElement): Promise<void> {
    const files = [...(picker.files ?? [])];
    picker.value = '';   // So that the same file can be chosen again after it was removed.
    if (!files.length || this.working()) return;
    this.problem.set('');
    this.busy(true);
    const added: File[] = [];
    try {
      for (const file of files) {
        if (this.photos().length + added.length >= this.max()) { this.problem.set(`Add at most ${this.max()} photos.`); break; }
        if (!['image/jpeg', 'image/png'].includes(file.type)) { this.problem.set(`“${file.name}” isn't a JPG or PNG photo.`); continue; }
        try {
          const small = await shrinkPhoto(file);
          if (small.size > MAX_BYTES) this.problem.set(`“${file.name}” is larger than 10 MB.`);
          else added.push(small);
        } catch {
          this.problem.set(`“${file.name}” couldn't be read as a photo.`);
        }
      }
    } finally {
      this.change([...this.photos(), ...added]);
      this.busy(false);
    }
  }

  remove(photo: File): void {
    this.problem.set('');
    this.change(this.photos().filter(p => p !== photo));
    this.picker().nativeElement.focus();   // The button that had the focus is gone.
  }

  private change(photos: readonly File[]): void {
    this.photos.set(photos);
    this.photosChange.emit(photos);
  }

  private busy(working: boolean): void {
    this.working.set(working);
    this.workingChange.emit(working);
  }
}
