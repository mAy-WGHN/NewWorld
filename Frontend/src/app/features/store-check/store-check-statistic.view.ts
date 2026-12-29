import { Component, TemplateRef, inject, signal } from '@angular/core';
import { MatDialog, MatDialogModule } from '@angular/material/dialog';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { Statistics, StoreCheckApi, StoreStatistic, formatDate } from './store-check.api';

/**
 * "Filialcheck" in the statistics: visits and fulfilment (fulfilled among the rated points that apply) per store, section and month, and the points that are most often
 * not fulfilled. Figures of completed checks only; the service decides which stores appear (privilege <code>storecheck:read-statistics</code>).
 */
@Component({
  selector: 'app-store-check-statistic',
  imports: [...PAGE_UI, MatDialogModule],
  template: `
    <h2 class="m-0 mb-1 text-xl font-medium">Filialcheck</h2>
    <p class="m-0 mb-4 text-on-surface-variant">
      Wie oft wurden die Filialen besucht, und wo hakt es? Erfüllung = erfüllte unter den bewerteten Prüfpunkten, ohne „Nicht relevant“.
    </p>

    <form class="mb-4 flex flex-wrap items-end gap-3" (submit)="$event.preventDefault(); load()">
      <label class="block font-medium">
        Von
        <input class="mt-1 block rounded-xl border border-outline-variant bg-surface px-3 py-2" type="date" data-testid="from" [value]="from()" (input)="from.set(value($event))" />
      </label>
      <label class="block font-medium">
        Bis
        <input class="mt-1 block rounded-xl border border-outline-variant bg-surface px-3 py-2" type="date" data-testid="to" [value]="to()" (input)="to.set(value($event))" />
      </label>
      <button mat-stroked-button type="submit" data-testid="apply" [disabled]="action.busy()">Anzeigen</button>
    </form>

    <wghn-action-messages [state]="action" />

    <ng-template #badDialog>
      @if (data(); as d) {
        <div data-testid="bad-dialog">
          <h2 mat-dialog-title>Handlungsbedarf ({{ d.bad }})</h2>
          <mat-dialog-content>
            <p class="m-0 mb-4 text-on-surface-variant">{{ date(d.from) }} bis {{ date(d.to) }}, je Filiale und Besuch.</p>
            @for (s of badStores(d); track s.storeId) {
              <section class="mb-4 overflow-hidden rounded-2xl border border-outline-variant" data-testid="bad-store">
                <h3 class="m-0 flex justify-between gap-3 bg-surface-container px-4 py-2 text-base font-semibold">
                  <span>{{ s.number }} {{ s.name }}</span>
                  <span class="rounded-full bg-error-container px-2 text-sm">{{ s.bad }}</span>
                </h3>
                @for (v of visits(s); track v.date) {
                  <div class="border-t border-outline-variant px-4 py-2">
                    <p class="m-0 text-sm font-medium text-on-surface-variant">Besuch am {{ date(v.date) }}</p>
                    <ul class="m-0 list-none p-0">
                      @for (f of v.findings; track $index) {
                        <li class="py-1" data-testid="bad-point">
                          {{ f.text }}
                          <small class="block text-on-surface-variant">{{ f.section }}</small>
                        </li>
                      }
                    </ul>
                  </div>
                }
              </section>
            }
          </mat-dialog-content>
          <mat-dialog-actions align="end">
            <button mat-stroked-button type="button" mat-dialog-close>Schließen</button>
          </mat-dialog-actions>
        </div>
      }
    </ng-template>

    @if (data(); as d) {
      <div class="mb-5 grid gap-3 sm:grid-cols-2 lg:grid-cols-5" data-testid="summary">
        <wghn-stat-card label="Filialchecks" [value]="d.checks" valueTestId="checks" />
        <wghn-stat-card label="Besuchte Filialen" [value]="d.visitedStores + ' von ' + d.stores.length" valueTestId="visited" />
        <wghn-stat-card label="Erfüllung" [value]="percent(d.percent)" tone="ok" valueTestId="percent" />
        <wghn-stat-card label="Verbesserungsbedarf" [value]="d.warn" valueTestId="warn" />
        <button
          type="button"
          class="group flex cursor-pointer flex-col overflow-hidden rounded-2xl border-2 border-primary bg-surface-container-low p-0 text-left shadow-sm transition hover:-translate-y-0.5 hover:shadow-lg disabled:cursor-default disabled:border-transparent disabled:shadow-none disabled:hover:translate-y-0"
          data-testid="open-bad"
          aria-haspopup="dialog"
          [disabled]="d.bad === 0"
          (click)="openBad(badDialog)"
        >
          <wghn-stat-card class="block w-full flex-1 border-0" label="Handlungsbedarf" [value]="d.bad" tone="attention" valueTestId="bad" />
          @if (d.bad > 0) {
            <span class="flex w-full items-center justify-between gap-2 bg-primary px-5 py-2 text-sm font-semibold text-on-primary">
              Details ansehen
              <mat-icon class="transition group-hover:translate-x-1" aria-hidden="true">arrow_forward</mat-icon>
            </span>
          }
        </button>
      </div>

      <h3 class="m-0 mb-2 text-lg font-medium">Filialen</h3>
      @if (d.stores.length === 0) {
        <p class="m-0 mb-6 text-on-surface-variant" data-testid="no-stores">Keine Filialen in deiner Reichweite.</p>
      } @else {
        <div class="mb-6 overflow-x-auto rounded-2xl border border-outline-variant">
          <table class="w-full border-collapse text-sm" data-testid="store-table">
            <thead class="bg-surface-container text-left">
              <tr>
                <th class="px-3 py-2">Filiale</th>
                <th class="px-3 py-2 text-right">Checks</th>
                <th class="px-3 py-2">Letzter Besuch</th>
                <th class="px-3 py-2 text-right">Erfüllung zuletzt</th>
                <th class="px-3 py-2 text-right">Erfüllung im Zeitraum</th>
                <th class="px-3 py-2 text-right">Handlungsbedarf</th>
              </tr>
            </thead>
            <tbody>
              @for (s of sortedStores(d); track s.storeId) {
                <tr class="border-t border-outline-variant" [class.bg-error-container]="s.checks === 0" data-testid="store-row">
                  <td class="px-3 py-2 font-medium">{{ s.number }} {{ s.name }}</td>
                  <td class="px-3 py-2 text-right">{{ s.checks }}</td>
                  <td class="px-3 py-2">{{ s.lastVisit ? date(s.lastVisit) : 'nicht besucht' }}</td>
                  <td class="px-3 py-2 text-right">{{ percent(s.lastPercent) }}</td>
                  <td class="px-3 py-2 text-right">{{ percent(s.percent) }}</td>
                  <td class="px-3 py-2 text-right">{{ s.bad }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }

      @if (d.points.length > 0) {
        <h3 class="m-0 mb-2 text-lg font-medium">Häufigste Mängel</h3>
        <div class="mb-6 overflow-x-auto rounded-2xl border border-outline-variant">
          <table class="w-full border-collapse text-sm" data-testid="point-table">
            <thead class="bg-surface-container text-left">
              <tr>
                <th class="px-3 py-2">Prüfpunkt</th>
                <th class="px-3 py-2">Abschnitt</th>
                <th class="px-3 py-2 text-right">Erfüllt</th>
                <th class="px-3 py-2 text-right">Verbessern</th>
                <th class="px-3 py-2 text-right">Handeln</th>
              </tr>
            </thead>
            <tbody>
              @for (p of d.points; track p.key) {
                <tr class="border-t border-outline-variant" data-testid="point-row">
                  <td class="px-3 py-2">{{ p.text }}</td>
                  <td class="px-3 py-2">{{ p.section }}</td>
                  <td class="px-3 py-2 text-right">{{ p.ok }}</td>
                  <td class="px-3 py-2 text-right">{{ p.warn }}</td>
                  <td class="px-3 py-2 text-right">{{ p.bad }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }

      @if (d.sections.length > 0) {
        <h3 class="m-0 mb-2 text-lg font-medium">Abschnitte</h3>
        <div class="mb-6 overflow-x-auto rounded-2xl border border-outline-variant">
          <table class="w-full border-collapse text-sm" data-testid="section-table">
            <thead class="bg-surface-container text-left">
              <tr>
                <th class="px-3 py-2">Abschnitt</th>
                <th class="px-3 py-2 text-right">Erfüllung</th>
                <th class="px-3 py-2 text-right">Verbessern</th>
                <th class="px-3 py-2 text-right">Handeln</th>
              </tr>
            </thead>
            <tbody>
              @for (s of d.sections; track s.key) {
                <tr class="border-t border-outline-variant">
                  <td class="px-3 py-2">{{ s.title }}</td>
                  <td class="px-3 py-2 text-right">{{ percent(s.percent) }}</td>
                  <td class="px-3 py-2 text-right">{{ s.warn }}</td>
                  <td class="px-3 py-2 text-right">{{ s.bad }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }

      @if (d.months.length > 0) {
        <h3 class="m-0 mb-2 text-lg font-medium">Monate</h3>
        <div class="overflow-x-auto rounded-2xl border border-outline-variant">
          <table class="w-full border-collapse text-sm" data-testid="month-table">
            <thead class="bg-surface-container text-left">
              <tr>
                <th class="px-3 py-2">Monat</th>
                <th class="px-3 py-2 text-right">Filialchecks</th>
                <th class="px-3 py-2 text-right">Erfüllung</th>
              </tr>
            </thead>
            <tbody>
              @for (m of d.months; track m.month) {
                <tr class="border-t border-outline-variant">
                  <td class="px-3 py-2">{{ m.month }}</td>
                  <td class="px-3 py-2 text-right">{{ m.checks }}</td>
                  <td class="px-3 py-2 text-right">{{ percent(m.percent) }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
    }
  `,
})
export class StoreCheckStatisticView {
  private readonly api = inject(StoreCheckApi);
  private readonly dialog = inject(MatDialog);

  protected readonly action = new ActionState();
  protected readonly data = signal<Statistics | null>(null);
  protected readonly from = signal('');
  protected readonly to = signal('');
  protected readonly date = formatDate;

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    await this.action.run(async () => {
      const data = await this.api.statistics(this.from(), this.to());
      this.data.set(data);
      this.from.set(data.from);
      this.to.set(data.to);
    });
  }

  protected value(event: Event): string {
    return (event.target as HTMLInputElement).value;
  }

  protected percent(value: number | null): string {
    return value === null ? '—' : `${value} %`;
  }

  protected openBad(content: TemplateRef<unknown>): void {
    this.dialog.open(content, { width: '46rem', maxWidth: '95vw', autoFocus: 'dialog' });
  }

  /** Stores with points that need action, the most first. */
  protected badStores(d: Statistics): StoreStatistic[] {
    return d.stores.filter((s) => s.findings.length > 0).sort((a, b) => b.bad - a.bad || a.number.localeCompare(b.number));
  }

  /** The findings of a store by visit date (they arrive newest first). Two visits on one day share a block. */
  protected visits(s: StoreStatistic): { date: string; findings: StoreStatistic['findings'] }[] {
    const visits: { date: string; findings: StoreStatistic['findings'] }[] = [];
    for (const f of s.findings) {
      if (visits.at(-1)?.date !== f.visitDate) visits.push({ date: f.visitDate, findings: [] });
      visits.at(-1)!.findings.push(f);
    }
    return visits;
  }

  /** Stores without a visit first, then the weakest fulfilment. */
  protected sortedStores(d: Statistics): StoreStatistic[] {
    return [...d.stores].sort(
      (a, b) => Number(a.checks > 0) - Number(b.checks > 0) || (a.percent ?? 101) - (b.percent ?? 101) || a.number.localeCompare(b.number),
    );
  }
}
