import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { todayIso } from '../../core/dates';
import { PAGE_UI } from '../../shared/wghn/material';
import { formatDate } from '../absences/absence-models';
import { StoreRegisterApi } from '../store-registers/store-register.api';
import { TimeMonthApi } from './time-month.api';
import {
  PayMonth,
  Stamp,
  absenceLabel,
  axisOf,
  barOf,
  addMonths,
  dayLabel,
  formatDuration,
  mergeDays,
  monthName,
  monthsOf,
  paidHours,
  stampNotes,
  stampTimes,
  totals,
  weeksOf,
} from './time-month-models';

/** "Meine Zeiterfassung": paid work, travel, break and absence per day of a month, exactly as BC calculates them, and the stamps behind them. */
@Component({
  selector: 'app-time-month',
  imports: [...PAGE_UI],
  templateUrl: './time-month.page.html',
})
export class TimeMonthPage {
  private readonly api = inject(TimeMonthApi);
  private readonly storeApi = inject(StoreRegisterApi);
  /** Short code of BC to the name of the store; without it the code itself is shown. */
  private readonly storeNames = signal<ReadonlyMap<string, string>>(new Map());
  private readonly current = todayIso().slice(0, 7);

  protected readonly month = signal(this.current);
  protected readonly data = signal<PayMonth | null>(null);
  /** `null` until they are there; the paid hours do not wait for them. */
  protected readonly stamps = signal<Stamp[] | null>(null);
  protected readonly stampsFailed = signal(false);
  protected readonly open = signal<ReadonlySet<string>>(new Set());
  protected readonly loading = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly isCurrent = computed(() => this.month() >= this.current);
  protected readonly sum = computed(() => totals(this.data()?.days ?? []));
  protected readonly total = computed(() => this.sum().work + this.sum().travel + this.sum().absence);
  protected readonly workDays = computed(() => this.data()?.days.filter((d) => d.work > 0).length ?? 0);
  protected readonly absenceDays = computed(() => this.data()?.days.filter((d) => d.absence > 0).length ?? 0);
  protected readonly days = computed(() => {
    const data = this.data();
    return data ? mergeDays(data, this.stamps() ?? []) : [];
  });
  protected readonly weeks = computed(() => weeksOf(this.days()));
  /** Absence days show no stamps on the line, so theirs do not widen the axis. */
  protected readonly axis = computed(() => axisOf(this.days().flatMap((d) => (d.pay?.absence ? [] : d.stamps))));
  /** What the total is made of, in fixed order and colour; travel only where there is some. */
  protected readonly parts = computed(() => {
    const count = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`;
    const sum = this.sum();
    return [
      { id: 'work', label: 'Arbeit', hours: sum.work, color: 'var(--app-time-work)', note: count(this.workDays(), 'Arbeitstag', 'Arbeitstage') },
      { id: 'travel', label: 'Fahrt', hours: sum.travel, color: 'var(--app-time-travel)', note: '' },
      { id: 'absence', label: 'Abwesenheit', hours: sum.absence, color: 'var(--app-time-absence)', note: count(this.absenceDays(), 'Tag', 'Tage') },
    ].filter((part) => part.id === 'work' || part.hours);
  });
  protected readonly noticeable = computed(() => this.days().filter((d) => d.pay?.issue || d.stampedWhileAbsent));
  protected readonly planned = computed(() => this.data()?.days.some((d) => d.planned) ?? false);
  protected readonly monthName = monthName;
  protected readonly formatDuration = formatDuration;
  protected readonly formatDate = formatDate;
  protected readonly dayLabel = dayLabel;
  protected readonly paidHours = paidHours;
  protected readonly barOf = barOf;
  protected readonly stampTimes = stampTimes;
  protected readonly stampNotes = stampNotes;
  protected readonly absenceLabel = absenceLabel;

  constructor() {
    void this.load();
    void this.loadStoreNames();
  }

  protected storeName(code: string): string {
    return this.storeNames().get(code.toUpperCase()) ?? code;
  }

  private async loadStoreNames(): Promise<void> {
    try {
      this.storeNames.set(new Map((await this.storeApi.codes()).map((c) => [c.code, c.storeName])));
    } catch {
      // the codes stay readable
    }
  }

  protected move(delta: number): void {
    this.month.set(addMonths(this.month(), delta));
    void this.load();
  }

  protected toggle(date: string): void {
    const next = new Set(this.open());
    if (!next.delete(date)) {
      next.add(date);
    }
    this.open.set(next);
  }

  /** From the list of noticeable days: opens the day and brings it into view. */
  protected show(date: string): void {
    this.open.set(new Set([...this.open(), date]));
    document.getElementById(`day-${date}`)?.scrollIntoView({ block: 'center' });
  }

  private async loadStamps(month: string, data: PayMonth): Promise<void> {
    try {
      const stamps = (await Promise.all(monthsOf(data.from, data.to).map((m) => this.api.stamps(m)))).flat();
      if (month === this.month()) {
        this.stamps.set(stamps);
      }
    } catch {
      if (month === this.month()) {
        this.stampsFailed.set(true);
      }
    }
  }

  private async load(): Promise<void> {
    const month = this.month();
    this.loading.set(true);
    this.error.set(null);
    this.data.set(null);
    this.stamps.set(null);
    this.stampsFailed.set(false);
    this.open.set(new Set());
    try {
      const data = await this.api.month(month);
      // an answer for a month that is no longer shown is thrown away
      if (month === this.month()) {
        this.data.set(data);
        void this.loadStamps(month, data);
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
