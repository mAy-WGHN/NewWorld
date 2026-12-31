import { mondayOf, weekNumber } from '../logbook/logbook-models';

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

/** One stamp as BC booked it. No exit: still open. */
export interface Stamp {
  workLocation: string;
  entryDate: string;
  entryTime: string;
  exitDate?: string | null;
  exitTime?: string | null;
  hours: number;
  isTravel: boolean;
  autoClosed: boolean;
  /** `Original` (stamped), `Modified` or `New` (entered by hand). */
  source: string;
}

/** A day of the page: what BC pays (missing if BC has no line for the day) and the stamps behind it. */
export interface MonthDay {
  date: string;
  pay: PayDay | null;
  stamps: Stamp[];
  /** Stamped working hours, without travel. */
  stamped: number;
  /** Stamped, but BC counts only the absence. */
  stampedWhileAbsent: boolean;
}

/** The days of the salary period that have paid hours, stamps or both, in order. */
export function mergeDays(month: PayMonth, stamps: readonly Stamp[]): MonthDay[] {
  const inPeriod = stamps.filter((s) => s.entryDate >= month.from && s.entryDate <= month.to);
  const dates = new Set([...month.days.map((d) => d.date), ...inPeriod.map((s) => s.entryDate)]);
  return [...dates].sort().map((date) => {
    const pay = month.days.find((d) => d.date === date) ?? null;
    const own = inPeriod.filter((s) => s.entryDate === date);
    return {
      date,
      pay,
      stamps: own,
      stamped: Math.round(own.reduce((sum, s) => sum + (s.isTravel ? 0 : s.hours), 0) * 100) / 100,
      stampedWhileAbsent: !!pay && own.length > 0 && pay.absence > 0 && !pay.work && !pay.travel,
    };
  });
}

export interface MonthWeek {
  /** Monday of the week. */
  monday: string;
  label: string;
  /** Paid hours: work, travel and absence. */
  paid: number;
  days: MonthDay[];
}

export function paidHours(day: MonthDay): number {
  return day.pay ? day.pay.work + day.pay.travel + day.pay.absence : 0;
}

/** The days by calendar week (Monday to Sunday, ISO number). */
export function weeksOf(days: readonly MonthDay[]): MonthWeek[] {
  const weeks: MonthWeek[] = [];
  for (const day of days) {
    const monday = mondayOf(day.date);
    let week = weeks.at(-1);
    if (week?.monday !== monday) {
      week = { monday, label: `KW ${weekNumber(monday)}`, paid: 0, days: [] };
      weeks.push(week);
    }
    week!.days.push(day);
    week!.paid += paidHours(day);
  }
  return weeks;
}

/** Hours since midnight of the entry day; what goes past midnight ends at 24, an open stamp has no length. */
function span(stamp: Stamp): [number, number] {
  const hours = (time: string) => Number(time.slice(0, 2)) + Number(time.slice(3, 5)) / 60;
  const start = hours(stamp.entryTime);
  if (!stamp.exitTime) {
    return [start, start];
  }
  return [start, stamp.exitDate && stamp.exitDate !== stamp.entryDate ? 24 : hours(stamp.exitTime)];
}

export interface TimeAxis {
  from: number;
  to: number;
  ticks: { hour: number; left: number }[];
}

/** One axis for all days of the month, so that they can be compared: 7 to 19 o'clock, wider if somebody stamped outside of it. */
export function axisOf(stamps: readonly Stamp[]): TimeAxis {
  const spans = stamps.map(span);
  const from = Math.floor(Math.min(7, ...spans.map((s) => s[0])));
  const to = Math.ceil(Math.max(19, ...spans.map((s) => s[1])));
  const ticks = [];
  for (let hour = Math.ceil(from / 4) * 4; hour <= to; hour += 4) {
    ticks.push({ hour, left: ((hour - from) / (to - from)) * 100 });
  }
  return { from, to, ticks };
}

/** Place of a stamp on the axis in percent. */
export function barOf(stamp: Stamp, axis: TimeAxis): { left: number; width: number } {
  const [start, end] = span(stamp);
  const length = axis.to - axis.from;
  return { left: ((start - axis.from) / length) * 100, width: (Math.max(0, end - start) / length) * 100 };
}

/** The months (`yyyy-MM`) a salary period touches: usually one, but BC may let it run over the end of a month. */
export function monthsOf(from: string, to: string): string[] {
  const months: string[] = [];
  for (let month = from.slice(0, 7); month <= to.slice(0, 7); month = addMonths(month, 1)) {
    months.push(month);
  }
  return months;
}

/** "08:59 – 12:19", "22:00 – 06:00 (Sa., 28.02.)" over midnight, "08:00 – offen" without exit. */
export function stampTimes(stamp: Stamp): string {
  const entry = stamp.entryTime.slice(0, 5);
  if (!stamp.exitTime) {
    return `${entry} – offen`;
  }
  const nextDay = stamp.exitDate && stamp.exitDate !== stamp.entryDate ? ` (${dayLabel(stamp.exitDate)})` : '';
  return `${entry} – ${stamp.exitTime.slice(0, 5)}${nextDay}`;
}

export function stampNotes(stamp: Stamp): string {
  const source = { Modified: 'bearbeitet', New: 'von Hand eingetragen' }[stamp.source];
  return [stamp.isTravel ? 'Fahrt' : null, stamp.autoClosed ? 'automatisch geschlossen' : null, source].filter(Boolean).join(', ');
}

const ABSENCES: Record<string, string> = { URLAUB: 'Urlaub', KRANK: 'Krank', 'KRANK I URLAUB': 'Krank im Urlaub' };

/** The BC code in plain words; a code we do not know stays as it is. */
export function absenceLabel(type?: string | null): string {
  return type ? (ABSENCES[type] ?? type) : 'Abwesend';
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
