import { Absence, formatDate, formatPeriod, statusLabel } from '../absences/absence-models';
import { MyTask } from '../checklists/checklist.api';
import { MyItCheck } from '../it-check/it-check.api';
import { DayMark } from '../office-hours/month-grid';
import { Upcoming, dateTimeLabel, localDate } from '../office-hours/office-hours.api';
import { QuizMyAssignment } from '../quiz/quiz-models';
import { UnavailabilityPeriod } from '../team-absences/team-absences-models';
import { MyTraining } from '../trainings/trainings.api';

/** What a date in "Meine Termine und Fristen" is about (decision 61). */
export type AgendaKind = 'vacation' | 'office-hours' | 'quiz' | 'training' | 'it-check' | 'task' | 'team-absence';

export type AgendaTone = 'blue' | 'orange' | 'purple' | 'green';

export interface AgendaKindMeta {
  label: string;
  icon: string;
  /** The colour of the area the entry belongs to (the same as the cards of the start page). */
  tone: AgendaTone;
  /** At least one of these privileges is needed to have entries of this kind (none: everybody). */
  requires?: string[];
  /** Entries about other people (leaders): they can be switched off on their own. */
  team: boolean;
  /** A deadline (something to do until then) rather than an appointment. */
  deadline: boolean;
  description: string;
}

export const KIND_META: Record<AgendaKind, AgendaKindMeta> = {
  vacation: { label: 'Urlaub', icon: 'beach_access', tone: 'orange', requires: ['absence:read-own'], team: false, deadline: false, description: 'Dein beantragter und genehmigter Urlaub.' },
  'office-hours': { label: 'Sprechstunde', icon: 'support_agent', tone: 'blue', team: false, deadline: false, description: 'Von der Abteilung bestätigte Sprechstunden.' },
  quiz: { label: 'Quiz', icon: 'quiz', tone: 'purple', requires: ['quiz:take-own'], team: false, deadline: true, description: 'Fristen deines Quiz.' },
  training: { label: 'Schulung', icon: 'workspace_premium', tone: 'purple', requires: ['training:take-own'], team: false, deadline: true, description: 'Fristen deiner Schulungen.' },
  'it-check': { label: 'Sicherheitscheck', icon: 'shield', tone: 'blue', requires: ['itcheck:submit'], team: false, deadline: true, description: 'Die Frist des monatlichen Sicherheitschecks.' },
  task: { label: 'On-/Offboarding', icon: 'task_alt', tone: 'blue', team: false, deadline: true, description: 'Fristen deiner Aufgaben zu Eintritt und Austritt.' },
  'team-absence': { label: 'Abwesenheiten im Team', icon: 'groups', tone: 'green', requires: ['absence:read-availability', 'absence:read-reason'], team: true, deadline: false, description: 'Wer in deinen Filialen in den nächsten zwei Wochen abwesend ist (nur „Abwesend“, ohne Grund).' },
};

export const AGENDA_KINDS = Object.keys(KIND_META) as AgendaKind[];

export interface AgendaEntry {
  id: string;
  kind: AgendaKind;
  title: string;
  detail: string;
  note: string;
  /** Where the entry leads (a page of the area it belongs to). */
  link: string;
  /** The first day (ISO date); the last day for something that runs over several days. */
  date: string;
  endDate: string | null;
  /** Start and end of an appointment as `HH:mm` (local time); `null` for whole days and deadlines. */
  time: string | null;
  endTime: string | null;
  deadline: boolean;
}

const MONTHS = ['JAN', 'FEB', 'MÄR', 'APR', 'MAI', 'JUN', 'JUL', 'AUG', 'SEP', 'OKT', 'NOV', 'DEZ'];

/** The month and the day of an ISO date for the tile of an entry ("APR", 24). */
export function tileOf(date: string): { month: string; day: number } {
  const [, month, day] = date.split('-').map(Number);
  return { month: MONTHS[month - 1] ?? '', day };
}

const entry = (kind: AgendaKind, id: string, link: string, date: string, rest: Partial<AgendaEntry> & Pick<AgendaEntry, 'title'>): AgendaEntry => ({
  id: `${kind}:${id}`,
  kind,
  link,
  date,
  detail: '',
  note: '',
  endDate: null,
  time: null,
  endTime: null,
  deadline: KIND_META[kind].deadline,
  ...rest,
});

const hhmm = (iso: string): string => new Date(iso).toTimeString().slice(0, 5);

// ---------------------------------------------------------------- the sources

/** Own vacation that is running or still to come (requested or approved). `today` is an ISO date. */
export function vacationEntries(absences: readonly Absence[], today: string): AgendaEntry[] {
  return absences
    .filter((a) => a.type === 'Vacation' && (a.status === 'Approved' || a.status === 'Requested') && a.to !== null && a.to >= today)
    .map((a) => entry('vacation', a.id, '/my-vacation', a.from, { title: 'Urlaub', detail: formatPeriod(a.from, a.to), note: statusLabel(a.status), endDate: a.to }));
}

/** Confirmed office hours that are not over yet. */
export function officeHourEntries(items: readonly Upcoming[], now: Date): AgendaEntry[] {
  return items
    .filter((u) => new Date(u.end).getTime() >= now.getTime())
    .map((u) =>
      entry('office-hours', u.id, '/office-hours', localDate(u.start), {
        title: `Sprechstunde ${u.departmentName}: ${u.topicName}`,
        detail: `${dateTimeLabel(u.start)} · telefonisch`,
        note: u.role === 'confirmer' ? `Du hast bestätigt: ${u.otherName}, Rückruf unter ${u.callbackNumber}` : `Bestätigt von ${u.otherName}, du wirst angerufen`,
        time: hhmm(u.start),
        endTime: hhmm(u.end),
      }),
    );
}

/** The deadlines of the open quiz obligations that are not overdue (the overdue ones are told on the start page as reminders). */
export function quizEntries(items: readonly QuizMyAssignment[], today: string): AgendaEntry[] {
  return items
    .filter((a) => a.state === 'open' && !a.overdue && a.dueOn >= today)
    .map((a) =>
      entry('quiz', a.id, '/quiz', a.dueOn, {
        title: a.segments.length > 0 ? 'Quiz wiederholen' : 'Quiz beantworten',
        detail: `bis ${formatDate(a.dueOn)}`,
        note: a.segments.length > 0 ? a.segments.map((s) => s.name).join(', ') : 'Das ganze Quiz',
      }),
    );
}

export function trainingEntries(items: readonly MyTraining[], today: string): AgendaEntry[] {
  return items
    .filter((t) => t.state === 'open' && !t.overdue && t.dueOn >= today)
    .map((t) => entry('training', t.assignmentId, '/trainings', t.dueOn, { title: `Schulung: ${t.name}`, detail: `bis ${formatDate(t.dueOn)}`, note: t.needsReading ? 'Unterlage lesen, dann das Quiz' : 'Quiz ablegen' }));
}

export function itCheckEntries(info: Pick<MyItCheck, 'status' | 'dueOn' | 'monthName'> | null, today: string): AgendaEntry[] {
  return info && info.status === 'open' && info.dueOn >= today
    ? [entry('it-check', info.dueOn, '/it-check', info.dueOn, { title: `Sicherheitscheck ${info.monthName}`, detail: `bis ${formatDate(info.dueOn)}`, note: 'Virenscan und Updates bestätigen' })]
    : [];
}

export function taskEntries(tasks: readonly MyTask[], today: string): AgendaEntry[] {
  return tasks
    .filter((t) => !t.overdue && t.dueOn >= today)
    .map((t) => entry('task', t.itemId, '/tasks', t.dueOn, { title: t.title, detail: `bis ${formatDate(t.dueOn)}`, note: `${t.kind === 'onboarding' ? 'Eintritt' : 'Austritt'}: ${t.personName}` }));
}

/**
 * Absences of the team (leaders): who is absent, as "abwesend" only (decision 62: no kind, not even vacation), for the periods that are running or still to come, without the own ones.
 * What the service sends for colleagues has no kind; a person with the reason privilege would get one, which is ignored here on purpose.
 */
export function teamAbsenceEntries(rows: readonly { employeeName: string; period: UnavailabilityPeriod }[], today: string, ownId: string | null): AgendaEntry[] {
  return rows
    .filter((r) => r.period.employeeId !== ownId && (r.period.to === null || r.period.to >= today))
    .map((r) => entry('team-absence', `${r.period.employeeId}:${r.period.from}`, '/team-absences', r.period.from, { title: `${r.employeeName}: abwesend`, detail: formatPeriod(r.period.from, r.period.to), endDate: r.period.to }));
}

// ---------------------------------------------------------------- grouping

export type AgendaGroupKey = 'today' | 'week' | 'later';

export interface AgendaGroup {
  key: AgendaGroupKey;
  label: string;
  entries: AgendaEntry[];
}

const GROUP_LABELS: Record<AgendaGroupKey, string> = { today: 'Heute', week: 'Diese Woche', later: 'Später' };

const shiftDay = (iso: string, days: number): string => {
  const [y, m, d] = iso.split('-').map(Number);
  const date = new Date(Date.UTC(y, m - 1, d + days));
  return `${date.getUTCFullYear()}-${String(date.getUTCMonth() + 1).padStart(2, '0')}-${String(date.getUTCDate()).padStart(2, '0')}`;
};

/** The Sunday of the week (Monday first) the day is in. */
export function weekEnd(iso: string): string {
  const [y, m, d] = iso.split('-').map(Number);
  const weekday = (new Date(Date.UTC(y, m - 1, d)).getUTCDay() + 6) % 7; // Monday = 0
  return shiftDay(iso, 6 - weekday);
}

/** Whether something that began earlier is still on (vacation). */
export const isRunning = (e: AgendaEntry, today: string): boolean => e.endDate !== null && e.date < today && e.endDate >= today;

const startKey = (e: AgendaEntry): string => `${e.date}T${e.time ?? '00:00'}`;

/** The entries by time: today (with what is running), the rest of this week (up to Sunday), later. What is over is left out; empty groups too. */
export function groupEntries(entries: readonly AgendaEntry[], today: string): AgendaGroup[] {
  const end = weekEnd(today);
  const keyOf = (e: AgendaEntry): AgendaGroupKey | null => {
    if (e.date === today || isRunning(e, today)) {
      return 'today';
    }
    if (e.date < today) {
      return null;
    }
    return e.date <= end ? 'week' : 'later';
  };
  const sorted = [...entries].sort((a, b) => startKey(a).localeCompare(startKey(b)) || a.id.localeCompare(b.id));
  return (['today', 'week', 'later'] as AgendaGroupKey[])
    .map((key) => ({ key, label: GROUP_LABELS[key], entries: sorted.filter((e) => keyOf(e) === key) }))
    .filter((g) => g.entries.length > 0);
}

/** At most `limit` entries over the groups (soonest first); groups that lose all their entries disappear. */
export function limitGroups(groups: readonly AgendaGroup[], limit: number): AgendaGroup[] {
  let left = limit;
  const result: AgendaGroup[] = [];
  for (const group of groups) {
    if (left <= 0) {
      break;
    }
    result.push({ ...group, entries: group.entries.slice(0, left) });
    left -= group.entries.length;
  }
  return result;
}

// ---------------------------------------------------------------- the month and the calendar file

/** The marks of the month view: every day of an entry (at most 31) gets a mark with the kind; deadlines are shown as busy. */
export function monthMarks(entries: readonly AgendaEntry[]): Record<string, DayMark[]> {
  const marks: Record<string, DayMark[]> = {};
  for (const e of entries) {
    const last = e.endDate && e.endDate > e.date ? e.endDate : e.date;
    for (let day = e.date, i = 0; day <= last && i < 31; day = shiftDay(day, 1), i++) {
      (marks[day] ??= []).push({ text: `${e.time ? e.time + ' ' : ''}${KIND_META[e.kind].label}`, tone: e.deadline ? 'busy' : 'info' });
    }
  }
  return marks;
}

const icsEscape = (text: string): string => text.replace(/\\/g, '\\\\').replace(/;/g, '\\;').replace(/,/g, '\\,').replace(/\r?\n/g, '\\n');
const icsDate = (iso: string): string => iso.replace(/-/g, '');
const icsDateTime = (iso: string, time: string): string => `${icsDate(iso)}T${time.replace(':', '')}00`;
const stamp = (now: Date): string => `${now.getUTCFullYear()}${String(now.getUTCMonth() + 1).padStart(2, '0')}${String(now.getUTCDate()).padStart(2, '0')}T${String(now.getUTCHours()).padStart(2, '0')}${String(now.getUTCMinutes()).padStart(2, '0')}${String(now.getUTCSeconds()).padStart(2, '0')}Z`;

/**
 * The entries as a calendar file (iCalendar): appointments with their times (local time), everything else as whole days (a period up to and including its last day,
 * a deadline on its day). Written by hand, no package. Lines end with CRLF as the format wants.
 */
export function buildIcs(entries: readonly AgendaEntry[], now: Date): string {
  const lines = ['BEGIN:VCALENDAR', 'VERSION:2.0', 'PRODID:-//NewWorld//Meine Termine//DE', 'CALSCALE:GREGORIAN'];
  for (const e of entries) {
    lines.push('BEGIN:VEVENT', `UID:${e.id}@newworld`, `DTSTAMP:${stamp(now)}`);
    if (e.time) {
      lines.push(`DTSTART:${icsDateTime(e.date, e.time)}`, `DTEND:${icsDateTime(e.date, e.endTime ?? e.time)}`);
    } else {
      lines.push(`DTSTART;VALUE=DATE:${icsDate(e.date)}`, `DTEND;VALUE=DATE:${icsDate(shiftDay(e.endDate && e.endDate > e.date ? e.endDate : e.date, 1))}`);
    }
    lines.push(`SUMMARY:${icsEscape(e.title)}`);
    const description = [e.detail, e.note].filter(Boolean).join(' – ');
    if (description) {
      lines.push(`DESCRIPTION:${icsEscape(description)}`);
    }
    lines.push('END:VEVENT');
  }
  lines.push('END:VCALENDAR');
  return lines.join('\r\n') + '\r\n';
}
