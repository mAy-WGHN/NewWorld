import { Component, inject, signal } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialogModule } from '@angular/material/dialog';
import { RouterLink } from '@angular/router';
import { LogbookApi } from './logbook.api';
import { ReportDetail, ShownAnswer, logbookError, shownAnswers, stamp, weekLabel } from './logbook-models';
import { LOGBOOK_UI } from './logbook-ui';

interface EscalatedReport {
  report: ReportDetail;
  answers: ShownAnswer[];
}

interface EscalatedStore {
  storeId: string;
  name: string;
  reports: EscalatedReport[];
}

/**
 * The escalated reports of a year behind the figure "eskaliert" of the evaluation: per store, why each report was escalated and what it says. The service returns only
 * reports the person may open anyway (stores they lead).
 */
@Component({
  selector: 'app-logbook-escalations',
  imports: [MatDialogModule, RouterLink, ...LOGBOOK_UI],
  template: `
    <div data-testid="escalations-dialog">
      <h2 mat-dialog-title>Eskalierte Wochenberichte {{ year }}</h2>
      <mat-dialog-content>
        @if (error(); as message) {
          <wghn-alert data-testid="error">{{ message }}</wghn-alert>
        } @else if (stores(); as list) {
          @if (list.length === 0) {
            <p class="m-0 text-on-surface-variant">Keine Berichte mehr vorhanden. Berichte werden ein Jahr aufbewahrt, danach bleiben nur die Kennzahlen.</p>
          }
          @for (s of list; track s.storeId) {
            <section class="mb-5" data-testid="escalated-store">
              <h3 class="m-0 mb-2 text-lg font-semibold">{{ s.name }}</h3>
              @for (e of s.reports; track e.report.id) {
                <article class="mb-3 overflow-hidden rounded-2xl border border-outline-variant" data-testid="escalated-report">
                  <header class="flex flex-wrap items-center justify-between gap-2 bg-surface-container px-4 py-2">
                    <strong>{{ weekLabel(e.report.week) }}</strong>
                    <a mat-button mat-dialog-close [routerLink]="['/logbook/reports', e.report.id]">Bericht öffnen</a>
                  </header>
                  <div class="border-t border-outline-variant bg-error-container px-4 py-3" data-testid="reason">
                    <p class="m-0 text-sm font-semibold">Warum eskaliert</p>
                    <p class="m-0 whitespace-pre-line">{{ e.report.escalationNote || 'Keine Begründung angegeben.' }}</p>
                    <p class="m-0 mt-1 text-sm">{{ e.report.escalatedByName }} · {{ stamp(e.report.escalatedAt) }}</p>
                  </div>
                  <dl class="m-0">
                    @for (a of e.answers; track a.section.id) {
                      <div class="border-t border-outline-variant px-4 py-2" data-testid="answer">
                        <dt class="text-sm font-medium text-on-surface-variant">{{ a.section.title }}</dt>
                        <dd class="m-0">
                          @if (a.labels.length > 0) {
                            {{ a.labels.join(', ') }}
                          }
                          @if (a.text) {
                            <span class="block whitespace-pre-line">{{ a.text }}</span>
                          }
                          @if (a.labels.length === 0 && !a.text) {
                            <span class="text-on-surface-variant">Keine Angabe.</span>
                          }
                        </dd>
                      </div>
                    }
                  </dl>
                </article>
              }
            </section>
          }
        } @else {
          <wghn-loading />
        }
      </mat-dialog-content>
      <mat-dialog-actions align="end">
        <button mat-stroked-button type="button" mat-dialog-close>Schließen</button>
      </mat-dialog-actions>
    </div>
  `,
})
export class LogbookEscalationsDialog {
  private readonly api = inject(LogbookApi);
  protected readonly year = inject<{ year: number }>(MAT_DIALOG_DATA).year;

  protected readonly stores = signal<EscalatedStore[] | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly stamp = stamp;
  protected readonly weekLabel = weekLabel;

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    try {
      const reports = await this.api.escalations(this.year);
      const versions = [...new Set(reports.map((r) => r.templateVersion))];
      const templates = new Map(await Promise.all(versions.map(async (v) => [v, await this.api.template(v)] as const)));

      const stores = new Map<string, EscalatedStore>();
      for (const report of reports) {
        const store = stores.get(report.storeId) ?? { storeId: report.storeId, name: `${report.storeNumber} ${report.storeName}`.trim(), reports: [] };
        store.reports.push({ report, answers: shownAnswers(templates.get(report.templateVersion)!, report.answers) });
        stores.set(report.storeId, store);
      }
      this.stores.set([...stores.values()].sort((a, b) => a.name.localeCompare(b.name)));
    } catch (error) {
      this.error.set(logbookError(error));
    }
  }
}
