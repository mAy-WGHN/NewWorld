import { HttpClient, HttpParams } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ConfigService } from '../../core/config';
import { PAGE_UI } from '../../shared/wghn/material';
import { YearMonth, formatDate, monthEnd, monthLabel, monthOf, monthStart, shiftMonth, todayIso } from '../team-absences/team-absences-models';

/** One entry of the sick overview of Workforce: deliberately only name and period. */
export interface SickPeriod {
  employeeName: string;
  from: string;
  to: string | null;
}

/**
 * "Krankmeldungen im Team": who is reported sick from when to when, for district managers (privilege `absence:read-sick-overview`, the reach is
 * enforced by the service). No certificate and no other detail.
 */
@Component({
  selector: 'app-team-sickness',
  imports: [...PAGE_UI],
  template: `
    <wghn-page-head title="Krankmeldungen im Team"></wghn-page-head>

    <div class="mb-3 flex items-center gap-2" role="group" aria-label="Monat">
      <button mat-stroked-button type="button" data-action="previous" aria-label="Vorheriger Monat" (click)="step(-1)">‹</button>
      <strong class="min-w-36 text-center" data-testid="month" aria-live="polite">{{ title() }}</strong>
      <button mat-stroked-button type="button" data-action="next" aria-label="Nächster Monat" (click)="step(1)">›</button>
      <button mat-stroked-button type="button" data-action="today" (click)="thisMonth()">Heute</button>
    </div>

    @if (error(); as message) {
      <wghn-alert class="mb-3" data-testid="load-error">{{ message }}</wghn-alert>
    } @else if (loaded() && rows().length === 0) {
      <p class="m-0 text-sm text-on-surface-variant" data-testid="empty">In diesem Monat ist niemand krank gemeldet.</p>
    }

    <div class="flex flex-col gap-2.5" role="list">
      @for (r of rows(); track $index) {
        <wghn-row-card data-testid="row">
          <div class="flex flex-col">
            <strong>{{ r.employeeName }}</strong>
            <span class="text-[13px]">{{ formatDate(r.from) }}{{ r.to ? ' – ' + formatDate(r.to) : ' (offen)' }}</span>
          </div>
        </wghn-row-card>
      }
    </div>
  `,
})
export class TeamSicknessPage {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  protected readonly month = signal<YearMonth>(monthOf(todayIso()));
  protected readonly title = computed(() => monthLabel(this.month()));
  protected readonly rows = signal<SickPeriod[]>([]);
  protected readonly loaded = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly formatDate = formatDate;

  constructor() {
    void this.load();
  }

  protected async step(delta: number): Promise<void> {
    this.month.set(shiftMonth(this.month(), delta));
    await this.load();
  }

  protected async thisMonth(): Promise<void> {
    this.month.set(monthOf(todayIso()));
    await this.load();
  }

  private async load(): Promise<void> {
    const month = this.month();
    this.loaded.set(false);
    try {
      const params = new HttpParams().set('from', monthStart(month)).set('to', monthEnd(month));
      const rows = await firstValueFrom(this.http.get<SickPeriod[]>(this.config.url('workforce', '/api/sick-overview'), { params }));
      // Ignore an answer for a month that is no longer shown.
      if (month === this.month()) {
        this.rows.set(rows);
        this.error.set(null);
      }
    } catch {
      this.rows.set([]);
      this.error.set('Die Krankmeldungen konnten nicht geladen werden.');
    } finally {
      this.loaded.set(true);
    }
  }
}
