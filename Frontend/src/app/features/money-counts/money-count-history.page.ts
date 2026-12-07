import { Component, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { LEGACY_REGISTER, formatDay, formatEuro, formatTime, openRegisterNames } from '../change-counts/change-count.api';
import { MONEY_FIELDS, MoneyCount, MoneyCountApi, MoneyCountList } from './money-count.api';

/**
 * "Geldzählung" in the statistics: the daily entries of the stores in reach, newest first. A count that a correction replaced stays visible, muted. Which stores appear
 * is decided by the service (the privilege, and always the stores of the districts a person leads).
 */
@Component({
  selector: 'app-money-count-history',
  imports: [...PAGE_UI],
  template: `
    <wghn-action-messages [state]="action" />

    @if (list(); as l) {
      <section data-testid="money-history-section">
        <h2 class="m-0 mb-1 text-xl font-medium">Geldzählung</h2>
        <p class="m-0 mb-4 text-on-surface-variant">Die täglichen Zählungen je Kasse der Filialen: Anzahl der Scheine je Nennwert und die Summe.</p>

        <div class="mb-4 grid gap-3 sm:grid-cols-2">
          <wghn-stat-card label="Filialen" [value]="l.stores.length" valueTestId="stores-total" />
          <wghn-stat-card label="Heute noch nicht erfasst" [value]="missing().length" tone="attention" valueTestId="missing-total" />
        </div>

        @if (missing().length > 0) {
          <p class="m-0 mb-4 text-sm text-on-surface-variant" data-testid="missing-list">
            Heute noch nicht erfasst:
            @for (s of missing(); track s.id; let last = $last) {
              {{ s.number }} {{ s.name }}@if (openRegisters(s.registers); as open) { ({{ open }})}{{ last ? '' : ',' }}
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
          <mat-form-field class="min-w-48">
            <mat-label>Kasse</mat-label>
            <select matNativeControl data-testid="filter-register" [value]="registerFilter()" [disabled]="registerOptions().length === 0" (change)="setRegister($event)">
              <option value="">Alle Kassen</option>
              @for (r of registerOptions(); track r.id) {
                <option [value]="r.id">{{ r.name }}</option>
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

        @if (items().length === 0) {
          <p class="m-0 text-on-surface-variant" data-testid="no-items">Keine Erfassungen im Zeitraum (ohne Angabe die letzten 30 Tage).</p>
        } @else {
          <div class="overflow-x-auto rounded-2xl border border-outline-variant">
            <table class="w-full border-collapse text-sm" data-testid="money-table">
              <thead class="bg-surface-container text-left">
                <tr>
                  <th class="px-3 py-2">Datum</th>
                  <th class="px-3 py-2">Filiale</th>
                  <th class="px-3 py-2">Kasse</th>
                  <th class="px-3 py-2">Erfasst von</th>
                  @for (f of fields; track f.key) {
                    <th class="px-2 py-2 text-right whitespace-nowrap" [attr.title]="f.hint">{{ f.label }}</th>
                  }
                  <th class="px-2 py-2 text-right whitespace-nowrap">Summe</th>
                  <th class="px-3 py-2">Stand</th>
                </tr>
              </thead>
              <tbody>
                @for (c of items(); track c.id) {
                  <tr class="border-t border-outline-variant" [class.opacity-60]="c.superseded" data-testid="money-row" [attr.data-superseded]="c.superseded">
                    <td class="px-3 py-2 whitespace-nowrap">{{ formatDay(c.day) }}</td>
                    <td class="px-3 py-2">{{ c.storeNumber }} {{ c.storeName }}</td>
                    <td class="px-3 py-2" data-testid="money-register">{{ c.registerName ?? legacyRegister }}</td>
                    <td class="px-3 py-2">{{ c.countedBy ?? '–' }} <small class="text-on-surface-variant">{{ formatTime(c.countedAt) }}</small></td>
                    @for (f of fields; track f.key) {
                      <td class="px-2 py-2 text-right whitespace-nowrap">{{ c.values[f.key] ?? 0 }}</td>
                    }
                    <td class="px-2 py-2 text-right font-medium whitespace-nowrap" data-testid="money-total">{{ formatEuro(c.total) }}</td>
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
export class MoneyCountHistoryPage {
  private readonly api = inject(MoneyCountApi);

  protected readonly action = new ActionState();
  protected readonly list = signal<MoneyCountList | null>(null);
  protected readonly storeFilter = signal('');
  protected readonly registerFilter = signal('');
  protected readonly from = signal('');
  protected readonly to = signal('');

  protected readonly fields = MONEY_FIELDS;
  protected readonly formatDay = formatDay;
  protected readonly formatTime = formatTime;
  protected readonly legacyRegister = LEGACY_REGISTER;
  protected readonly openRegisters = openRegisterNames;
  protected readonly registerOptions = computed(() => this.list()?.stores.find((s) => s.id === this.storeFilter())?.registers ?? []);
  protected readonly items = computed(() => (this.list()?.items ?? []).filter((c) => !this.registerFilter() || c.registerId === this.registerFilter()));
  protected readonly formatEuro = formatEuro;
  protected readonly missing = computed(() => (this.list()?.stores ?? []).filter((s) => !s.countedToday));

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
}
