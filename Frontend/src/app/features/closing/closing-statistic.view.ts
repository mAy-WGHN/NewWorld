import { Component, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { formatDay } from '../change-counts/change-count.api';
import { ClosingApi, ClosingRunStat, ClosingStatistics, openPicture } from './closing.api';

const PRESETS = [
  { days: 7, label: '7 Tage' },
  { days: 30, label: '30 Tage' },
  { days: 90, label: '90 Tage' },
];

/** The text for a store's state today. */
export function todayStateText(state: string): string {
  return { done: 'Abgeschlossen', open: 'Begonnen', none: 'Noch nicht gemacht' }[state] ?? '';
}

/** "93 %" or a dash if nothing was evaluated yet. */
export function percentText(percent: number | null): string {
  return percent === null ? '–' : `${percent} %`;
}

/** What happened to a run: `Abgeschlossen`, or `Begonnen` (not completed). */
export function runStateText(run: Pick<ClosingRunStat, 'completed'>): string {
  return run.completed ? 'Abgeschlossen' : 'Begonnen, nicht abgeschlossen';
}

/**
 * "Ladenschluss" in the statistics: how many stores did the closing today, and for a range (default 30 days) how many did it completely ("richtig"), only began it or let
 * it out, by store (the weakest first) and by day, and the runs with the signature (open the picture). Stores that have to close are those that show at least one
 * module now; there is no history of the assignment. The service decides what is shown (privilege <code>closing:read-statistics</code>, per store).
 */
@Component({
  selector: 'app-closing-statistic',
  imports: [...PAGE_UI],
  template: `
    <h2 class="m-0 mb-1 text-xl font-medium">Ladenschluss</h2>
    <p class="m-0 mb-4 text-on-surface-variant">
      Wie viele Filialen haben den Ladenschluss gemacht? „Richtig“ heißt abgeschlossen: alle Punkte erledigt und, wo es die Unterschrift gibt, unterschrieben.
    </p>

    <wghn-action-messages [state]="action" />

    <div class="mb-4 flex flex-wrap items-end gap-3">
      <div class="flex flex-wrap gap-2" role="group" aria-label="Zeitraum">
        @for (p of presets; track p.days) {
          <button mat-stroked-button type="button" [attr.data-preset]="p.days" [attr.aria-pressed]="days() === p.days" [disabled]="busy()" (click)="usePreset(p.days)">{{ p.label }}</button>
        }
      </div>
      <label class="flex flex-col gap-1 text-sm font-medium">
        Filiale
        <select class="rounded-xl border border-outline-variant bg-surface px-3 py-2" data-testid="store-filter" [disabled]="busy()" (change)="chooseStore($event)">
          <option value="">Alle Filialen</option>
          @for (s of storeOptions(); track s.id) {
            <option [value]="s.id" [selected]="s.id === storeId()">{{ s.number }} {{ s.name }}</option>
          }
        </select>
      </label>
    </div>

    @if (data(); as d) {
      <h3 class="m-0 mb-2 text-lg font-medium">Heute ({{ formatDay(d.today) }})</h3>
      <div class="mb-5 grid gap-3 sm:grid-cols-2 lg:grid-cols-4" data-testid="today">
        <wghn-stat-card label="Filialen mit Ladenschluss" [value]="d.todayStat.expected" valueTestId="today-expected" />
        <wghn-stat-card label="Abgeschlossen" [value]="d.todayStat.completed" tone="ok" valueTestId="today-completed" />
        <wghn-stat-card label="Begonnen" [value]="d.todayStat.started" tone="attention" valueTestId="today-started" />
        <wghn-stat-card label="Noch nicht gemacht" [value]="d.todayStat.notYet" tone="attention" valueTestId="today-not-yet" />
      </div>

      <h3 class="m-0 mb-2 text-lg font-medium">Zeitraum {{ formatDay(d.from) }} bis {{ formatDay(d.to) }}</h3>
      <div class="mb-2 grid gap-3 sm:grid-cols-2 lg:grid-cols-4" data-testid="range">
        <wghn-stat-card label="Richtig gemacht" [value]="percent(d.range.completedPercent)" tone="ok" valueTestId="range-percent" />
        <wghn-stat-card label="Abgeschlossen (Filialtage)" [value]="d.range.completed" tone="ok" valueTestId="range-completed" />
        <wghn-stat-card label="Begonnen, nicht abgeschlossen" [value]="d.range.started" tone="attention" valueTestId="range-started" />
        <wghn-stat-card label="Ausgelassen" [value]="d.range.missed" tone="attention" valueTestId="range-missed" />
      </div>
      <p class="m-0 mb-5 text-sm text-on-surface-variant">
        Gezählt wird je Filiale und Tag. Welche Filialen den Ladenschluss machen müssen, richtet sich nach den Modulen, die jetzt zugeordnet sind (für früher gibt es keinen Verlauf der Zuordnung).
      </p>

      <h3 class="m-0 mb-2 text-lg font-medium">Je Filiale</h3>
      @if (d.stores.length === 0) {
        <p class="m-0 mb-5 text-on-surface-variant" data-testid="no-stores">Keine Filiale hat Module für den Ladenschluss.</p>
      } @else {
        <div class="mb-5 overflow-x-auto">
          <table class="w-full border-collapse text-left" data-testid="store-table">
            <thead>
              <tr class="border-b border-outline-variant text-sm text-on-surface-variant">
                <th class="py-2 pr-3">Filiale</th>
                <th class="py-2 pr-3">Richtig</th>
                <th class="py-2 pr-3">Abgeschlossen</th>
                <th class="py-2 pr-3">Begonnen</th>
                <th class="py-2 pr-3">Ausgelassen</th>
                <th class="py-2">Heute</th>
              </tr>
            </thead>
            <tbody>
              @for (s of d.stores; track s.storeId) {
                <tr class="border-b border-outline-variant" data-testid="store-row" [attr.data-state]="s.todayState">
                  <td class="py-2 pr-3">{{ s.number }} {{ s.name }}</td>
                  <td class="py-2 pr-3 font-semibold" [class.text-error]="s.completedPercent !== null && s.completedPercent < 50">{{ percent(s.completedPercent) }}</td>
                  <td class="py-2 pr-3">{{ s.completed }} von {{ s.evaluated }}</td>
                  <td class="py-2 pr-3">{{ s.started }}</td>
                  <td class="py-2 pr-3" [class.text-error]="s.missed > 0">{{ s.missed }}</td>
                  <td class="py-2" data-testid="store-today">{{ todayState(s.todayState) }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }

      <h3 class="m-0 mb-2 text-lg font-medium">Je Tag</h3>
      <div class="mb-5 overflow-x-auto">
        <table class="w-full border-collapse text-left" data-testid="day-table">
          <thead>
            <tr class="border-b border-outline-variant text-sm text-on-surface-variant">
              <th class="py-2 pr-3">Tag</th>
              <th class="py-2 pr-3">Filialen</th>
              <th class="py-2 pr-3">Abgeschlossen</th>
              <th class="py-2 pr-3">Begonnen</th>
              <th class="py-2">Ausgelassen / noch offen</th>
            </tr>
          </thead>
          <tbody>
            @for (day of d.days; track day.day) {
              <tr class="border-b border-outline-variant" data-testid="day-row">
                <td class="py-2 pr-3">{{ formatDay(day.day) }}</td>
                <td class="py-2 pr-3">{{ day.expected }}</td>
                <td class="py-2 pr-3">{{ day.completed }}</td>
                <td class="py-2 pr-3">{{ day.started }}</td>
                <td class="py-2" [class.text-error]="day.missed > 0">{{ day.missed + day.notYet }}{{ day.notYet > 0 ? ' (heute noch offen)' : '' }}</td>
              </tr>
            }
          </tbody>
        </table>
      </div>

      <h3 class="m-0 mb-2 text-lg font-medium">Abgeschlossene und begonnene Ladenschlüsse</h3>
      @if (d.runs.length === 0) {
        <p class="m-0 text-on-surface-variant" data-testid="no-runs">In diesem Zeitraum gab es keinen Ladenschluss.</p>
      } @else {
        <div class="flex flex-col gap-2" role="list">
          @for (r of d.runs; track r.id) {
            <wghn-row-card data-testid="run" [attr.data-completed]="r.completed" [attention]="!r.completed">
              <div class="flex flex-wrap items-center justify-between gap-3">
                <div class="min-w-0">
                  <strong>{{ r.number }} {{ r.name }}</strong> <small class="text-on-surface-variant">{{ formatDay(r.day) }}</small>
                  <small class="block text-on-surface-variant">
                    {{ runState(r) }}{{ r.completedBy ? ' von ' + r.completedBy : '' }}
                    @if (r.needsSignature) {
                      ·
                      @if (r.signedAt) {
                        <span data-testid="signed">unterschrieben von {{ r.signedBy ?? 'unbekannt' }}</span>
                      } @else {
                        <span data-testid="not-signed">nicht unterschrieben</span>
                      }
                    }
                  </small>
                </div>
                @if (r.signedAt) {
                  <button mat-stroked-button type="button" data-action="view-signature" [disabled]="busy()" (click)="viewSignature(r)">Unterschrift ansehen</button>
                }
              </div>
            </wghn-row-card>
          }
        </div>
      }
    } @else if (busy()) {
      <wghn-loading />
    }
  `,
})
export class ClosingStatisticView {
  private readonly api = inject(ClosingApi);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly presets = PRESETS;
  protected readonly days = signal(30);
  protected readonly storeId = signal('');
  protected readonly data = signal<ClosingStatistics | null>(null);
  /** The stores to choose from: all stores that appear in the list, kept while a single store is shown. */
  private readonly known = signal<{ id: string; number: string; name: string }[]>([]);
  protected readonly storeOptions = computed(() => this.known());

  protected readonly formatDay = formatDay;
  protected readonly percent = percentText;
  protected readonly todayState = todayStateText;
  protected readonly runState = runStateText;

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    const to = new Date();
    const from = new Date(to.getTime() - (this.days() - 1) * 86_400_000);
    const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
    await this.action.run(async () => {
      const result = await this.api.statistics(iso(from), undefined, this.storeId() || undefined); // the service counts up to its own today
      this.data.set(result);
      if (!this.storeId()) {
        this.known.set(result.stores.map((s) => ({ id: s.storeId, number: s.number, name: s.name })).sort((a, b) => a.number.localeCompare(b.number)));
      }
    });
  }

  protected usePreset(days: number): void {
    this.days.set(days);
    void this.load();
  }

  protected chooseStore(event: Event): void {
    this.storeId.set((event.target as HTMLSelectElement).value);
    void this.load();
  }

  protected async viewSignature(run: ClosingRunStat): Promise<void> {
    await this.action.run(async () => openPicture(await this.api.signature(run.id)));
  }
}
