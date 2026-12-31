import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ConfigService } from '../../core/config';
import { GENERIC_PROBLEM } from '../../shared/wghn/problem';
import { problemTitle } from '../absences/absence-models';
import { RosterEntry } from './roster-models';

export const MAX_MIXED_NAME = 60;
export const MAX_MIXED_PEOPLE = 100;

export interface MixedRosterPerson {
  employeeId: string;
  personnelNumber: string | null;
  name: string;
  exitDate: string | null;
}

/** A named selection of people across stores ("Mischplan"), for example the relief staff. */
export interface MixedRoster {
  id: string;
  name: string;
  people: MixedRosterPerson[];
}

const PROBLEMS: Record<string, string> = {
  InvalidName: `Bitte einen Namen mit höchstens ${MAX_MIXED_NAME} Zeichen angeben.`,
  DuplicateName: 'Einen Mischplan mit diesem Namen gibt es schon.',
  TooManyPeople: `Ein Mischplan kann höchstens ${MAX_MIXED_PEOPLE} Personen haben.`,
  UnknownPerson: 'Eine der Personen gibt es nicht mehr. Bitte die Auswahl prüfen.',
  UnknownMixedRoster: 'Diesen Mischplan gibt es nicht mehr.',
};

export const mixedRosterProblem = (error: unknown): string => PROBLEMS[problemTitle(error) ?? ''] ?? GENERIC_PROBLEM;

/** Mixed rosters in Workforce. Errors are left to the caller; see `mixedRosterProblem`. */
@Injectable({ providedIn: 'root' })
export class MixedRosterApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  private url(path = ''): string {
    return this.config.url('workforce', `/api/mixed-rosters${path}`);
  }

  list(): Promise<MixedRoster[]> {
    return firstValueFrom(this.http.get<MixedRoster[]>(this.url()));
  }

  searchPeople(query: string): Promise<MixedRosterPerson[]> {
    return firstValueFrom(this.http.get<MixedRosterPerson[]>(this.url('/people'), { params: { query } }));
  }

  /** Creates one without an id, otherwise changes it. */
  save(id: string | null, name: string, employeeIds: string[]): Promise<MixedRoster> {
    const body = { name, employeeIds };
    return firstValueFrom(id ? this.http.put<MixedRoster>(this.url(`/${id}`), body) : this.http.post<MixedRoster>(this.url(), body));
  }

  remove(id: string): Promise<unknown> {
    return firstValueFrom(this.http.delete(this.url(`/${id}`)));
  }

  plan(id: string, from: string, to: string): Promise<{ people: MixedRosterPerson[]; entries: RosterEntry[] }> {
    return firstValueFrom(this.http.get<{ people: MixedRosterPerson[]; entries: RosterEntry[] }>(this.url(`/${id}/roster`), { params: { from, to } }));
  }
}
