import { Component, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { ChangeCountApi, Count, CountList, DENOMINATIONS, LEGACY_REGISTER, OTHER_KEY, differenceText, openRegisterNames, formatDay, formatEuro, formatTime } from './change-count.api';

/**
 * "Wechselgeld-Verlauf" (Filialbetrieb): the daily counts of the change money of the stores in reach, newest first, with the values that differ from the last count
 * of an earlier day marked (the district leaders and the revision are told by the service). A count that a correction replaced stays visible, muted. Which stores
 * appear is decided by the service (the privilege, and always the stores of the districts a person leads); the screen only shows what it gets.
 */
@Component({
  selector: 'app-change-count-history',
  imports: [...PAGE_UI],
  templateUrl: './change-count-history.page.html',
})
export class ChangeCountHistoryPage {
  private readonly api = inject(ChangeCountApi);

  protected readonly action = new ActionState();
  protected readonly list = signal<CountList | null>(null);

  // the filter
  protected readonly storeFilter = signal('');
  protected readonly registerFilter = signal('');
  protected readonly from = signal('');
  protected readonly to = signal('');

  protected readonly denominations = DENOMINATIONS;
  protected readonly formatDay = formatDay;
  protected readonly formatTime = formatTime;
  protected readonly legacyRegister = LEGACY_REGISTER;
  protected readonly openRegisters = openRegisterNames;

  /** The registers of the chosen store (all stores: none to choose from, the filter needs a store). */
  protected readonly registerOptions = computed(() => this.list()?.stores.find((s) => s.id === this.storeFilter())?.registers ?? []);
  /** The counts, narrowed to the chosen register (the service lists by store). */
  protected readonly items = computed(() => (this.list()?.items ?? []).filter((c) => !this.registerFilter() || c.registerId === this.registerFilter()));

  /** The stores that have not counted today. */
  protected readonly missing = computed(() => (this.list()?.stores ?? []).filter((s) => !s.countedToday));
  protected readonly withDifference = computed(() => this.items().filter((c) => c.hasDifference && !c.superseded).length);

  constructor() {
    void this.reload();
  }

  private reload(): Promise<boolean> {
    return this.action.run(async () => this.list.set(await this.api.list({ storeId: this.storeFilter(), from: this.from(), to: this.to() })));
  }

  protected setRegister(event: Event): void {
    this.registerFilter.set((event.target as HTMLSelectElement).value);
  }

  protected setFilter(which: 'store' | 'from' | 'to', event: Event): void {
    const value = (event.target as HTMLInputElement | HTMLSelectElement).value;
    if (which === 'store') {
      this.registerFilter.set('');
    }
    (which === 'store' ? this.storeFilter : which === 'from' ? this.from : this.to).set(value);
    void this.reload();
  }

  /** The values of a count in the order of the table, with whether each one differs from the count before. */
  protected cells(count: Count): { key: string; text: string; differs: boolean; hint: string | null }[] {
    const differing = new Map(count.differences.map((d) => [d.key, d]));
    const cell = (key: string, text: string) => ({ key, text, differs: differing.has(key), hint: differing.has(key) ? differenceText(differing.get(key)!) : null });
    return [...DENOMINATIONS.map((d) => cell(d.key, String(count.rolls[d.key] ?? 0))), cell(OTHER_KEY, formatEuro(count.otherAmount))];
  }
}
