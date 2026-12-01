import { Component, computed, inject, signal } from '@angular/core';
import { AuthService } from '../../core/auth/auth.service';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import {
  ChangeCountApi,
  Count,
  CountForm,
  CountList,
  DENOMINATIONS,
  OTHER_KEY,
  countProblem,
  differenceText,
  formatDay,
  formatEuro,
  formatTime,
  parseAmount,
  parseRolls,
} from './change-count.api';

/**
 * "Wechselgeld-Bestand" (Filialbetrieb): once a day the people of a store count the rolls per coin value and the other cash. The form shows no earlier values, so
 * nobody copies yesterday's count; whoever may read sees the history with the values that differ from the count before (they are marked, and the district leaders
 * and the revision are told by the service). A second count on the same day is a correction. The screen only guides, the service checks and decides.
 */
@Component({
  selector: 'app-change-counts',
  imports: [...PAGE_UI],
  templateUrl: './change-counts.page.html',
})
export class ChangeCountsPage {
  private readonly api = inject(ChangeCountApi);
  private readonly auth = inject(AuthService);

  protected readonly canSubmit = computed(() => this.auth.privileges().has('changecount:submit'));
  /** The history is for those who may read; a district leader may look without the privilege, so whoever cannot count asks the service, too. */
  protected readonly canLook = computed(() => this.auth.privileges().has('changecount:read') || !this.canSubmit());

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly form = signal<CountForm | null>(null);
  protected readonly list = signal<CountList | null>(null);

  // the form
  protected readonly storeId = signal('');
  protected readonly rolls = signal<Record<string, string>>({});
  protected readonly other = signal('');

  // the filter of the history
  protected readonly storeFilter = signal('');
  protected readonly from = signal('');
  protected readonly to = signal('');

  protected readonly denominations = DENOMINATIONS;
  protected readonly otherKey = OTHER_KEY;
  protected readonly formatDay = formatDay;
  protected readonly formatEuro = formatEuro;
  protected readonly formatTime = formatTime;
  protected readonly differenceText = differenceText;

  /** The stores that have not counted today (for the readers). */
  protected readonly missing = computed(() => (this.list()?.stores ?? []).filter((s) => !s.countedToday));
  protected readonly withDifference = computed(() => (this.list()?.items ?? []).filter((c) => c.hasDifference && !c.superseded).length);
  protected readonly chosenStore = computed(() => this.form()?.stores.find((s) => s.id === this.storeId()) ?? null);

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    await this.action.run(async () => {
      if (this.canSubmit()) {
        const form = await this.api.form();
        this.form.set(form);
        if (form.stores.length === 1) {
          this.storeId.set(form.stores[0].id);
        }
      }
      if (this.canLook()) {
        this.list.set(await this.api.list(this.filter()));
      }
    });
  }

  private filter() {
    return { storeId: this.storeFilter(), from: this.from(), to: this.to() };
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
      if (this.canLook()) {
        this.list.set(await this.api.list(this.filter()));
      }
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

  protected setFilter(which: 'store' | 'from' | 'to', event: Event): void {
    const value = (event.target as HTMLInputElement | HTMLSelectElement).value;
    (which === 'store' ? this.storeFilter : which === 'from' ? this.from : this.to).set(value);
    void this.action.run(async () => this.list.set(await this.api.list(this.filter())));
  }

  /** The values of a count in the order of the table, with whether each one differs from the count before. */
  protected cells(count: Count): { key: string; text: string; differs: boolean; hint: string | null }[] {
    const differing = new Map(count.differences.map((d) => [d.key, d]));
    return [
      ...DENOMINATIONS.map((d) => ({ key: d.key, text: String(count.rolls[d.key] ?? 0), differs: differing.has(d.key), hint: differing.has(d.key) ? differenceText(differing.get(d.key)!) : null })),
      { key: OTHER_KEY, text: formatEuro(count.otherAmount), differs: differing.has(OTHER_KEY), hint: differing.has(OTHER_KEY) ? differenceText(differing.get(OTHER_KEY)!) : null },
    ];
  }
}
