import { Component, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { ChangeCountApi, CountForm, DENOMINATIONS, OTHER_KEY, countProblem, parseAmount, parseRolls } from './change-count.api';

/**
 * "Wechselgeld zählen" (Erledigen, for every employee): once a day the people of a store count the rolls per coin value and the other cash and enter them. The form
 * shows no earlier values, so nobody copies yesterday's count, and it does not say whether a count differs. A second count on the same day is a correction. The
 * stores to choose from come from the service (the own main store, plus the stores of a wider privilege); the screen only guides, the service checks and decides.
 */
@Component({
  selector: 'app-change-counts',
  imports: [...PAGE_UI],
  templateUrl: './change-counts.page.html',
})
export class ChangeCountsPage {
  private readonly api = inject(ChangeCountApi);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly form = signal<CountForm | null>(null);

  protected readonly storeId = signal('');
  protected readonly rolls = signal<Record<string, string>>({});
  protected readonly other = signal('');

  protected readonly denominations = DENOMINATIONS;
  protected readonly otherKey = OTHER_KEY;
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

  protected setRolls(key: string, event: Event): void {
    this.rolls.update((r) => ({ ...r, [key]: (event.target as HTMLInputElement).value }));
  }

  protected setOther(event: Event): void {
    this.other.set((event.target as HTMLInputElement).value);
  }

  protected async submit(): Promise<void> {
    const problem = countProblem(this.storeId(), this.rolls(), this.other());
    if (problem) {
      this.action.error.set(problem);
      return;
    }
    const numbers = Object.fromEntries(DENOMINATIONS.map((d) => [d.key, parseRolls(this.rolls()[d.key])!]));
    let correction = false;
    const store = this.chosenStore();
    const done = await this.action.run(async () => {
      correction = (await this.api.submit(this.storeId(), numbers, parseAmount(this.other())!)).correction;
      this.form.set(await this.api.form());
    });
    if (done) {
      this.action.status.set(
        correction
          ? `Danke, die Korrektur für ${store?.number} ${store?.name} ist gespeichert. Sie ersetzt die erste Zählung von heute.`
          : `Danke, die Zählung für ${store?.number} ${store?.name} ist gespeichert.`,
      );
      this.rolls.set({});
      this.other.set('');
      if ((this.form()?.stores.length ?? 0) !== 1) {
        this.storeId.set('');
      }
    }
  }
}
