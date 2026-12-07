import { Component, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { ChangeCountValues, ClosingChangeCountForm } from '../closing/closing-change-count.form';
import { ChangeCountApi, CountForm, CountRegister, NO_REGISTERS_HINT } from './change-count.api';

/**
 * "Wechselgeld zählen" (Erledigen, for every employee): once a day the people of a store count the rolls per coin value and the other cash of **each register** of the
 * store and enter them (decision 66: the registers are maintained by the Head Office, the key box has no count). The form shows no earlier values, so nobody copies
 * yesterday's count, and it does not say whether a count differs. A second count of a register on the same day is a correction. The stores to choose from come from the
 * service (the own main store, plus the stores of a wider privilege); the screen only guides, the service checks and decides.
 */
@Component({
  selector: 'app-change-counts',
  imports: [...PAGE_UI, ClosingChangeCountForm],
  templateUrl: './change-counts.page.html',
})
export class ChangeCountsPage {
  private readonly api = inject(ChangeCountApi);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly form = signal<CountForm | null>(null);

  protected readonly storeId = signal('');
  protected readonly noRegistersHint = NO_REGISTERS_HINT;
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

  protected async submit(register: CountRegister, values: ChangeCountValues, view: ClosingChangeCountForm): Promise<void> {
    const store = this.chosenStore();
    if (!store) {
      this.action.error.set('Bitte die Filiale wählen.');
      return;
    }
    let correction = false;
    const done = await this.action.run(async () => {
      correction = (await this.api.submit(store.id, register.id, values.rolls, values.otherAmount)).correction;
      this.form.set(await this.api.form());
    });
    if (done) {
      this.action.status.set(
        correction
          ? `Danke, die Korrektur für ${store.number} ${store.name}, ${register.name} ist gespeichert. Sie ersetzt die erste Zählung von heute.`
          : `Danke, die Zählung für ${store.number} ${store.name}, ${register.name} ist gespeichert.`,
      );
      view.clear();
    }
  }
}
