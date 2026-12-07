import { Component, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { formatDay, formatEuro, formatTime } from '../change-counts/change-count.api';
import { LOTTERY_FIELDS, LotteryStock, LotteryStockApi, LotteryStockList } from './lottery-stock.api';

/**
 * "Losbestand" in the statistics: the daily entries of the stores in reach, newest first. A count that a correction replaced stays visible, muted. Which stores appear
 * is decided by the service (the privilege, and always the stores of the districts a person leads).
 */
@Component({
  selector: 'app-lottery-stock-history',
  imports: [...PAGE_UI],
  template: `
    <wghn-action-messages [state]="action" />

    @if (list(); as l) {
      <section data-testid="lottery-history-section">
        <h2 class="m-0 mb-1 text-xl font-medium">Losbestand</h2>
        <p class="m-0 mb-4 text-on-surface-variant">Die täglichen Erfassungen der Filialen: Lose je Spiel, Terminal-Verkäufe und Kassenbestand Lotto.</p>

        <div class="mb-4 grid gap-3 sm:grid-cols-2">
          <wghn-stat-card label="Filialen" [value]="l.stores.length" valueTestId="stores-total" />
          <wghn-stat-card label="Heute noch nicht erfasst" [value]="missing().length" tone="attention" valueTestId="missing-total" />
        </div>

        @if (missing().length > 0) {
          <p class="m-0 mb-4 text-sm text-on-surface-variant" data-testid="missing-list">
            Heute noch nicht erfasst:
            @for (s of missing(); track s.id; let last = $last) {
              {{ s.number }} {{ s.name }}{{ last ? '' : ',' }}
            }
          </p>
        }

        <div class="mb-4 flex flex-wrap items-end gap-3">
          <mat-form-field class="min-w-64">
            <mat-label>Filiale</mat-label>
            <select matNativeControl data-testid="filter-store" [value]="storeFilter()" (change)="setFilter('store', $event)">
              <option value="">Alle Filialen</option>
              @for (s of l.stores; track s.id) {
                <option [value]="s.id">{{ s.number }} {{ s.name }}</option>
              }
            </select>
          </mat-form-field>
          <mat-form-field>
            <mat-label>Von</mat-label>
            <input matInput type="date" data-testid="filter-from" [value]="from()" (change)="setFilter('from', $event)" />
          </mat-form-field>
          <mat-form-field>
            <mat-label>Bis</mat-label>
            <input matInput type="date" data-testid="filter-to" [value]="to()" (change)="setFilter('to', $event)" />
          </mat-form-field>
        </div>

        @if (l.items.length === 0) {
          <p class="m-0 text-on-surface-variant" data-testid="no-items">Keine Erfassungen im Zeitraum (ohne Angabe die letzten 30 Tage).</p>
        } @else {
          <div class="overflow-x-auto rounded-2xl border border-outline-variant">
            <table class="w-full border-collapse text-sm" data-testid="lottery-table">
              <thead class="bg-surface-container text-left">
                <tr>
                  <th class="px-3 py-2">Datum</th>
                  <th class="px-3 py-2">Filiale</th>
                  <th class="px-3 py-2">Erfasst von</th>
                  @for (f of fields; track f.key) {
                    <th class="px-2 py-2 text-right whitespace-nowrap" [attr.title]="f.hint">{{ f.kind === 'tickets' ? f.label + ' (Lose)' : f.label }}</th>
                  }
                  <th class="px-3 py-2">Stand</th>
                </tr>
              </thead>
              <tbody>
                @for (c of l.items; track c.id) {
                  <tr class="border-t border-outline-variant" [class.opacity-60]="c.superseded" data-testid="lottery-row" [attr.data-superseded]="c.superseded">
                    <td class="px-3 py-2 whitespace-nowrap">{{ formatDay(c.day) }}</td>
                    <td class="px-3 py-2">{{ c.storeNumber }} {{ c.storeName }}</td>
                    <td class="px-3 py-2">{{ c.countedBy ?? '–' }} <small class="text-on-surface-variant">{{ formatTime(c.countedAt) }}</small></td>
                    @for (f of fields; track f.key) {
                      <td class="px-2 py-2 text-right whitespace-nowrap">{{ cell(c, f.key, f.kind) }}</td>
                    }
                    <td class="px-3 py-2">{{ c.superseded ? 'ersetzt durch Korrektur' : '' }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </section>
    }
  `,
})
export class LotteryStockHistoryPage {
  private readonly api = inject(LotteryStockApi);

  protected readonly action = new ActionState();
  protected readonly list = signal<LotteryStockList | null>(null);
  protected readonly storeFilter = signal('');
  protected readonly from = signal('');
  protected readonly to = signal('');

  protected readonly fields = LOTTERY_FIELDS;
  protected readonly formatDay = formatDay;
  protected readonly formatTime = formatTime;
  protected readonly missing = computed(() => (this.list()?.stores ?? []).filter((s) => !s.countedToday));

  constructor() {
    void this.reload();
  }

  private reload(): Promise<boolean> {
    return this.action.run(async () => this.list.set(await this.api.list({ storeId: this.storeFilter(), from: this.from(), to: this.to() })));
  }

  protected setFilter(which: 'store' | 'from' | 'to', event: Event): void {
    const value = (event.target as HTMLInputElement | HTMLSelectElement).value;
    (which === 'store' ? this.storeFilter : which === 'from' ? this.from : this.to).set(value);
    void this.reload();
  }

  protected cell(count: LotteryStock, key: string, kind: 'tickets' | 'amount'): string {
    const value = count.values[key] ?? 0;
    return kind === 'tickets' ? String(value) : formatEuro(value);
  }
}
