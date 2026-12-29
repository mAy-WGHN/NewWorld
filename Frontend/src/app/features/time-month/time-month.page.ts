import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { todayIso } from '../../core/dates';
import { PAGE_UI } from '../../shared/wghn/material';
import { formatDate } from '../absences/absence-models';
import { TimeMonthApi } from './time-month.api';
import { PayMonth, addMonths, dayLabel, formatDuration, monthName, totals } from './time-month-models';

/** "Meine Zeiterfassung": paid work, paid travel and break per day of a month, exactly as BC calculates them. */
@Component({
  selector: 'app-time-month',
  imports: [...PAGE_UI],
  templateUrl: './time-month.page.html',
})
export class TimeMonthPage {
  private readonly api = inject(TimeMonthApi);
  private readonly current = todayIso().slice(0, 7);

  protected readonly month = signal(this.current);
  protected readonly data = signal<PayMonth | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly isCurrent = computed(() => this.month() >= this.current);
  protected readonly sum = computed(() => totals(this.data()?.days ?? []));
  protected readonly planned = computed(() => this.data()?.days.some((d) => d.planned) ?? false);
  protected readonly monthName = monthName;
  protected readonly formatDuration = formatDuration;
  protected readonly formatDate = formatDate;
  protected readonly dayLabel = dayLabel;

  constructor() {
    void this.load();
  }

  protected move(delta: number): void {
    this.month.set(addMonths(this.month(), delta));
    void this.load();
  }

  private async load(): Promise<void> {
    const month = this.month();
    this.loading.set(true);
    this.error.set(null);
    this.data.set(null);
    try {
      const data = await this.api.month(month);
      // an answer for a month that is no longer shown is thrown away
      if (month === this.month()) {
        this.data.set(data);
      }
    } catch (error) {
      if (month === this.month()) {
        const title = error instanceof HttpErrorResponse ? (error.error as { title?: string } | null)?.title : undefined;
        this.error.set(
          title === 'NoSalaryPeriod'
            ? 'Für dich ist in BC kein Lohnzeitraum hinterlegt.'
            : title === 'UnknownPerson'
              ? 'BC kennt deine Personalnummer nicht.'
              : 'Die Stunden können gerade nicht aus BC geladen werden.',
        );
      }
    }
    if (month === this.month()) {
      this.loading.set(false);
    }
  }
}
