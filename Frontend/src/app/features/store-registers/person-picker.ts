import { Component, inject, input, output, signal } from '@angular/core';
import { PAGE_UI } from '../../shared/wghn/material';
import { StoreKeyApi, StoreKeyPersonHit, searchProblem } from './store-key.api';

/**
 * Finds a colleague by name for the digital keys (who gets the key, who holds it): type at least two characters of the name or the personnel number, press "Suchen" or Enter, choose one. The
 * service shows only people who have not left (and, when handing over, not oneself). The choice is reported, the page decides what to do with it.
 */
@Component({
  selector: 'app-key-person-picker',
  imports: [...PAGE_UI],
  template: `
    <div class="flex flex-wrap items-end gap-2">
      <mat-form-field class="min-w-56">
        <mat-label>{{ label() }}</mat-label>
        <input matInput data-testid="person-search" [value]="text()" (input)="setText($event)" (keydown.enter)="$event.preventDefault(); search()" />
      </mat-form-field>
      <button mat-stroked-button type="button" class="mb-5" data-action="person-search" [disabled]="busy()" (click)="search()">Suchen</button>
    </div>
    @if (problem()) {
      <p class="m-0 mb-2 text-sm text-error" role="alert" data-testid="person-problem">{{ problem() }}</p>
    }
    @if (hits().length > 0) {
      <ul class="m-0 mb-2 flex list-none flex-wrap gap-2 p-0" data-testid="person-hits">
        @for (h of hits(); track h.id) {
          <li><button mat-stroked-button type="button" data-testid="person-hit" (click)="pick(h)">{{ h.name }}@if (h.personnelNumber) { ({{ h.personnelNumber }}) }</button></li>
        }
      </ul>
    } @else if (searched()) {
      <p class="m-0 mb-2 text-sm text-on-surface-variant" data-testid="person-none">Niemand gefunden.</p>
    }
  `,
})
export class KeyPersonPicker {
  private readonly api = inject(StoreKeyApi);

  readonly label = input('Person suchen');
  /** The administration may assign a key to itself; a handover never goes to oneself. */
  readonly includeMe = input(false);
  readonly picked = output<StoreKeyPersonHit>();

  protected readonly text = signal('');
  protected readonly hits = signal<StoreKeyPersonHit[]>([]);
  protected readonly searched = signal(false);
  protected readonly problem = signal<string | null>(null);
  protected readonly busy = signal(false);

  protected setText(event: Event): void {
    this.text.set((event.target as HTMLInputElement).value);
  }

  protected async search(): Promise<void> {
    const problem = searchProblem(this.text());
    this.problem.set(problem);
    if (problem) {
      return;
    }
    this.busy.set(true);
    try {
      this.hits.set(await this.api.people(this.text().trim(), this.includeMe()));
      this.searched.set(true);
    } catch {
      this.problem.set('Die Suche hat gerade nicht geklappt. Bitte noch einmal versuchen.');
    } finally {
      this.busy.set(false);
    }
  }

  protected pick(hit: StoreKeyPersonHit): void {
    this.picked.emit(hit);
    this.hits.set([]);
    this.searched.set(false);
    this.text.set('');
  }
}
