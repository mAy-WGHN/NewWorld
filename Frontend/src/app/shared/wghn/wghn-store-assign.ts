import { Component, computed, input, output, signal } from '@angular/core';
import { PAGE_UI } from './material';

export interface AssignableStore {
  storeId: string;
  storeNumber: string;
  name: string;
  /** People whose main store it is (without those who have left). */
  people: number;
}

/** "Ganze Filiale zuweisen" (quiz and trainings): choose a store, the button says how many people get it. */
@Component({
  selector: 'wghn-store-assign',
  imports: [...PAGE_UI],
  template: `
    <div class="flex flex-wrap items-end gap-3">
      <label class="flex flex-col gap-1">
        <span class="text-sm text-on-surface-variant">Ganze Filiale</span>
        <select class="rounded-xl border border-outline-variant bg-surface px-3 py-2" data-testid="store-select" (change)="choose($event)">
          <option value="" [selected]="!selected()">Filiale wählen</option>
          @for (s of stores(); track s.storeId) {
            <option [value]="s.storeId" [selected]="s.storeId === selected()?.storeId">
              {{ s.storeNumber }} {{ s.name }} ({{ s.people }})
            </option>
          }
        </select>
      </label>
      <button mat-stroked-button type="button" data-action="assign-store" [disabled]="disabled() || !selected()?.people" (click)="submit()">
        {{ label() }}
      </button>
    </div>
  `,
})
export class WghnStoreAssign {
  readonly stores = input.required<AssignableStore[]>();
  readonly disabled = input(false);
  readonly assign = output<AssignableStore>();

  private readonly chosen = signal('');
  protected readonly selected = computed(() => this.stores().find((s) => s.storeId === this.chosen()) ?? null);
  protected readonly label = computed(() => {
    const count = this.selected()?.people;
    return count === undefined ? 'Filiale zuweisen' : `An ${count} ${count === 1 ? 'Person' : 'Personen'} zuweisen`;
  });

  protected choose(event: Event): void {
    this.chosen.set((event.target as HTMLSelectElement).value);
  }

  protected submit(): void {
    const store = this.selected();
    if (store) {
      this.assign.emit(store);
    }
  }
}
