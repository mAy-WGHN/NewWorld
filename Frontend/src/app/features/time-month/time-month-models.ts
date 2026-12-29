/** One day as BC pays it, in hours. */
export interface PayDay {
  date: string;
  work: number;
  travel: number;
  break: number;
  absence: number;
  absenceType?: string | null;
  /** Paid by the roster, not by the stamps. */
  planned: boolean;
  issue: boolean;
  hint?: string | null;
}

export interface PayMonth {
  from: string;
  to: string;
  days: PayDay[];
}

export function totals(days: readonly PayDay[]): { work: number; travel: number; break: number; absence: number } {
  const sum = (pick: (d: PayDay) => number) => Math.round(days.reduce((total, d) => total + pick(d), 0) * 100) / 100;
  return { work: sum((d) => d.work), travel: sum((d) => d.travel), break: sum((d) => d.break), absence: sum((d) => d.absence) };
}

/** "7:30" for 7.5 hours; a dash for nothing. */
export function formatDuration(hours: number): string {
  if (!hours) {
    return '–';
  }
  const minutes = Math.round(Math.abs(hours) * 60);
  return `${hours < 0 ? '-' : ''}${Math.floor(minutes / 60)}:${String(minutes % 60).padStart(2, '0')}`;
}

/** `yyyy-MM` moved by whole months. */
export function addMonths(month: string, delta: number): string {
  const [year, m] = month.split('-').map(Number);
  const index = year * 12 + (m - 1) + delta;
  return `${Math.floor(index / 12)}-${String((index % 12) + 1).padStart(2, '0')}`;
}

export function monthName(month: string): string {
  const [year, m] = month.split('-').map(Number);
  return new Intl.DateTimeFormat('de-DE', { month: 'long', year: 'numeric' }).format(new Date(year, m - 1, 1));
}

export function dayLabel(date: string): string {
  const [year, month, day] = date.split('-').map(Number);
  return new Intl.DateTimeFormat('de-DE', { weekday: 'short', day: '2-digit', month: '2-digit' }).format(new Date(year, month - 1, day));
}
