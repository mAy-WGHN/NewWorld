import { Injectable, computed, inject, signal } from '@angular/core';
import { AuthService } from '../../core/auth/auth.service';
import { todayIso } from '../../core/dates';
import { ProfileService } from '../../core/profile.service';
import { AbsencesApi } from '../absences/absences.api';
import { ChecklistApi } from '../checklists/checklist.api';
import { ItCheckApi } from '../it-check/it-check.api';
import { OfficeHoursApi } from '../office-hours/office-hours.api';
import { QuizApi } from '../quiz/quiz.api';
import { TeamAbsencesApi } from '../team-absences/team-absences.api';
import { TrainingsApi } from '../trainings/trainings.api';
import { AGENDA_KINDS, AgendaEntry, AgendaKind, KIND_META, groupEntries, itCheckEntries, officeHourEntries, quizEntries, taskEntries, teamVacationEntries, trainingEntries, vacationEntries } from './agenda-models';

const KEY = 'nw.agenda.hidden';

/** How far ahead the vacation of the team is looked at (days). */
export const TEAM_DAYS = 14;

/** At most so many stores are asked for the team (a person with a wide reach sees their main store). */
const MAX_TEAM_STORES = 3;

/**
 * Which kinds of entries a person switched off for "Meine Termine und Fristen". Kept in this browser only (a convenience per device, like the favorites and the theme):
 * it hides, it does not decide who may see what; the services do that.
 */
@Injectable({ providedIn: 'root' })
export class AgendaPreferences {
  readonly hidden = signal<AgendaKind[]>(this.read());

  isHidden(kind: AgendaKind): boolean {
    return this.hidden().includes(kind);
  }

  toggle(kind: AgendaKind): void {
    this.hidden.update((list) => (list.includes(kind) ? list.filter((k) => k !== kind) : [...list, kind]));
    this.write(this.hidden());
  }

  private read(): AgendaKind[] {
    try {
      const value: unknown = JSON.parse(localStorage.getItem(KEY) ?? '[]');
      return Array.isArray(value) ? value.filter((v): v is AgendaKind => typeof v === 'string' && (AGENDA_KINDS as string[]).includes(v)) : [];
    } catch {
      return [];
    }
  }

  private write(list: AgendaKind[]): void {
    try {
      localStorage.setItem(KEY, JSON.stringify(list));
    } catch {
      // storage blocked: the choice then lasts until the page is closed
    }
  }
}

/**
 * "Meine Termine und Fristen" (decision 61): everything with a date in the future that concerns this person, collected where it lives (the areas keep their data, nothing is
 * copied). Every kind is only asked for with its privilege and a source that fails is left out. The start page and the overview page both use this.
 */
@Injectable({ providedIn: 'root' })
export class AgendaService {
  private readonly auth = inject(AuthService);
  private readonly profile = inject(ProfileService);
  private readonly preferences = inject(AgendaPreferences);
  private readonly absences = inject(AbsencesApi);
  private readonly officeHours = inject(OfficeHoursApi);
  private readonly quiz = inject(QuizApi);
  private readonly trainings = inject(TrainingsApi);
  private readonly itCheck = inject(ItCheckApi);
  private readonly checklists = inject(ChecklistApi);
  private readonly team = inject(TeamAbsencesApi);

  /** Everything that was loaded, before the person's choice. */
  readonly all = signal<AgendaEntry[]>([]);
  readonly loaded = signal(false);

  /** What the person wants to see (kinds switched off are left out). */
  readonly entries = computed(() => this.all().filter((e) => !this.preferences.isHidden(e.kind)));
  readonly groups = computed(() => groupEntries(this.entries(), todayIso()));

  /** The kinds this person can have entries of (their privileges), for the settings. */
  kinds(): AgendaKind[] {
    return AGENDA_KINDS.filter((k) => this.auth.privileges().hasAny(KIND_META[k].requires));
  }

  async load(): Promise<void> {
    const privileges = this.auth.privileges();
    const today = todayIso();
    const now = new Date();
    const can = (kind: AgendaKind) => privileges.hasAny(KIND_META[kind].requires);
    const jobs: Promise<AgendaEntry[]>[] = [
      can('vacation') ? this.absences.list().then((list) => vacationEntries(list, today)) : Promise.resolve([]),
      this.officeHours.upcoming().then((list) => officeHourEntries(list, now)),
      can('quiz') ? this.quiz.mine().then((list) => quizEntries(list, today)) : Promise.resolve([]),
      can('training') ? this.trainings.mine().then((list) => trainingEntries(list, today)) : Promise.resolve([]),
      can('it-check') ? this.itCheck.mine().then((info) => itCheckEntries(info, today)) : Promise.resolve([]),
      this.checklists.myTasks().then((list) => taskEntries(list, today)),
      can('team-vacation') ? this.teamEntries(today) : Promise.resolve([]),
    ];
    const results = await Promise.allSettled(jobs);
    this.all.set(results.flatMap((r) => (r.status === 'fulfilled' ? r.value : [])));
    this.loaded.set(true);
  }

  /** The vacation of the stores in reach (limited reach: those stores, at most a few; a wide reach: the main store) in the next two weeks. */
  private async teamEntries(today: string): Promise<AgendaEntry[]> {
    const reach = ['absence:read-availability', 'absence:read-reason'].map((k) => this.auth.privileges().get(k)).filter((g) => g !== undefined);
    const limited = reach.length > 0 && reach.every((g) => !g!.unrestricted) ? [...new Set(reach.flatMap((g) => g!.storeIds))] : [];
    const stores = (limited.length > 0 ? limited : this.profile.mainStoreId() ? [this.profile.mainStoreId()!] : []).slice(0, MAX_TEAM_STORES);
    const until = new Date(`${today}T12:00:00`);
    until.setDate(until.getDate() + TEAM_DAYS);
    const to = todayIso(until);
    const lists = await Promise.all(stores.map((id) => this.team.store(id, today, to).catch(() => [])));
    return teamVacationEntries(lists.flat(), today, this.auth.employeeId());
  }
}
