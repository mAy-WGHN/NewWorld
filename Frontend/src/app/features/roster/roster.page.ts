import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { ConfigService } from '../../core/config';
import { ProfileService } from '../../core/profile.service';
import { PAGE_UI } from '../../shared/wghn/material';
import { problemTitle } from '../absences/absence-models';
import { StoreOption, dayColumns, formatDate, todayIso } from '../team-absences/team-absences-models';
import { TeamAbsencesApi } from '../team-absences/team-absences.api';
import { MixedRosterApi, MixedRosterPerson } from './mixed-roster.api';
import { RosterEntry, addDays, calendarWeek, formatHours, mondayOf, rosterRows, shiftTime } from './roster-models';

const ERRORS: Record<string, string> = {
  NoWorkLocation: 'In Business Central ist dieser Filiale kein Arbeitsort zugeordnet. Deshalb lässt sich ihr Dienstplan nicht anzeigen.',
  UnknownMixedRoster: 'Diesen Mischplan gibt es nicht mehr.',
  BcUnavailable: 'Business Central ist gerade nicht erreichbar. Bitte versuche es später noch einmal.',
};

/**
 * "Dienstplan": the released roster of a store per week, only to look at. Business Central leads it, the service reads it at every call and
 * decides who may see which store (`schedule:read`). Absent people are only "Abwesend". With `schedule:read-mixed` the mixed rosters (people of
 * any stores, for example the relief staff) can be chosen as well; then every shift names its store.
 */
@Component({
  selector: 'app-roster',
  imports: [...PAGE_UI],
  template: `
    <wghn-page-head title="Dienstplan"></wghn-page-head>

    @if (loaded() && !selected() && !error()) {
      <p class="m-0 text-sm text-on-surface-variant" data-testid="no-stores">Für dich ist kein Dienstplan freigegeben.</p>
    }
    @if (selected()) {
      <div class="mb-3 flex flex-wrap items-end gap-3">
        <div class="flex flex-col gap-1">
          <label class="text-sm font-medium" for="roster-store">{{ mixed().length > 0 ? 'Filiale oder Mischplan' : 'Filiale' }}</label>
          <select id="roster-store" class="rounded-lg border border-outline bg-surface px-2 py-2" data-testid="store" (change)="choose($event)">
            @if (mixed().length > 0) {
              <optgroup label="Mischpläne">
                @for (m of mixed(); track m.id) {
                  <option [value]="m.id" [selected]="m.id === selected()!.id">{{ m.name }}</option>
                }
              </optgroup>
              @if (stores().length > 0) {
                <optgroup label="Filialen">
                  @for (s of stores(); track s.id) {
                    <option [value]="s.id" [selected]="s.id === selected()!.id">{{ s.name }}</option>
                  }
                </optgroup>
              }
            } @else {
              @for (s of stores(); track s.id) {
                <option [value]="s.id" [selected]="s.id === selected()!.id">{{ s.name }}</option>
              }
            }
          </select>
        </div>
        <div class="flex flex-wrap items-center gap-2" role="group" aria-label="Woche">
          <button mat-stroked-button type="button" data-action="previous" aria-label="Vorherige Woche" (click)="step(-7)">‹</button>
          <strong class="min-w-56 text-center" data-testid="week" aria-live="polite">{{ title() }}</strong>
          <button mat-stroked-button type="button" data-action="next" aria-label="Nächste Woche" (click)="step(7)">›</button>
          <button mat-stroked-button type="button" data-action="today" (click)="thisWeek()">Heute</button>
        </div>
      </div>
    }

    @if (error(); as message) {
      <wghn-alert class="mb-3" data-testid="load-error">{{ message }}</wghn-alert>
    } @else if (!loaded()) {
      <p class="m-0 text-sm text-on-surface-variant">Der Dienstplan wird geladen …</p>
    } @else if (selected() && rows().length === 0) {
      <p class="m-0 text-sm text-on-surface-variant" data-testid="empty">{{ selected()?.mixed ? 'In diesem Mischplan ist noch niemand ausgewählt.' : 'Für diese Woche ist kein Dienstplan freigegeben.' }}</p>
    }

    @if (rows().length > 0) {
      <div class="overflow-x-auto rounded-xl border border-outline-variant" tabindex="0" role="region" [attr.aria-label]="'Dienstplan ' + title()">
        <table class="w-full border-collapse text-[13px]" data-testid="grid">
          <thead>
            <tr>
              <th scope="col" class="sticky left-0 z-10 min-w-36 bg-surface px-3 py-2 text-left font-medium">Name</th>
              @for (d of days(); track d.iso) {
                <th
                  scope="col"
                  class="min-w-28 px-2 py-2 text-left font-normal"
                  [class.bg-surface-container-high]="d.weekend"
                  [class.!bg-primary-container]="d.iso === today"
                  [attr.aria-current]="d.iso === today ? 'date' : null"
                >
                  <strong>{{ d.weekday }}</strong> {{ formatDate(d.iso).slice(0, 6) }}
                </th>
              }
            </tr>
          </thead>
          <tbody>
            @for (r of rows(); track r.key) {
              <tr class="border-t border-outline-variant" data-testid="row">
                <th scope="row" class="sticky left-0 z-10 bg-surface px-3 py-2 text-left align-top font-medium">
                  {{ r.name }}
                  <div class="text-[12px] font-normal text-on-surface-variant" data-testid="hours">{{ formatHours(r.hours) }}</div>
                </th>
                @for (entries of r.days; track $index) {
                  <td class="border-l border-outline-variant p-1 align-top">
                    @for (e of entries; track $index) {
                      @if (e.unavailable) {
                        <div class="rounded-md bg-surface-container-highest px-2 py-1 text-on-surface-variant" data-testid="absent">Abwesend</div>
                      } @else {
                        <div class="mb-1 rounded-md bg-secondary-container px-2 py-1 text-on-secondary-container" data-testid="shift">
                          <div class="font-medium whitespace-nowrap">{{ shiftTime(e) }}</div>
                          @if (selected()?.mixed) {
                            <div data-testid="location">{{ e.workLocationName ?? e.workLocation }}</div>
                          }
                          @if (e.workRole) {
                            <div class="text-[12px]">{{ e.workRole }}</div>
                          }
                        </div>
                      }
                    }
                  </td>
                }
              </tr>
            }
          </tbody>
        </table>
      </div>
      <p class="mt-2 mb-0 text-[13px] text-on-surface-variant">Freigegebener Stand aus Business Central. Geplant und geändert wird dort.</p>
    }
  `,
})
export class RosterPage {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);
  private readonly auth = inject(AuthService);
  private readonly profile = inject(ProfileService);
  private readonly storesApi = inject(TeamAbsencesApi);
  private readonly mixedApi = inject(MixedRosterApi);

  protected readonly today = todayIso();
  protected readonly monday = signal(mondayOf(this.today));
  protected readonly days = computed(() => dayColumns(this.monday(), addDays(this.monday(), 6)));
  protected readonly title = computed(() => `KW ${calendarWeek(this.monday())}: ${formatDate(this.monday()).slice(0, 6)} – ${formatDate(addDays(this.monday(), 6))}`);

  protected readonly stores = signal<StoreOption[]>([]);
  protected readonly mixed = signal<{ id: string; name: string }[]>([]);
  /** What is shown: a store or a mixed roster. */
  protected readonly selected = signal<{ id: string; mixed: boolean } | null>(null);
  private readonly people = signal<MixedRosterPerson[]>([]);
  private readonly entries = signal<RosterEntry[]>([]);
  protected readonly rows = computed(() => rosterRows(this.entries(), this.days().map((d) => d.iso), this.people()));
  protected readonly loaded = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly formatDate = formatDate;
  protected readonly formatHours = formatHours;
  protected readonly shiftTime = shiftTime;

  constructor() {
    void this.init();
  }

  private async init(): Promise<void> {
    try {
      const grant = this.auth.privileges().get('schedule:read');
      const [all, mixed] = await Promise.all([
        grant ? this.storesApi.stores() : [],
        this.auth.privileges().has('schedule:read-mixed') ? this.mixedApi.list() : [],
      ]);
      const stores = all.filter((s) => grant?.unrestricted || grant?.storeIds.includes(s.id));
      this.stores.set(stores);
      this.mixed.set(mixed);
      const own = this.profile.mainStoreId();
      const first = stores.find((s) => s.id === own) ?? stores[0];
      this.selected.set(first ? { id: first.id, mixed: false } : mixed[0] ? { id: mixed[0].id, mixed: true } : null);
    } catch {
      this.error.set('Die Auswahl der Dienstpläne konnte nicht geladen werden.');
      this.loaded.set(true);
      return;
    }
    await this.load();
  }

  protected async choose(event: Event): Promise<void> {
    const id = (event.target as HTMLSelectElement).value;
    this.selected.set({ id, mixed: this.mixed().some((m) => m.id === id) });
    await this.load();
  }

  protected async step(days: number): Promise<void> {
    this.monday.set(addDays(this.monday(), days));
    await this.load();
  }

  protected async thisWeek(): Promise<void> {
    this.monday.set(mondayOf(todayIso()));
    await this.load();
  }

  private async load(): Promise<void> {
    const selected = this.selected();
    const from = this.monday();
    if (!selected) {
      this.loaded.set(true);
      return;
    }
    // An answer for a store or week that is no longer shown is ignored.
    const current = (): boolean => selected === this.selected() && from === this.monday();
    this.loaded.set(false);
    this.error.set(null);
    this.entries.set([]);
    this.people.set([]);
    try {
      const to = addDays(from, 6);
      const plan = selected.mixed
        ? await this.mixedApi.plan(selected.id, from, to)
        : { people: [], entries: await firstValueFrom(this.http.get<RosterEntry[]>(this.config.url('workforce', `/api/stores/${selected.id}/roster`), { params: { from, to } })) };
      if (current()) {
        this.people.set(plan.people);
        this.entries.set(plan.entries);
      }
    } catch (e) {
      if (current()) {
        this.error.set(ERRORS[problemTitle(e) ?? ''] ?? 'Der Dienstplan konnte nicht geladen werden.');
      }
    } finally {
      if (current()) {
        this.loaded.set(true);
      }
    }
  }
}
