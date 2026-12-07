import { Component, computed, inject, signal, viewChild } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { MoneyForm, MoneyCountApi } from './money-count.api';
import { MoneyCountForm } from './money-count.form';

/**
 * "Losbestand erfassen" (Erledigen, for every employee): once a day the people of a store enter the number of euro banknotes (no coins). Like the
 * change money count it shows no earlier values; a second entry on the same day is a correction. The stores to choose from come from the service.
 */
@Component({
  selector: 'app-money-counts',
  imports: [...PAGE_UI, MoneyCountForm],
  template: `
    <p class="m-0 mb-1 text-xs font-semibold uppercase tracking-widest text-on-surface-variant">Erledigen</p>
    <wghn-page-head title="Geldzählung" />
    <p class="m-0 mb-5 text-on-surface-variant">Einmal täglich: zählen, wie viele Scheine je Nennwert in der Filiale sind, und die Anzahl eintragen (zum Beispiel 15 bei fünfzehn 5-€-Scheinen). Münzgeld wird nicht erfasst.</p>

    <wghn-action-messages [state]="action" />

    @if (form(); as f) {
      <section class="mb-8 max-w-3xl" data-testid="money-section">
        @if (f.stores.length === 0) {
          <p class="m-0 text-on-surface-variant" data-testid="no-stores">Für dich ist keine Filiale hinterlegt.</p>
        } @else {
          <ul class="m-0 mb-4 flex list-none flex-wrap gap-2 p-0" data-testid="today">
            @for (s of f.stores; track s.id) {
              <li class="rounded-full px-3 py-1 text-sm" [class.bg-primary-container]="s.countedToday" [class.bg-attention]="!s.countedToday" [attr.data-counted]="s.countedToday">
                {{ s.number }} {{ s.name }}: {{ s.countedToday ? 'heute erfasst' : 'heute noch nicht erfasst' }}
              </li>
            }
          </ul>

          <div class="rounded-2xl border border-outline-variant bg-surface-container-low px-5 py-4">
            <h2 class="m-0 mb-3 text-lg font-medium">Tägliche Geldzählung</h2>
            <mat-form-field class="mb-2 w-full max-w-md">
              <mat-label>Filiale</mat-label>
              <select matNativeControl required data-testid="form-store" [value]="storeId()" (change)="chooseStore($event)">
                <option value="" disabled [selected]="!storeId()">Filiale wählen</option>
                @for (s of f.stores; track s.id) {
                  <option [value]="s.id" [selected]="s.id === storeId()">{{ s.number }} {{ s.name }}</option>
                }
              </select>
            </mat-form-field>
            <app-money-count-form [counted]="chosenStore()?.countedToday ?? false" [busy]="busy()" (submitted)="submit($event)" />
          </div>
        }
      </section>
    }
  `,
})
export class MoneyCountsPage {
  private readonly api = inject(MoneyCountApi);
  private readonly formComponent = viewChild(MoneyCountForm);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly form = signal<MoneyForm | null>(null);
  protected readonly storeId = signal('');
  protected readonly chosenStore = computed(() => this.form()?.stores.find((s) => s.id === this.storeId()) ?? null);

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    await this.action.run(async () => {
      const form = await this.api.form();
      this.form.set(form);
      if (form.stores.length === 1) {
        this.storeId.set(form.stores[0].id);
      }
    });
  }

  protected chooseStore(event: Event): void {
    this.storeId.set((event.target as HTMLSelectElement).value);
  }

  protected async submit(values: Record<string, number>): Promise<void> {
    const store = this.chosenStore();
    if (!store) {
      this.action.error.set('Bitte die Filiale wählen.');
      return;
    }
    let correction = false;
    const done = await this.action.run(async () => {
      correction = (await this.api.submit(store.id, values)).correction;
      this.form.set(await this.api.form());
    });
    if (done) {
      this.action.status.set(
        correction
          ? `Danke, die Korrektur für ${store.number} ${store.name} ist gespeichert. Sie ersetzt die erste Erfassung von heute.`
          : `Danke, die Geldzählung für ${store.number} ${store.name} ist gespeichert.`,
      );
      this.formComponent()?.clear();
      if ((this.form()?.stores.length ?? 0) !== 1) {
        this.storeId.set('');
      }
    }
  }
}
