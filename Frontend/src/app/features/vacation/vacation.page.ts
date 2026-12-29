import { Component, computed, inject, signal } from '@angular/core';
import { todayIso } from '../../core/dates';
import { AuthService } from '../../core/auth/auth.service';
import { PAGE_UI } from '../../shared/wghn/material';
import { Absence, formatPeriod, problemTitle, validatePeriod } from '../absences/absence-models';
import { AbsencesApi } from '../absences/absences.api';
import { BcRequest, BcVacationApi, OwnVacation, REFUSALS, requestRefusal } from './bc-vacation.api';
import { VacationCalendar } from './vacation-calendar';
import { Holiday } from './vacation-calendar-models';

const STATUS: Record<BcRequest['status'], string> = {
  requested: 'Wartet auf Genehmigung',
  supervisorApproved: 'Wartet auf die Personalabteilung',
  approved: 'Genehmigt',
  rejected: 'Abgelehnt',
};

/**
 * "Mein Urlaub": account and requests come from BC (the same as in the HR tool), a request is filed there. Approving stays in the HR tool;
 * BC offers no withdrawal here.
 */
@Component({
  selector: 'app-vacation',
  imports: [VacationCalendar, ...PAGE_UI],
  templateUrl: './vacation.page.html',
})
export class VacationPage {
  private readonly api = inject(BcVacationApi);
  private readonly absencesApi = inject(AbsencesApi);
  private readonly auth = inject(AuthService);

  // What the person may do; the service checks again with every call.
  protected readonly canCreate = computed(() => this.auth.privileges().has('absence:create-own'));

  protected readonly vacation = signal<OwnVacation | null>(null);
  protected readonly loaded = signal(false);
  protected readonly loadError = signal<string | null>(null);

  protected readonly holidays = signal<Holiday[]>([]);
  private readonly holidayYears = new Set<number>();

  /** The requests in the shape the calendar draws. */
  protected readonly absences = computed<Absence[]>(() =>
    (this.vacation()?.requests ?? []).map((r) => ({
      id: `${r.from}-${r.to}-${r.status}`,
      employeeId: '',
      type: 'Vacation',
      status: r.status === 'approved' ? 'Approved' : r.status === 'rejected' ? 'Rejected' : 'Requested',
      from: r.from,
      to: r.to,
      certificateStatus: null,
      certifiedThrough: null,
    })),
  );

  /** The month the calendar shows (first and last day); the list under it holds the requests that touch it. */
  protected readonly month = signal<{ from: string; to: string } | null>(null);
  protected readonly monthRequests = computed(() => {
    const month = this.month();
    return (this.vacation()?.requests ?? [])
      .filter((r) => month === null || (r.from <= month.to && r.to >= month.from))
      .sort((a, b) => Number(b.status === 'requested') - Number(a.status === 'requested') || a.from.localeCompare(b.from));
  });

  protected readonly year = todayIso().slice(0, 4);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly status = signal<string | null>(null);

  protected readonly requesting = signal(false);
  protected readonly from = signal('');
  protected readonly to = signal('');

  // Plain functions for the template.
  protected readonly formatPeriod = formatPeriod;
  protected readonly statusText = (status: BcRequest['status']): string => STATUS[status] ?? status;

  constructor() {
    void this.load();
  }

  /** The calendar shows these days: load the holidays of the years they lie in (each year once; a failure only means no marks). */
  protected async showDays(range: { from: string; to: string }): Promise<void> {
    for (let year = Number(range.from.slice(0, 4)); year <= Number(range.to.slice(0, 4)); year++) {
      if (this.holidayYears.has(year)) {
        continue;
      }
      this.holidayYears.add(year);
      try {
        const found = await this.absencesApi.holidays(`${year}-01-01`, `${year}-12-31`);
        this.holidays.update((known) => [...known, ...found]);
      } catch {
        this.holidayYears.delete(year);
      }
    }
  }

  protected set(target: { set(value: string): void }, event: Event): void {
    target.set((event.target as HTMLInputElement).value);
  }

  protected toggleRequest(): void {
    this.requesting.update((open) => !open);
    this.error.set(null);
    this.status.set(null);
  }

  protected async request(event: Event): Promise<void> {
    event.preventDefault();
    const problem = validatePeriod(this.from(), this.to(), true);
    if (problem) {
      this.error.set(problem);
      return;
    }
    if (await this.send(this.from(), this.to())) {
      this.requesting.set(false);
      this.from.set('');
      this.to.set('');
    }
  }

  /** A period picked in the calendar: the same request as the form. */
  protected async requestRange(range: { from: string; to: string }): Promise<void> {
    await this.send(range.from, range.to);
  }

  /** Files the request and reloads in every case: after an unclear outcome the list shows whether it arrived. */
  private async send(from: string, to: string): Promise<boolean> {
    if (this.busy()) {
      return false;
    }
    this.busy.set(true);
    this.error.set(null);
    this.status.set(null);
    let sent = false;
    try {
      await this.api.request(from, to);
      sent = true;
      this.status.set('Urlaub beantragt.');
    } catch (error) {
      this.error.set(requestRefusal(problemTitle(error)));
    }
    await this.load();
    this.busy.set(false);
    return sent;
  }

  private async load(): Promise<void> {
    try {
      this.vacation.set(await this.api.own());
      this.loadError.set(null);
    } catch (error) {
      this.vacation.set(null);
      this.loadError.set(problemTitle(error) === 'UnknownPerson' ? REFUSALS['UnknownPerson'] : 'Der Urlaub kann gerade nicht aus BC geladen werden.');
    } finally {
      this.loaded.set(true);
    }
  }
}
