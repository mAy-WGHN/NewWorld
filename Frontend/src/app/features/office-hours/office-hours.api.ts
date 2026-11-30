import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom, map } from 'rxjs';
import { ConfigService } from '../../core/config';

export interface OfferTopic {
  id: string;
  name: string;
}

export interface Offer {
  id: string;
  name: string;
  topics: OfferTopic[];
}

export interface Slot {
  ruleId: string;
  start: string;
  end: string;
  requestedByMe: boolean;
}

export type RequestStatus = 'requested' | 'confirmed' | 'declined' | 'cancelled';

/** A request as the person who asked sees it. */
export interface MyRequest {
  id: string;
  departmentId: string;
  departmentName: string;
  topicId: string;
  topicName: string;
  start: string;
  end: string;
  status: RequestStatus;
  confirmedByName: string | null;
  decisionReason: string | null;
  note: string;
  callbackNumber: string;
  canCancel: boolean;
  outlookLink: string;
}

export interface TeamRequest {
  id: string;
  topicId: string;
  topicName: string;
  start: string;
  end: string;
  status: RequestStatus;
  requesterId: string;
  requesterName: string;
  note: string;
  callbackNumber: string;
  confirmedBy: string | null;
  confirmedByName: string | null;
  decisionReason: string | null;
  canAnswer: boolean;
}

export interface Away {
  id: string;
  employeeId: string;
  name: string;
  from: string;
  to: string;
  topicId: string | null;
  topicName: string | null;
}

/** A confirmed appointment of the person: `role` says whether they asked for it or confirmed it; `otherName` is the other person. */
export interface Upcoming {
  id: string;
  start: string;
  end: string;
  departmentName: string;
  topicName: string;
  role: 'requester' | 'confirmer';
  otherName: string;
  callbackNumber: string;
  outlookLink: string;
}

/** One day of one rule in the month view of the team. */
export interface Occurrence {
  ruleId: string;
  topicId: string;
  topicName: string;
  date: string;
  startTime: string;
  endTime: string;
  cancelled: boolean;
  requested: number;
  confirmed: number;
}

export interface TeamCalendar {
  requests: TeamRequest[];
  away: Away[];
}

export interface TeamTopic {
  id: string;
  name: string;
  isActive: boolean;
  iAnswer: boolean;
}

export interface Team {
  id: string;
  name: string;
  topics: TeamTopic[];
  members: { id: string; name: string }[];
}

export type Frequency = 'none' | 'daily' | 'weekly' | 'monthly';
export type MonthlyModeName = 'dayofmonth' | 'nthweekday' | 'lastday';

export interface Rule {
  id: string;
  topicId: string;
  topicName: string;
  createdByName: string;
  startDate: string;
  startTime: string;
  endTime: string;
  slotMinutes: number;
  frequency: Frequency;
  interval: number;
  weekdays: number[];
  mode: string;
  day: number;
  nth: number;
  weekday: number;
  until: string | null;
  count: number | null;
  isActive: boolean;
  cancelledDates: string[];
}

export interface RuleDraft {
  id: string | null;
  topicId: string;
  startDate: string;
  startTime: string;
  endTime: string;
  slotMinutes: number;
  frequency: Frequency;
  interval: number;
  weekdays: number[];
  mode: MonthlyModeName;
  day: number;
  nth: number;
  weekday: number;
  end: 'never' | 'until' | 'count';
  until: string;
  count: number;
}

export interface AdminTopic {
  id: string;
  name: string;
  isActive: boolean;
  persons: { id: string; name: string }[];
}

export interface AdminDepartment {
  id: string;
  name: string;
  roleName: string;
  isActive: boolean;
  teamSize: number;
  topics: AdminTopic[];
}

export interface AdminRole {
  name: string;
  members: number;
}

export interface OfficePerson {
  employeeId: string;
  name: string;
  personnelNumber?: string;
}

interface Envelope<T> {
  success: boolean;
  data: T;
}

/** The office hours of the portal service (`/api/office-hours`); answers come wrapped as `{success, data}`. Errors are left to the caller. */
@Injectable({ providedIn: 'root' })
export class OfficeHoursApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  private url(path: string): string {
    return this.config.url('portal', `/api/office-hours${path}`);
  }

  private get<T>(path: string, params?: HttpParams): Promise<T> {
    return firstValueFrom(this.http.get<Envelope<T>>(this.url(path), { params }).pipe(map((a) => a.data)));
  }

  private post<T>(path: string, body: unknown = {}): Promise<T> {
    return firstValueFrom(this.http.post<Envelope<T>>(this.url(path), body).pipe(map((a) => a.data)));
  }

  private put<T>(path: string, body: unknown): Promise<T> {
    return firstValueFrom(this.http.put<Envelope<T>>(this.url(path), body).pipe(map((a) => a.data)));
  }

  private remove(path: string): Promise<unknown> {
    return firstValueFrom(this.http.delete(this.url(path)));
  }

  // ---------------------------------------------------------------- asking
  offers(): Promise<Offer[]> {
    return this.get<Offer[]>('/departments');
  }

  slots(departmentId: string, topicId: string, from: string, to: string): Promise<Slot[]> {
    return this.get<Slot[]>('/slots', new HttpParams().set('departmentId', departmentId).set('topicId', topicId).set('from', from).set('to', to));
  }

  ask(body: { departmentId: string; topicId: string; ruleId: string; start: string; note: string; callbackNumber: string }): Promise<MyRequest> {
    return this.post<MyRequest>('/requests', body);
  }

  myRequests(): Promise<MyRequest[]> {
    return this.get<MyRequest[]>('/my-requests');
  }

  /** The next confirmed appointments of the person (asked for or confirmed), for the start page. */
  upcoming(): Promise<Upcoming[]> {
    return this.get<Upcoming[]>('/upcoming');
  }

  /** The days the office hours of a department take place (month view of the team). */
  occurrences(departmentId: string, from: string, to: string): Promise<Occurrence[]> {
    return this.get<Occurrence[]>(`/team/${departmentId}/occurrences`, new HttpParams().set('from', from).set('to', to));
  }

  cancel(id: string, reason = ''): Promise<unknown> {
    return firstValueFrom(this.http.post(this.url(`/requests/${id}/cancel`), { reason: reason.trim() || null }));
  }

  /** The calendar file of an appointment (the request carries the sign-in, so it is loaded here and handed to the browser). */
  ics(id: string): Promise<Blob> {
    return firstValueFrom(this.http.get(this.url(`/requests/${id}/ics`), { responseType: 'blob' }));
  }

  // ---------------------------------------------------------------- team
  teams(): Promise<Team[]> {
    return this.get<Team[]>('/team');
  }

  calendar(departmentId: string, from: string, to: string): Promise<TeamCalendar> {
    return this.get<TeamCalendar>(`/team/${departmentId}/calendar`, new HttpParams().set('from', from).set('to', to));
  }

  teamRequests(departmentId: string): Promise<TeamRequest[]> {
    return this.get<TeamRequest[]>(`/team/${departmentId}/requests`);
  }

  confirm(id: string): Promise<unknown> {
    return firstValueFrom(this.http.post(this.url(`/team/requests/${id}/confirm`), {}));
  }

  decline(id: string, reason = ''): Promise<unknown> {
    return firstValueFrom(this.http.post(this.url(`/team/requests/${id}/decline`), { reason: reason.trim() || null }));
  }

  rules(departmentId: string): Promise<Rule[]> {
    return this.get<Rule[]>(`/team/${departmentId}/rules`);
  }

  saveRule(departmentId: string, draft: RuleDraft): Promise<unknown> {
    const body = {
      topicId: draft.topicId,
      startDate: draft.startDate,
      startTime: draft.startTime,
      endTime: draft.endTime,
      slotMinutes: draft.slotMinutes,
      frequency: draft.frequency,
      interval: draft.interval,
      weekdays: draft.frequency === 'weekly' ? draft.weekdays : [],
      mode: draft.frequency === 'monthly' ? draft.mode : null,
      day: draft.day,
      nth: draft.nth,
      weekday: draft.weekday,
      until: draft.frequency !== 'none' && draft.end === 'until' ? draft.until : null,
      count: draft.frequency !== 'none' && draft.end === 'count' ? draft.count : null,
    };
    return draft.id ? this.put(`/team/${departmentId}/rules/${draft.id}`, body) : this.post(`/team/${departmentId}/rules`, body);
  }

  deleteRule(departmentId: string, id: string): Promise<unknown> {
    return this.remove(`/team/${departmentId}/rules/${id}`);
  }

  cancelDate(departmentId: string, ruleId: string, date: string): Promise<unknown> {
    return firstValueFrom(this.http.post(this.url(`/team/${departmentId}/rules/${ruleId}/cancel-date`), { date }));
  }

  restoreDate(departmentId: string, ruleId: string, date: string): Promise<unknown> {
    return this.remove(`/team/${departmentId}/rules/${ruleId}/cancel-date/${date}`);
  }

  myAway(): Promise<Away[]> {
    return this.get<Away[]>('/away');
  }

  addAway(from: string, to: string, topicId: string | null): Promise<unknown> {
    return this.post('/away', { from, to, topicId });
  }

  deleteAway(id: string): Promise<unknown> {
    return this.remove(`/away/${id}`);
  }

  // ---------------------------------------------------------------- administration
  adminRoles(): Promise<AdminRole[]> {
    return this.get<AdminRole[]>('/admin/roles');
  }

  adminDepartments(): Promise<AdminDepartment[]> {
    return this.get<AdminDepartment[]>('/admin/departments');
  }

  saveDepartment(id: string | null, name: string, roleName: string, isActive: boolean): Promise<AdminDepartment> {
    const body = { name: name.trim(), roleName, isActive };
    return id ? this.put(`/admin/departments/${id}`, body) : this.post('/admin/departments', body);
  }

  saveTopic(departmentId: string, topicId: string | null, name: string, isActive: boolean, personIds: string[]): Promise<AdminDepartment> {
    const body = { name: name.trim(), isActive, personIds };
    return topicId ? this.put(`/admin/topics/${topicId}`, body) : this.post(`/admin/departments/${departmentId}/topics`, body);
  }

  /** The people for the topics (name search in the copy of the employees of the portal). */
  people(query: string): Promise<OfficePerson[]> {
    return firstValueFrom(
      this.http
        .get<Envelope<{ employeeId: string; name: string; personnelNumber: string }[]>>(this.url('/admin/people'), { params: new HttpParams().set('query', query) })
        .pipe(map((a) => a.data)),
    );
  }
}

// ---------------------------------------------------------------- texts and helpers

const STATUS: Record<RequestStatus, string> = { requested: 'Angefragt', confirmed: 'Bestätigt', declined: 'Abgelehnt', cancelled: 'Storniert' };

export const statusLabel = (status: string): string => STATUS[status as RequestStatus] ?? status;

export const WEEKDAYS: { value: number; label: string; short: string }[] = [
  { value: 1, label: 'Montag', short: 'Mo' },
  { value: 2, label: 'Dienstag', short: 'Di' },
  { value: 3, label: 'Mittwoch', short: 'Mi' },
  { value: 4, label: 'Donnerstag', short: 'Do' },
  { value: 5, label: 'Freitag', short: 'Fr' },
  { value: 6, label: 'Samstag', short: 'Sa' },
  { value: 0, label: 'Sonntag', short: 'So' },
];

export function formatDate(iso: string): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(iso);
  return match ? `${match[3]}.${match[2]}.${match[1]}` : iso;
}

/** "Di, 27.10.2026" (the weekday of a calendar date). */
export function dayLabel(iso: string): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(iso);
  if (!match) {
    return iso;
  }
  const weekday = WEEKDAYS.find((w) => w.value === new Date(Date.UTC(+match[1], +match[2] - 1, +match[3])).getUTCDay())!;
  return `${weekday.short}, ${match[3]}.${match[2]}.${match[1]}`;
}

/** The local date (`yyyy-MM-dd`) of a moment, in the time zone of the browser. */
export function localDate(moment: string | Date): string {
  const d = typeof moment === 'string' ? new Date(moment) : moment;
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

export function timeLabel(moment: string): string {
  const d = new Date(moment);
  return Number.isNaN(d.getTime()) ? moment : d.toLocaleTimeString('de-DE', { hour: '2-digit', minute: '2-digit' });
}

export function dateTimeLabel(moment: string): string {
  return `${dayLabel(localDate(moment))}, ${timeLabel(moment)} Uhr`;
}

/** A plain sentence for a rule, for the list of the team ("jeden zweiten Dienstag, 13:00 bis 14:00"). */
export function ruleText(r: Pick<Rule, 'frequency' | 'interval' | 'weekdays' | 'mode' | 'day' | 'nth' | 'weekday' | 'startDate' | 'startTime' | 'endTime' | 'until' | 'count'>): string {
  const day = (n: number) => WEEKDAYS.find((w) => w.value === n)?.label ?? '';
  const every = r.interval === 1 ? 'jede' : `alle ${r.interval}`;
  let what: string;
  switch (r.frequency) {
    case 'daily':
      what = r.interval === 1 ? 'täglich' : `alle ${r.interval} Tage`;
      break;
    case 'weekly':
      what = `${r.interval === 1 ? 'jede Woche' : `alle ${r.interval} Wochen`} ${r.weekdays.length ? 'am ' + r.weekdays.map((w) => day(w)).join(', ') : ''}`.trim();
      break;
    case 'monthly':
      what =
        r.mode === 'lastday'
          ? `${every === 'jede' ? 'jeden' : every} Monat am letzten Tag`
          : r.mode === 'nthweekday'
            ? `${r.interval === 1 ? 'jeden Monat' : `alle ${r.interval} Monate`} am ${r.nth === 5 ? 'letzten' : r.nth + '.'} ${day(r.weekday)}`
            : `${r.interval === 1 ? 'jeden Monat' : `alle ${r.interval} Monate`} am ${r.day}.`;
      break;
    default:
      what = `einmalig am ${formatDate(r.startDate)}`;
  }
  const end = r.until ? `, bis ${formatDate(r.until)}` : r.count ? `, ${r.count} Termine` : '';
  return `${what}, ${r.startTime} bis ${r.endTime} Uhr${r.frequency !== 'none' ? `, ab ${formatDate(r.startDate)}` : ''}${end}`;
}

/** The first problem of a request before the service says it, or `null`. */
export function requestProblem(note: string, callback: string): string | null {
  if (!note.trim()) {
    return 'Bitte kurz das Anliegen beschreiben.';
  }
  if (!/^[0-9+()/ \-]{5,40}$/.test(callback.trim())) {
    return 'Bitte eine Rückrufnummer angeben (Ziffern, Leerzeichen, + und Bindestriche).';
  }
  return null;
}

export { envelopeProblem as officeHoursError } from '../../shared/wghn/problem';
