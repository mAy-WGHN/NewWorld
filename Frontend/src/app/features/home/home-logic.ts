import { Absence, formatPeriod, statusLabel } from '../absences/absence-models';
import { Upcoming, dateTimeLabel, localDate } from '../office-hours/office-hours.api';

export type TaskTone = 'danger' | 'info' | 'ok';

export interface Task {
  id: string;
  tone: TaskTone;
  title: string;
  subtitle: string;
  link?: string;
}

export interface TaskInput {
  /** Vacation requests waiting for this person's decision; `null` if unknown or not their task. */
  pendingApprovals: number | null;
  /** Own sick notes without a certificate (AU). */
  missingCertificates: number;
  /** Unread notifications; `null` if unknown. */
  unread: number | null;
  /** Own open quiz obligations and how many of them are overdue; left out if unknown or not their task. */
  openQuiz?: number | null;
  overdueQuiz?: number | null;
  /** Open points of the on- and offboarding lists this person is responsible for. */
  openTasks?: number | null;
  /** The monthly IT security check of this person (Head Office): not confirmed yet (and the name of the month), overdue or not; left out if unknown or not their task. */
  itCheck?: { status: 'open' | 'overdue' | 'done'; monthName: string } | null;
}

const plural = (count: number, one: string, many: string): string => `${count} ${count === 1 ? one : many}`;

/** What needs this person's attention, the most pressing first. Nothing open is said so. */
export function buildTasks(input: TaskInput): Task[] {
  const tasks: Task[] = [];
  if (input.missingCertificates > 0) {
    tasks.push({
      id: 'certificates',
      tone: 'danger',
      title: `Für ${plural(input.missingCertificates, 'Krankmeldung', 'Krankmeldungen')} fehlt die AU`,
      subtitle: 'Bitte nachreichen',
      link: '/my-sick-notes',
    });
  }
  if ((input.pendingApprovals ?? 0) > 0) {
    const count = input.pendingApprovals!;
    tasks.push({
      id: 'approvals',
      tone: 'info',
      title: `${plural(count, 'Urlaubsantrag wartet', 'Urlaubsanträge warten')} auf deine Entscheidung`,
      subtitle: 'Genehmigungen',
      link: '/approvals',
    });
  }
  if ((input.openTasks ?? 0) > 0) {
    tasks.push({
      id: 'tasks',
      tone: 'info',
      title: plural(input.openTasks!, 'Aufgabe zu Eintritt oder Austritt wartet', 'Aufgaben zu Eintritt oder Austritt warten'),
      subtitle: 'Aufgaben',
      link: '/tasks',
    });
  }
  if ((input.openQuiz ?? 0) > 0) {
    const overdue = (input.overdueQuiz ?? 0) > 0;
    tasks.push({
      id: 'quiz',
      tone: overdue ? 'danger' : 'info',
      title: overdue ? 'Dein Quiz ist überfällig' : 'Dein Quiz wartet auf dich',
      subtitle: 'Quiz',
      link: '/quiz',
    });
  }
  if (input.itCheck && input.itCheck.status !== 'done') {
    const overdue = input.itCheck.status === 'overdue';
    tasks.push({
      id: 'itcheck',
      tone: overdue ? 'danger' : 'info',
      title: overdue ? `Sicherheitscheck für ${input.itCheck.monthName} ist überfällig` : `Sicherheitscheck für ${input.itCheck.monthName} fehlt`,
      subtitle: 'Virenscan, Updates und zwei Screenshots bestätigen',
      link: '/it-check',
    });
  }
  if ((input.unread ?? 0) > 0) {
    tasks.push({
      id: 'unread',
      tone: 'info',
      title: plural(input.unread!, 'ungelesene Mitteilung', 'ungelesene Mitteilungen'),
      subtitle: 'Mitteilungen',
      link: '/notifications',
    });
  }
  return tasks.length > 0 ? tasks : [{ id: 'done', tone: 'ok', title: 'Alles erledigt', subtitle: 'Keine offenen Aufgaben' }];
}

export interface Appointment {
  id: string;
  month: string;
  day: number;
  title: string;
  detail: string;
  note: string;
  /** When it starts (ISO, date or moment): vacation and office hours are sorted together by it. */
  when: string;
}

const MONTHS = ['JAN', 'FEB', 'MÄR', 'APR', 'MAI', 'JUN', 'JUL', 'AUG', 'SEP', 'OKT', 'NOV', 'DEZ'];

/** Vacation that is running or still to come (requested or approved), soonest first. `today` is an ISO date. */
export function upcomingAppointments(absences: readonly Absence[], today: string, limit = 3): Appointment[] {
  return absences
    .filter((a) => a.type === 'Vacation' && (a.status === 'Approved' || a.status === 'Requested') && a.to !== null && a.to >= today)
    .sort((a, b) => a.from.localeCompare(b.from))
    .slice(0, limit)
    .map((a) => {
      const [, month, day] = a.from.split('-').map(Number);
      return { id: a.id, month: MONTHS[month - 1], day, title: 'Urlaub', detail: formatPeriod(a.from, a.to), note: statusLabel(a.status), when: a.from };
    });
}

/** Confirmed office hours (asked for or confirmed by the person) as appointments; ones that are over (before `now`) are left out. */
export function officeHourAppointments(items: readonly Upcoming[], now: Date): Appointment[] {
  return items
    .filter((u) => new Date(u.end).getTime() >= now.getTime())
    .map((u) => {
      const [, month, day] = localDate(u.start).split('-').map(Number);
      return {
        id: u.id,
        month: MONTHS[month - 1],
        day,
        title: `Sprechstunde ${u.departmentName}: ${u.topicName}`,
        detail: `${dateTimeLabel(u.start)} · telefonisch`,
        note: u.role === 'confirmer' ? `Du hast bestätigt: ${u.otherName}, Rückruf unter ${u.callbackNumber}` : `Bestätigt von ${u.otherName}, du wirst angerufen`,
        when: localDate(u.start) + 'T' + new Date(u.start).toTimeString().slice(0, 5),
      };
    });
}

/** The next appointments of all kinds, soonest first. */
export function nextAppointments(...lists: Appointment[][]): Appointment[] {
  return lists
    .flat()
    .sort((a, b) => a.when.localeCompare(b.when))
    .slice(0, 4);
}
