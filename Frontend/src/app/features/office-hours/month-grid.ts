import { Component, computed, input, output } from '@angular/core';

/** What a day cell shows: a short text and how it looks (`free` = something to pick, `busy` = needs attention, `off` = cancelled, `info` = plain). */
export interface DayMark {
  text: string;
  tone: 'free' | 'busy' | 'off' | 'info';
}

export interface MonthCell {
  date: string;
  day: number;
  inMonth: boolean;
  today: boolean;
  past: boolean;
  marks: DayMark[];
  more: number;
}

const MONTHS = ['Januar', 'Februar', 'März', 'April', 'Mai', 'Juni', 'Juli', 'August', 'September', 'Oktober', 'November', 'Dezember'];
const iso = (y: number, m: number, d: number) => `${y}-${String(m + 1).padStart(2, '0')}-${String(d).padStart(2, '0')}`;

/** First day (ISO) of the month `shift` months from `month` ("2026-11-01"). */
export function shiftMonth(month: string, shift: number): string {
  const [y, m] = month.split('-').map(Number);
  const d = new Date(Date.UTC(y, m - 1 + shift, 1));
  return iso(d.getUTCFullYear(), d.getUTCMonth(), 1);
}

/** The weeks (Monday first) of a month as rows of seven days, with the marks per day (at most `limit` shown). */
export function monthCells(month: string, marks: Record<string, DayMark[]>, today: string, limit = 3): MonthCell[][] {
  const [y, m] = month.split('-').map(Number);
  const first = new Date(Date.UTC(y, m - 1, 1));
  const offset = (first.getUTCDay() + 6) % 7; // Monday = 0
  const days = new Date(Date.UTC(y, m, 0)).getUTCDate();
  const rows: MonthCell[][] = [];
  for (let i = 0; i < Math.ceil((offset + days) / 7) * 7; i += 7) {
    const row: MonthCell[] = [];
    for (let j = 0; j < 7; j++) {
      const d = new Date(Date.UTC(y, m - 1, 1 - offset + i + j));
      const date = iso(d.getUTCFullYear(), d.getUTCMonth(), d.getUTCDate());
      const list = marks[date] ?? [];
      row.push({ date, day: d.getUTCDate(), inMonth: d.getUTCMonth() === m - 1, today: date === today, past: date < today, marks: list.slice(0, limit), more: Math.max(0, list.length - limit) });
    }
    rows.push(row);
  }
  return rows;
}

/**
 * A month like in a calendar: Monday first, one cell per day with small marks, today highlighted, a day can be picked. The marks and what a pick does are up to
 * the page (asking: days with free slots; team: days with office hours, appointments and requests).
 */
@Component({
  selector: 'app-month-grid',
  template: `
    <div class="mb-2 flex items-center justify-between gap-2">
      <button type="button" class="rounded-full border border-outline-variant bg-transparent px-3 py-1" data-action="previous-month" aria-label="Vorheriger Monat" [disabled]="!canGoBack()" (click)="monthChange.emit(shift(-1))">‹</button>
      <strong data-testid="month-title">{{ title() }}</strong>
      <button type="button" class="rounded-full border border-outline-variant bg-transparent px-3 py-1" data-action="next-month" aria-label="Nächster Monat" [disabled]="!canGoForward()" (click)="monthChange.emit(shift(1))">›</button>
    </div>
    <div class="grid grid-cols-7 gap-px overflow-hidden rounded-xl border border-outline-variant bg-outline-variant text-sm" role="grid" [attr.aria-label]="title()">
      @for (w of weekdays; track w) {
        <div class="bg-surface-container px-1 py-1 text-center text-xs font-semibold uppercase text-on-surface-variant" role="columnheader">{{ w }}</div>
      }
      @for (row of weeks(); track $index) {
        @for (c of row; track c.date) {
          <button
            type="button"
            role="gridcell"
            class="flex min-h-20 flex-col items-stretch gap-0.5 bg-surface px-1 py-1 text-left"
            [class.opacity-40]="!c.inMonth"
            [class.ring-2]="selected() === c.date"
            [class.ring-primary]="selected() === c.date"
            [attr.data-date]="c.date"
            [attr.aria-label]="c.date"
            [attr.aria-pressed]="selected() === c.date"
            [disabled]="disablePast() && c.past"
            (click)="pick.emit(c.date)"
          >
            <span class="text-xs font-semibold" [class.rounded-full]="c.today" [class.bg-primary]="c.today" [class.text-on-primary]="c.today" [class.px-1.5]="c.today">{{ c.day }}</span>
            @for (m of c.marks; track $index) {
              <span
                class="truncate rounded px-1 text-[11px] leading-4"
                data-testid="day-mark"
                [class.bg-primary-container]="m.tone === 'free'"
                [class.bg-error-container]="m.tone === 'busy'"
                [class.line-through]="m.tone === 'off'"
                [class.bg-surface-container]="m.tone === 'info' || m.tone === 'off'"
                >{{ m.text }}</span
              >
            }
            @if (c.more > 0) {
              <span class="px-1 text-[11px] text-on-surface-variant">+{{ c.more }} weitere</span>
            }
          </button>
        }
      }
    </div>
  `,
})
export class MonthGrid {
  /** First day of the shown month (ISO). */
  readonly month = input.required<string>();
  readonly marks = input<Record<string, DayMark[]>>({});
  readonly selected = input<string | null>(null);
  readonly today = input.required<string>();
  /** Earliest and latest month that may be shown (first day, ISO); no limit when empty. */
  readonly minMonth = input<string | null>(null);
  readonly maxMonth = input<string | null>(null);
  readonly disablePast = input(false);

  readonly pick = output<string>();
  readonly monthChange = output<string>();

  protected readonly weekdays = ['Mo', 'Di', 'Mi', 'Do', 'Fr', 'Sa', 'So'];
  protected readonly weeks = computed(() => monthCells(this.month(), this.marks(), this.today()));
  protected readonly title = computed(() => {
    const [y, m] = this.month().split('-').map(Number);
    return `${MONTHS[m - 1]} ${y}`;
  });
  protected readonly canGoBack = computed(() => !this.minMonth() || shiftMonth(this.month(), -1) >= this.minMonth()!);
  protected readonly canGoForward = computed(() => !this.maxMonth() || shiftMonth(this.month(), 1) <= this.maxMonth()!);

  protected shift(by: number): string {
    return shiftMonth(this.month(), by);
  }
}
