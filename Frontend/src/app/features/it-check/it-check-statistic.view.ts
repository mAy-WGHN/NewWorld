import { Component, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { ItCheckApi, ItCheckStatistics, currentMonth, formatDate, monthName, saveBlob, shiftMonth } from './it-check.api';

/**
 * "Sicherheitscheck" in the statistics: for a month, how many of the Head Office confirmed the monthly check, how many are open or overdue and how many needed
 * attention (only the numbers), and who did not confirm yet. Never a result, note or screenshot of a person; the monthly report as a PDF is part of it. The service
 * decides what is shown (privilege <code>itcheck:read-report</code>).
 */
@Component({
  selector: 'app-it-check-statistic',
  imports: [...PAGE_UI],
  template: `
    <h2 class="m-0 mb-1 text-xl font-medium">Sicherheitscheck</h2>
    <p class="m-0 mb-4 text-on-surface-variant">Wer hat den monatlichen Sicherheitscheck bestätigt? Nur der Stand, keine Ergebnisse einzelner Personen.</p>

    <wghn-action-messages [state]="action" />

    <div class="mb-4 flex flex-wrap items-center gap-3">
      <button mat-stroked-button type="button" data-action="previous" [disabled]="busy()" (click)="move(-1)">‹ Vormonat</button>
      <strong data-testid="month-title">{{ title() }}</strong>
      <button mat-stroked-button type="button" data-action="next" [disabled]="busy() || isCurrent()" (click)="move(1)">Folgemonat ›</button>
      <button mat-stroked-button type="button" data-action="report" [disabled]="busy()" (click)="downloadReport()">Monatsbericht (PDF)</button>
    </div>

    @if (data(); as d) {
      <div class="mb-5 grid gap-3 sm:grid-cols-2 lg:grid-cols-4" data-testid="summary">
        <wghn-stat-card label="Teilnehmende" [value]="d.counts.participants" valueTestId="participants" />
        <wghn-stat-card label="Bestätigt" [value]="d.counts.done" tone="ok" valueTestId="done" />
        <wghn-stat-card label="Noch offen" [value]="d.counts.open" tone="attention" valueTestId="open" />
        <wghn-stat-card label="Brauchten Aufmerksamkeit" [value]="d.counts.attention + d.counts.resolved" valueTestId="attention" />
      </div>
      @if (missing().length === 0) {
        <p class="m-0 font-semibold text-ok" data-testid="nobody-missing">Alle haben bestätigt.</p>
      } @else {
        <h3 class="m-0 mb-2 text-lg font-medium">{{ d.overdue ? 'Überfällig' : 'Noch offen' }} ({{ missing().length }})</h3>
        <ul class="m-0 list-none p-0" data-testid="missing-list">
          @for (r of missing(); track r.personnelNumber) {
            <li class="border-b border-outline-variant py-1.5" data-testid="missing-row">
              {{ r.name }} <small class="text-on-surface-variant">{{ r.personnelNumber }}</small>
              @if (r.state === 'overdue') {
                <span class="ml-2 text-error">überfällig seit {{ formatDate(d.dueOn) }}</span>
              }
            </li>
          }
        </ul>
      }
    }
  `,
})
export class ItCheckStatisticView {
  private readonly api = inject(ItCheckApi);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  private readonly thisMonth = currentMonth();
  protected readonly month = signal(this.thisMonth);
  protected readonly data = signal<ItCheckStatistics | null>(null);
  protected readonly title = computed(() => monthName(this.month()));
  protected readonly isCurrent = computed(() => this.month() >= this.thisMonth);
  protected readonly missing = computed(() => (this.data()?.rows ?? []).filter((r) => r.state !== 'done'));
  protected readonly formatDate = formatDate;

  constructor() {
    void this.load();
  }

  private load(): Promise<boolean> {
    return this.action.run(async () => this.data.set(await this.api.statistics(this.month())));
  }

  protected move(by: number): void {
    this.month.set(shiftMonth(this.month(), by));
    void this.load();
  }

  protected async downloadReport(): Promise<void> {
    await this.action.run(async () => saveBlob(await this.api.report(this.month()), `it-sicherheit-${this.month()}.pdf`));
  }
}
