import { Component, ElementRef, OnChanges, inject, input, signal, viewChild } from '@angular/core';
import { LibraryService, WordGroup } from '../../core/services/library.service';
import { errorMessage } from './library-format';

/** 033 US4: groups of words that mean the same thing here, so searching one finds the others. */
@Component({
  selector: 'app-word-groups',
  standalone: true,
  template: `
    <section class="card" aria-labelledby="wg-title">
      <h2 class="section-title" id="wg-title">Words that mean the same thing</h2>
      <p class="muted">If your documents say “natatorium” and people search “pool”, put both in a group. Searching either finds both.</p>
      @if (groups().length) {
        <ul class="wg__list">
          @for (g of groups(); track g.id) {
            <li>
              @for (t of g.terms; track t) { <span class="pill">{{ t }}</span> }
              <button type="button" class="btn btn--ghost wg__btn" [attr.aria-label]="'Remove the group ' + g.terms.join(', ')"
                      [disabled]="busy()" (click)="remove(g)">Remove</button>
            </li>
          }
        </ul>
      }
      <form class="wg__form" (submit)="$event.preventDefault(); add(box.value)">
        <div class="wg__field">
          <label class="field-label" for="wg-terms">New group</label>
          <input #box id="wg-terms" class="field" autocomplete="off" placeholder="pool, natatorium" aria-describedby="wg-help wg-error"
                 [attr.aria-invalid]="error() ? 'true' : null">
          <p class="field-help" id="wg-help">Separate words or short phrases with commas.</p>
          <p id="wg-error" role="alert" [class.field-error]="error()">{{ error() }}</p>
        </div>
        <button type="submit" class="btn" [disabled]="busy()">Add group</button>
      </form>
    </section>
  `,
  styles: [`
    .wg__list { list-style: none; margin: 10px 0; display: flex; flex-direction: column; gap: 6px; }
    .wg__list li { display: flex; flex-wrap: wrap; gap: 6px; align-items: center; }
    .wg__btn { padding: 3px 10px; font-size: 11px; }
    .wg__form { display: flex; flex-wrap: wrap; gap: 8px; align-items: flex-start; margin-top: 10px; }
    .wg__form .btn { margin-top: 18px; }
    .wg__field { flex: 1 1 240px; max-width: 440px; }
  `],
})
export class WordGroupsComponent implements OnChanges {
  private library = inject(LibraryService);
  readonly communityId = input.required<string>();
  readonly groups = signal<WordGroup[]>([]);
  readonly busy = signal(false);
  readonly error = signal('');
  private readonly box = viewChild.required<ElementRef<HTMLInputElement>>('box');

  ngOnChanges(): void {
    void this.load();
  }

  async load(): Promise<void> {
    try {
      this.groups.set((await this.library.wordGroups(this.communityId())).items);
    } catch (e) {
      this.error.set(errorMessage(e, "Couldn't load the word groups."));
    }
  }

  add(text: string): Promise<void> {
    const terms = text.split(',').map(t => t.trim()).filter(Boolean);
    return this.run(async () => {
      const group = await this.library.addWordGroup(this.communityId(), terms);
      this.groups.update(list => [...list, group]);
      this.box().nativeElement.value = '';
    }, "Couldn't save the group. Try again.");
  }

  remove(group: WordGroup): Promise<void> {
    return this.run(async () => {
      await this.library.removeWordGroup(this.communityId(), group.id);
      this.groups.update(list => list.filter(g => g.id !== group.id));
      this.box().nativeElement.focus();
    }, "Couldn't remove the group. Try again.");
  }

  private async run(action: () => Promise<void>, fallback: string): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      await action();
    } catch (e) {
      this.error.set(errorMessage(e, fallback));
    } finally {
      this.busy.set(false);
    }
  }
}
