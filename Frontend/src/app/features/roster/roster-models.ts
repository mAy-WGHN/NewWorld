import { isoDate } from '../team-absences/team-absences-models';

/** One entry of the released roster: a shift, or only "absent" on that day (the service sends no reason). */
export interface RosterEntry {
  employeeId: string | null;
  name: string;
  date: string;
  unavailable: boolean;
  start: string | null;
  end: string | null;
  endsNextDay: boolean;
  hours: number;
  workRole: string | null;
  workLocation: string | null;
  workLocationName: string | null;
}

export interface RosterRow {
  key: string;
  name: string;
  hours: number;
  /** One list per day of the week. */
  days: RosterEntry[][];
}

const utc = (iso: string): Date => new Date(`${iso}T00:00:00Z`);
const toIso = (d: Date): string => isoDate(d.getUTCFullYear(), d.getUTCMonth() + 1, d.getUTCDate());

/** Moves a day; calculated in UTC, so the clock change does not matter. */
export function addDays(iso: string, days: number): string {
  const d = utc(iso);
  d.setUTCDate(d.getUTCDate() + days);
  return toIso(d);
}

export const mondayOf = (iso: string): string => addDays(iso, -((utc(iso).getUTCDay() + 6) % 7));

/** ISO 8601 calendar week (the week of its Thursday). */
export function calendarWeek(iso: string): number {
  const thursday = addDays(mondayOf(iso), 3);
  return Math.floor((utc(thursday).getTime() - Date.UTC(Number(thursday.slice(0, 4)), 0, 1)) / (7 * 86_400_000)) + 1;
}

/** "08:00 – 16:30"; a shift over midnight says so. */
export function shiftTime(entry: RosterEntry): string {
  const time = (value: string | null): string => value?.slice(0, 5) ?? '?';
  return `${time(entry.start)} – ${time(entry.end)}${entry.endsNextDay ? ' (Folgetag)' : ''}`;
}

export const formatHours = (hours: number): string => `${hours.toLocaleString('de-DE', { maximumFractionDigits: 2 })} Std.`;

/** People as rows (by name), the days of the week as columns; `people` get a row even without an entry. */
export function rosterRows(entries: readonly RosterEntry[], days: readonly string[], people: readonly { employeeId: string; name: string }[] = []): RosterRow[] {
  const rows = new Map<string, RosterRow>(people.map((p) => [p.employeeId, { key: p.employeeId, name: p.name, hours: 0, days: days.map(() => []) }]));
  for (const entry of entries) {
    const day = days.indexOf(entry.date);
    if (day < 0) {
      continue;
    }
    const key = entry.employeeId ?? entry.name;
    const row = rows.get(key) ?? { key, name: entry.name, hours: 0, days: days.map(() => []) };
    rows.set(key, row);
    row.days[day].push(entry);
    row.hours += entry.unavailable ? 0 : entry.hours;
  }
  return [...rows.values()].sort((a, b) => a.name.localeCompare(b.name, 'de'));
}
