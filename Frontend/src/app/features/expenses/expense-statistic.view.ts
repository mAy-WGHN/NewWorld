import { Component, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { currentMonth, monthName, saveBlob, shiftMonth } from '../it-check/it-check.api';
import { ExpenseApi, ExpensePerson, ExpenseStatistics, formatAmount, totalsText } from './expense.api';

/**
 * "Spesen" in the statistics (for the finance and payroll accounting, privilege `expense:read-statistics`): for a month every person with expenses and their sums per currency, and for
 * each person the monthly statement as a PDF and as an Excel file (one column per kind of expense, like the former Excel template). The service decides what is shown.
 */
@Component({
  selector: 'app-expense-statistic',
  imports: [...PAGE_UI],
  template: `
    <h2 class="m-0 mb-1 text-xl font-medium">Spesen</h2>
    <p class="m-0 mb-4 text-on-surface-variant">Die Spesenabrechnungen des Monats je Person, nach Währung zusammengezählt. Je Person als PDF oder als Excel-Datei laden.</p>

    <wghn-action-messages [state]="action" />

    <div class="mb-4 flex flex-wrap items-center gap-3">
      <button mat-stroked-button type="button" data-action="previous" [disabled]="busy()" (click)="move(-1)">‹ Vormonat</button>
      <strong data-testid="month-title">{{ title() }}</strong>
      <button mat-stroked-button type="button" data-action="next" [disabled]="busy() || isCurrent()" (click)="move(1)">Folgemonat ›</button>
    </div>

    @if (data(); as d) {
      @if (d.people.length === 0) {
        <p class="m-0 text-on-surface-variant" data-testid="empty">In diesem Monat wurden keine Spesen erfasst.</p>
      } @else {
        <div class="mb-5 grid gap-3 sm:grid-cols-2 lg:grid-cols-4" data-testid="summary">
          <wghn-stat-card label="Personen" [value]="d.people.length" valueTestId="people" />
          @for (t of d.totals; track t.currency) {
            <wghn-stat-card [label]="'Summe ' + t.currency + ' (' + t.count + ' Ausgaben)'" [value]="amountOf(t.total, t.currency)" valueTestId="total" />
          }
        </div>

        <div class="overflow-x-auto">
          <table class="w-full border-collapse text-left" data-testid="people-table">
            <thead>
              <tr class="border-b border-outline-variant text-sm text-on-surface-variant">
                <th class="py-2 pr-3 font-medium">Name</th>
                <th class="py-2 pr-3 font-medium">Pers.-Nr.</th>
                <th class="py-2 pr-3 font-medium">Kostenstelle</th>
                <th class="py-2 pr-3 text-right font-medium">Ausgaben</th>
                <th class="py-2 pr-3 text-right font-medium">Summe je Währung</th>
                <th class="py-2 text-right font-medium">Abrechnung</th>
              </tr>
            </thead>
            <tbody>
              @for (p of d.people; track p.employeeId) {
                <tr class="border-b border-outline-variant align-top" data-testid="person" [attr.data-employee]="p.employeeId">
                  <td class="py-2 pr-3" data-testid="person-name">{{ p.name || 'Unbekannte Person' }}</td>
                  <td class="py-2 pr-3 whitespace-nowrap">{{ p.personnelNumber }}</td>
                  <td class="py-2 pr-3 whitespace-nowrap" data-testid="person-cost-center">{{ p.costCenter || '–' }}</td>
                  <td class="py-2 pr-3 text-right">{{ p.count }}</td>
                  <td class="py-2 pr-3 text-right" data-testid="person-totals">{{ totals(p) }}</td>
                  <td class="py-2 text-right whitespace-nowrap">
                    <button mat-stroked-button type="button" data-action="pdf" [disabled]="busy()" (click)="downloadPdf(p)">PDF</button>
                    <button class="ml-2" mat-stroked-button type="button" data-action="excel" [disabled]="busy()" (click)="downloadExcel(p)">Excel</button>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
    }
  `,
})
export class ExpenseStatisticView {
  private readonly api = inject(ExpenseApi);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly data = signal<ExpenseStatistics | null>(null);
  protected readonly month = signal(currentMonth());
  protected readonly title = computed(() => monthName(this.month()));
  protected readonly isCurrent = computed(() => this.month() >= currentMonth());

  constructor() {
    void this.load(this.month());
  }

  private async load(month: string): Promise<void> {
    await this.action.run(async () => {
      this.data.set(await this.api.statistics(month));
      this.month.set(month);
    });
  }

  protected totals(person: ExpensePerson): string {
    return totalsText(person.totals);
  }

  protected amountOf(amount: number, currency: string): string {
    return formatAmount(amount, currency);
  }

  protected async move(delta: number): Promise<void> {
    const month = shiftMonth(this.month(), delta);
    if (month <= currentMonth()) {
      await this.load(month);
    }
  }

  /** The file name carries the personnel number (digits and letters) and the month. */
  private fileName(person: ExpensePerson, extension: string): string {
    const key = person.personnelNumber.replace(/[^A-Za-z0-9]/g, '') || 'mitarbeiter';
    return `spesenabrechnung-${key}-${this.month()}.${extension}`;
  }

  protected async downloadPdf(person: ExpensePerson): Promise<void> {
    const month = this.month();
    await this.action.run(async () => saveBlob(await this.api.personReport(person.employeeId, month), this.fileName(person, 'pdf')));
  }

  protected async downloadExcel(person: ExpensePerson): Promise<void> {
    const month = this.month();
    await this.action.run(async () => saveBlob(await this.api.personExport(person.employeeId, month), this.fileName(person, 'xlsx')));
  }
}
