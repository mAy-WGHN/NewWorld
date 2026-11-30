import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom, map } from 'rxjs';
import { ConfigService } from '../../core/config';

export type ChecklistKind = 'onboarding' | 'offboarding';
export type ChecklistResponsible = 'group' | 'storemanager';

export interface MyTask {
  itemId: string;
  checklistId: string;
  employeeId: string;
  personName: string;
  kind: ChecklistKind;
  title: string;
  description: string | null;
  dueOn: string;
  overdue: boolean;
}

export interface ChecklistOverview {
  id: string;
  employeeId: string;
  personName: string;
  kind: ChecklistKind;
  referenceDate: string;
  done: number;
  total: number;
  overdue: number;
  /** Open points of the list that the signed-in person (or their group, role, as store manager) is responsible for. */
  teamOpen: number;
}

export interface ChecklistItem {
  id: string;
  position: number;
  title: string;
  description: string | null;
  responsible: ChecklistResponsible;
  responsibleName: string;
  dueOn: string;
  state: 'open' | 'done';
  overdue: boolean;
  doneAt: string | null;
  doneByName: string | null;
  note: string | null;
  /** The point is the signed-in person's or their team's. */
  mine: boolean;
}

export interface ChecklistDetail {
  id: string;
  employeeId: string;
  personName: string;
  kind: ChecklistKind;
  referenceDate: string;
  items: ChecklistItem[];
}

/** A role of Access that people have, with how many. */
export interface ChecklistRole {
  name: string;
  members: number;
}

/** `members` were added by hand, `roleMembers` belong through the role the group follows (`roleName`). */
export interface ChecklistGroup {
  id: string;
  name: string;
  isActive: boolean;
  roleName: string | null;
  members: { id: string; name: string }[];
  roleMembers: { id: string; name: string }[];
}

export interface TemplateItem {
  id: string;
  kind: ChecklistKind;
  position: number;
  title: string;
  description: string | null;
  responsible: ChecklistResponsible;
  groupId: string | null;
  groupName: string | null;
  dueOffsetDays: number;
}

export interface TemplateDraft {
  id: string | null;
  kind: ChecklistKind;
  title: string;
  description: string;
  responsible: ChecklistResponsible;
  groupId: string;
  dueOffsetDays: number;
}

export interface ChecklistPerson {
  employeeId: string;
  name: string;
  personnelNumber: string;
  homeStoreId: string | null;
  entryDate: string | null;
  exitDate: string | null;
}

interface Envelope<T> {
  success: boolean;
  data: T;
}

/** The on- and offboarding lists of the portal service (`/api/checklist`); answers come wrapped as `{success, data}`. */
@Injectable({ providedIn: 'root' })
export class ChecklistApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  private url(path: string): string {
    return this.config.url('portal', `/api/checklist${path}`);
  }

  private get<T>(path: string, params?: HttpParams): Promise<T> {
    return firstValueFrom(this.http.get<Envelope<T>>(this.url(path), { params }).pipe(map((a) => a.data)));
  }

  private send<T>(method: 'post' | 'put', path: string, body: unknown): Promise<T> {
    return firstValueFrom(this.http[method]<Envelope<T>>(this.url(path), body).pipe(map((a) => a.data)));
  }

  myTasks(): Promise<MyTask[]> {
    return this.get<MyTask[]>('/my-tasks');
  }

  complete(itemId: string, note: string): Promise<unknown> {
    return firstValueFrom(this.http.post(this.url(`/items/${itemId}/complete`), { note: note.trim() || null }));
  }

  reopen(itemId: string): Promise<unknown> {
    return firstValueFrom(this.http.post(this.url(`/items/${itemId}/reopen`), {}));
  }

  overview(): Promise<ChecklistOverview[]> {
    return this.get<ChecklistOverview[]>('/overview');
  }

  detail(id: string): Promise<ChecklistDetail> {
    return this.get<ChecklistDetail>(`/${id}`);
  }

  start(employeeId: string, kind: ChecklistKind): Promise<{ id: string }> {
    return this.send('post', '/start', { employeeId, kind });
  }

  people(query: string): Promise<ChecklistPerson[]> {
    return this.get<ChecklistPerson[]>('/people', new HttpParams().set('query', query));
  }

  groups(): Promise<ChecklistGroup[]> {
    return this.get<ChecklistGroup[]>('/groups');
  }

  roles(): Promise<ChecklistRole[]> {
    return this.get<ChecklistRole[]>('/roles');
  }

  saveGroup(id: string | null, name: string, isActive: boolean, memberIds: string[], roleName: string | null = null): Promise<ChecklistGroup> {
    const body = { name: name.trim(), isActive, memberIds, roleName };
    return id ? this.send('put', `/groups/${id}`, body) : this.send('post', '/groups', body);
  }

  template(): Promise<TemplateItem[]> {
    return this.get<TemplateItem[]>('/templates');
  }

  saveTemplateItem(draft: TemplateDraft): Promise<TemplateItem> {
    const body = {
      kind: draft.kind,
      title: draft.title.trim(),
      description: draft.description.trim() || null,
      responsible: draft.responsible,
      groupId: draft.responsible === 'group' ? draft.groupId : null,
      dueOffsetDays: draft.dueOffsetDays,
    };
    return draft.id ? this.send('put', `/templates/${draft.id}`, body) : this.send('post', '/templates', body);
  }

  deleteTemplateItem(id: string): Promise<unknown> {
    return firstValueFrom(this.http.delete(this.url(`/templates/${id}`)));
  }

  settings(): Promise<{ autoFrom: string | null }> {
    return this.get<{ autoFrom: string | null }>('/settings');
  }

  saveSettings(autoFrom: string | null): Promise<{ autoFrom: string | null }> {
    return this.send('put', '/settings', { autoFrom });
  }
}

export const kindLabel = (kind: string): string => (kind === 'onboarding' ? 'Onboarding' : kind === 'offboarding' ? 'Offboarding' : kind);

/** "7 Tage vor", "am Tag", "14 Tage nach" the entry date (onboarding) or the exit date (offboarding). */
export function offsetText(days: number, kind: string): string {
  const what = kind === 'offboarding' ? 'dem Austritt' : 'dem Eintritt';
  if (days === 0) {
    return kind === 'offboarding' ? 'am Austrittstag' : 'am Eintrittstag';
  }
  return `${Math.abs(days)} ${Math.abs(days) === 1 ? 'Tag' : 'Tage'} ${days < 0 ? 'vor' : 'nach'} ${what}`;
}

/** "01.12.26, 09:00" (local time of the browser); a broken value stays as it is. */
export function formatDateTime(iso: string): string {
  const date = new Date(iso);
  return Number.isNaN(date.getTime()) ? iso : date.toLocaleString('de-DE', { day: '2-digit', month: '2-digit', year: '2-digit', hour: '2-digit', minute: '2-digit' });
}

export function formatDate(iso: string): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(iso);
  return match ? `${match[3]}.${match[2]}.${match[1]}` : iso;
}
