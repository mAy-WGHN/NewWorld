import { Component, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { CashRegisterApi } from './cash-register.api';
import { CashRegisterStatistics, CashRegisterStoreStatistic, daysSince, formatDateTime, sealedRate } from './cash-register-models';

/**
 * "Kassenregister" in the statistics: how many registers are sealed, per store the registers without a seal and since when, and how often seals were set and lifted per month.
 * Only looking, the registers are recorded in the Kassenregister itself. The service decides which stores appear (privilege <code>cashregister:read-statistics</code>).
 */
@Component({
  selector: 'app-cash-register-statistic',
  imports: [...PAGE_UI],
  template: `
    <h2 class="m-0 mb-1 text-xl font-medium">Kassenregister</h2>
    <p class="m-0 mb-4 text-on-surface-variant">Wie viele Kassen sind versiegelt, und wo fehlt ein Siegel schon länger?</p>

    <wghn-action-messages [state]="action" />

    @if (data(); as d) {
      <div class="mb-5 grid gap-3 sm:grid-cols-2 lg:grid-cols-5" data-testid="summary">
        <wghn-stat-card label="Filialen" [value]="d.summary.stores" valueTestId="stores" />
        <wghn-stat-card label="Kassen" [value]="d.summary.registers" valueTestId="registers" />
        <wghn-stat-card label="Versiegelt" [value]="d.summary.sealed" tone="ok" valueTestId="sealed" />
        <wghn-stat-card label="Nicht versiegelt" [value]="d.summary.notSealed" tone="attention" valueTestId="not-sealed" />
        <wghn-stat-card label="Versiegelt in %" [value]="rate(d) + ' %'" valueTestId="rate" />
      </div>

      <h3 class="m-0 mb-2 text-lg font-medium">Filialen</h3>
      @if (d.stores.length === 0) {
        <p class="m-0 mb-6 text-on-surface-variant" data-testid="no-stores">Keine Kassen in deinen Filialen.</p>
      } @else {
        <div class="mb-6 overflow-x-auto rounded-2xl border border-outline-variant">
          <table class="w-full border-collapse text-sm" data-testid="store-table">
            <thead class="bg-surface-container text-left">
              <tr>
                <th class="px-3 py-2">Filiale</th>
                <th class="px-3 py-2 text-right">Kassen</th>
                <th class="px-3 py-2 text-right">Versiegelt</th>
                <th class="px-3 py-2 text-right">Nicht versiegelt</th>
                <th class="px-3 py-2">Ohne Siegel seit</th>
              </tr>
            </thead>
            <tbody>
              @for (s of sortedStores(d); track s.storeId) {
                <tr class="border-t border-outline-variant" [class.bg-error-container]="s.notSealed > 0" data-testid="store-row" [attr.data-not-sealed]="s.notSealed">
                  <td class="px-3 py-2 font-medium">{{ s.storeNumber }} {{ s.storeName }}</td>
                  <td class="px-3 py-2 text-right">{{ s.registers }}</td>
                  <td class="px-3 py-2 text-right">{{ s.sealed }}</td>
                  <td class="px-3 py-2 text-right" [class.font-bold]="s.notSealed > 0">{{ s.notSealed }}</td>
                  <td class="px-3 py-2" data-testid="row-since">{{ since(s) }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }

      <h3 class="m-0 mb-2 text-lg font-medium">Siegel pro Monat</h3>
      <div class="overflow-x-auto rounded-2xl border border-outline-variant">
        <table class="w-full border-collapse text-sm" data-testid="month-table">
          <thead class="bg-surface-container text-left">
            <tr>
              <th class="px-3 py-2">Monat</th>
              <th class="px-3 py-2 text-right">Siegel angebracht</th>
              <th class="px-3 py-2 text-right">Siegel aufgehoben</th>
            </tr>
          </thead>
          <tbody>
            @for (m of d.months; track m.month) {
              <tr class="border-t border-outline-variant" data-testid="month-row">
                <td class="px-3 py-2">{{ m.month }}</td>
                <td class="px-3 py-2 text-right">{{ m.sealed }}</td>
                <td class="px-3 py-2 text-right">{{ m.unsealed }}</td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    }
  `,
})
export class CashRegisterStatisticView {
  private readonly api = inject(CashRegisterApi);

  protected readonly action = new ActionState();
  protected readonly data = signal<CashRegisterStatistics | null>(null);

  constructor() {
    void this.action.run(async () => this.data.set(await this.api.statistics()));
  }

  protected rate(d: CashRegisterStatistics): number {
    return sealedRate(d.summary.sealed, d.summary.registers);
  }

  /** The stores with missing seals first (the longest without a seal at the top), then by store number. */
  protected sortedStores(d: CashRegisterStatistics): CashRegisterStoreStatistic[] {
    return [...d.stores].sort((a, b) => Number(b.notSealed > 0) - Number(a.notSealed > 0) || (a.notSealedSince ?? '￿').localeCompare(b.notSealedSince ?? '￿') || a.storeNumber.localeCompare(b.storeNumber));
  }

  protected since(s: CashRegisterStoreStatistic): string {
    const days = daysSince(s.notSealedSince, new Date());
    return days === null ? '' : `${formatDateTime(s.notSealedSince!)} (${days === 0 ? 'heute' : days === 1 ? 'seit 1 Tag' : `seit ${days} Tagen`})`;
  }
}
