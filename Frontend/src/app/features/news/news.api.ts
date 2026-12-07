import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom, map } from 'rxjs';
import { ConfigService } from '../../core/config';
import { FaqDoc } from '../faq/faq-models';

/** The three couriers: one day, one calendar week (Monday to Sunday), one month. */
export type NewsScope = 'day' | 'week' | 'month';

export const SCOPES: { id: NewsScope; label: string }[] = [
  { id: 'day', label: 'Tageskurier' },
  { id: 'week', label: 'Wochenkurier' },
  { id: 'month', label: 'Monatskurier' },
];

export interface NewsPost {
  id: string;
  title: string;
  content: FaqDoc | null;
  scope: NewsScope;
  periodStart: string;
  periodEnd: string;
  important: boolean;
  status: 'draft' | 'published';
  authorName: string;
  publishedAt: string | null;
  updatedAt: string;
  read: boolean;
  canEdit: boolean;
}

/** The posts of one period; `begun` is false when the period lies in the future (nothing is shown yet). */
export interface NewsPeriod {
  scope: NewsScope;
  start: string;
  end: string;
  begun: boolean;
  posts: NewsPost[];
}

export interface NewsUnread {
  day: number;
  week: number;
  month: number;
  total: number;
}

/** One person in the confirmation list: `acknowledgedAt` is the "Verstanden", `readAt` when they only saw the post. */
export interface NewsAcknowledgement {
  employeeId: string;
  name: string;
  personnelNumber: string;
  store: string | null;
  acknowledgedAt: string | null;
  readAt: string | null;
}

export interface NewsAcknowledgements {
  postId: string;
  title: string;
  publishedAt: string | null;
  total: number;
  acknowledged: number;
  people: NewsAcknowledgement[];
}

/** An important post in the statistics: how many of the expected people have confirmed it. */
export interface NewsStatisticItem {
  id: string;
  title: string;
  scope: NewsScope;
  periodStart: string;
  periodEnd: string;
  publishedAt: string | null;
  authorName: string;
  total: number;
  acknowledged: number;
}

/** What the author edits. `date` is any day of the period (the service takes the Monday or the first of the month from it). */
export interface NewsDraft {
  id: string | null;
  title: string;
  content: FaqDoc;
  scope: NewsScope;
  date: string;
  important: boolean;
}

interface Envelope<T> {
  success: boolean;
  data: T;
}

@Injectable({ providedIn: 'root' })
export class NewsApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  private url(path: string): string {
    return this.config.url('portal', `/api/news${path}`);
  }

  period(scope: NewsScope, date: string): Promise<NewsPeriod> {
    return firstValueFrom(this.http.get<Envelope<NewsPeriod>>(this.url(`?scope=${scope}&date=${date}`)).pipe(map((a) => a.data)));
  }

  unread(): Promise<NewsUnread> {
    return firstValueFrom(this.http.get<Envelope<NewsUnread>>(this.url('/unread')).pipe(map((a) => a.data)));
  }

  markRead(ids: string[]): Promise<unknown> {
    return firstValueFrom(this.http.post(this.url('/read'), { ids }));
  }

  /** "Verstanden" on an important post: the confirmation the author sees (seeing the post is not one). */
  acknowledge(id: string): Promise<unknown> {
    return firstValueFrom(this.http.post(this.url(`/${id}/acknowledge`), {}));
  }

  /** The released important posts with how many confirmed (statistics privilege). */
  statistics(): Promise<NewsStatisticItem[]> {
    return firstValueFrom(this.http.get<Envelope<NewsStatisticItem[]>>(this.url('/statistics')).pipe(map((a) => a.data)));
  }

  /** Who confirmed an important post and who has not (statistics privilege). */
  acknowledgements(id: string): Promise<NewsAcknowledgements> {
    return firstValueFrom(this.http.get<Envelope<NewsAcknowledgements>>(this.url(`/${id}/acknowledgements`)).pipe(map((a) => a.data)));
  }

  mine(): Promise<NewsPost[]> {
    return firstValueFrom(this.http.get<Envelope<NewsPost[]>>(this.url('/mine')).pipe(map((a) => a.data)));
  }

  save(draft: NewsDraft): Promise<NewsPost> {
    const body = { title: draft.title.trim(), content: draft.content, scope: draft.scope, date: draft.date, important: draft.important };
    const call = draft.id ? this.http.put<Envelope<NewsPost>>(this.url(`/${draft.id}`), body) : this.http.post<Envelope<NewsPost>>(this.url(''), body);
    return firstValueFrom(call.pipe(map((a) => a.data)));
  }

  /** Releases to everybody; `confirmed` is the answer to "Wirklich an alle freigeben?", `notify` tells everybody (without content). */
  publish(id: string, notify: boolean): Promise<NewsPost> {
    return firstValueFrom(this.http.post<Envelope<NewsPost>>(this.url(`/${id}/publish`), { confirmed: true, notify }).pipe(map((a) => a.data)));
  }

  withdraw(id: string): Promise<NewsPost> {
    return firstValueFrom(this.http.post<Envelope<NewsPost>>(this.url(`/${id}/withdraw`), {}).pipe(map((a) => a.data)));
  }

  remove(id: string): Promise<unknown> {
    return firstValueFrom(this.http.delete(this.url(`/${id}`)));
  }
}

/** The number of unread posts of the running periods, kept in one place for the navigation, the start page and the courier itself. */
@Injectable({ providedIn: 'root' })
export class NewsUnreadService {
  private readonly api = inject(NewsApi);
  readonly counts = signal<NewsUnread>({ day: 0, week: 0, month: 0, total: 0 });

  /** Asks again; a failure (no right, offline) only means no marks. */
  async refresh(): Promise<void> {
    try {
      this.counts.set(await this.api.unread());
    } catch {
      this.counts.set({ day: 0, week: 0, month: 0, total: 0 });
    }
  }
}

// ---------------------------------------------------------------- dates (plain calendar dates, no time zone involved)

const MONTHS = ['Januar', 'Februar', 'März', 'April', 'Mai', 'Juni', 'Juli', 'August', 'September', 'Oktober', 'November', 'Dezember'];
const WEEKDAYS = ['Sonntag', 'Montag', 'Dienstag', 'Mittwoch', 'Donnerstag', 'Freitag', 'Samstag'];

const parts = (iso: string): [number, number, number] => {
  const [y, m, d] = iso.split('-').map(Number);
  return [y, m, d];
};
const iso = (d: Date): string => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
const local = (isoDate: string): Date => {
  const [y, m, d] = parts(isoDate);
  return new Date(y, m - 1, d);
};

export const formatDay = (isoDate: string): string => {
  const [y, m, d] = parts(isoDate);
  return `${String(d).padStart(2, '0')}.${String(m).padStart(2, '0')}.${y}`;
};

/** The first day of the period a date lies in (the day, the Monday, the first of the month). */
export function periodStart(scope: NewsScope, isoDate: string): string {
  const d = local(isoDate);
  if (scope === 'week') {
    d.setDate(d.getDate() - ((d.getDay() + 6) % 7));
  } else if (scope === 'month') {
    d.setDate(1);
  }
  return iso(d);
}

/** The period before or after (`delta` -1 or 1) the one a date lies in, as its first day. */
export function shiftPeriod(scope: NewsScope, isoDate: string, delta: number): string {
  const d = local(periodStart(scope, isoDate));
  if (scope === 'day') {
    d.setDate(d.getDate() + delta);
  } else if (scope === 'week') {
    d.setDate(d.getDate() + 7 * delta);
  } else {
    d.setMonth(d.getMonth() + delta);
  }
  return iso(d);
}

/** ISO calendar week number (the week with the first Thursday of the year is week 1). */
export function weekNumber(isoDate: string): number {
  const d = local(isoDate);
  d.setDate(d.getDate() + 3 - ((d.getDay() + 6) % 7)); // the Thursday of this week
  const firstThursday = new Date(d.getFullYear(), 0, 4);
  return 1 + Math.round(((d.getTime() - firstThursday.getTime()) / 86_400_000 - 3 + ((firstThursday.getDay() + 6) % 7)) / 7);
}

/** "Freitag, 23.10.2026", "KW 43 · 19.10. bis 25.10.2026" or "Oktober 2026". */
export function periodLabel(scope: NewsScope, start: string, end: string): string {
  const [y, m, d] = parts(start);
  if (scope === 'day') {
    return `${WEEKDAYS[local(start).getDay()]}, ${formatDay(start)}`;
  }
  if (scope === 'month') {
    return `${MONTHS[m - 1]} ${y}`;
  }
  return `KW ${weekNumber(start)} · ${String(d).padStart(2, '0')}.${String(m).padStart(2, '0')}. bis ${formatDay(end)}`;
}

export const scopeLabel = (scope: NewsScope): string => SCOPES.find((s) => s.id === scope)?.label ?? scope;
