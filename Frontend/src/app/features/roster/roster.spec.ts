import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AuthService } from '../../core/auth/auth.service';
import { PrivilegeSet } from '../../core/auth/privileges';
import { ConfigService } from '../../core/config';
import { ProfileService } from '../../core/profile.service';
import { todayIso } from '../team-absences/team-absences-models';
import { TeamAbsencesApi } from '../team-absences/team-absences.api';
import { RosterEntry, addDays, calendarWeek, mondayOf, rosterRows, shiftTime } from './roster-models';
import { RosterPage } from './roster.page';

const entry = (over: Partial<RosterEntry> = {}): RosterEntry => ({
  employeeId: 'e1', name: 'Erika Mustermann', date: '2027-01-04', unavailable: false, start: '08:00:00', end: '16:30:00', endsNextDay: false, hours: 8, workRole: 'Verkauf', workLocation: 'MUS', workLocationName: 'Musterstadt', ...over,
});

describe('roster models', () => {
  it('finds the week across year, leap day and clock change', () => {
    expect(mondayOf('2027-01-03')).toBe('2026-12-28');
    expect(mondayOf('2027-01-04')).toBe('2027-01-04');
    expect(addDays('2028-02-28', 1)).toBe('2028-02-29');
    expect(addDays('2027-03-22', 7)).toBe('2027-03-29');
    expect(addDays('2026-10-19', 7)).toBe('2026-10-26');
    expect([calendarWeek('2027-01-03'), calendarWeek('2027-01-04'), calendarWeek('2024-12-30')]).toEqual([53, 1, 1]);
  });

  it('groups by person, sums only worked hours and marks a shift over midnight', () => {
    const rows = rosterRows([entry(), entry({ date: '2027-01-05', unavailable: true, start: null, end: null, hours: 0 }), entry({ employeeId: null, name: 'Anna', hours: 4 }), entry({ date: '2027-02-01' })], ['2027-01-04', '2027-01-05']);
    expect(rows.map((r) => [r.name, r.hours, r.days.map((d) => d.length)])).toEqual([['Anna', 4, [1, 0]], ['Erika Mustermann', 8, [1, 1]]]);
    expect(shiftTime(entry({ start: '18:00:00', end: '02:00:00', endsNextDay: true }))).toBe('18:00 – 02:00 (Folgetag)');
  });
});

describe('RosterPage', () => {
  let fixture: ComponentFixture<RosterPage>;
  let http: HttpTestingController;
  let root: HTMLElement;
  const monday = mondayOf(todayIso());

  async function create(storeIds: string[], mainStoreId: string | null = 's2', mixed = false): Promise<void> {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ConfigService, useValue: { url: (_: string, path: string) => path } },
        { provide: AuthService, useValue: { privileges: signal(new PrivilegeSet([{ key: 'schedule:read', unrestricted: false, storeIds, employeeIds: [] }, ...(mixed ? [{ key: 'schedule:read-mixed', unrestricted: true, storeIds: [], employeeIds: [] }] : [])])) } },
        { provide: ProfileService, useValue: { mainStoreId: () => mainStoreId } },
        { provide: TeamAbsencesApi, useValue: { stores: () => Promise.resolve([{ id: 's1', name: 'Augsburg' }, { id: 's2', name: 'Ulm' }, { id: 's3', name: 'Kempten' }]) } },
      ],
    });
    fixture = TestBed.createComponent(RosterPage);
    http = TestBed.inject(HttpTestingController);
    root = fixture.nativeElement as HTMLElement;
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
  }

  async function answer(store: string, from: string, body: unknown, status = 200): Promise<void> {
    const request = http.expectOne((r) => r.url === `/api/stores/${store}/roster` && r.params.get('from') === from);
    expect(request.request.params.get('to')).toBe(addDays(from, 6));
    request.flush(body as object, { status, statusText: String(status) });
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
  }

  it('starts with the own store, shows shifts, and absences without a reason', async () => {
    await create(['s1', 's2']);
    await answer('s2', monday, [entry({ date: monday }), entry({ date: addDays(monday, 1), unavailable: true, start: null, end: null, hours: 0, workRole: null })]);

    expect([...root.querySelectorAll('option')].map((o) => o.textContent)).toEqual(['Augsburg', 'Ulm']);
    expect(root.querySelector('[data-testid="shift"]')!.textContent).toContain('08:00 – 16:30');
    expect(root.querySelector('[data-testid="absent"]')!.textContent).toBe('Abwesend');
    expect(root.querySelector('[data-testid="hours"]')!.textContent).toBe('8 Std.');
  });

  it('ignores the late answer of a week that is no longer shown', async () => {
    await create(['s1'], null);
    root.querySelector<HTMLButtonElement>('[data-action="next"]')!.click();
    await answer('s1', addDays(monday, 7), []);
    await answer('s1', monday, [entry({ date: monday })]);

    expect(root.querySelector('[data-testid="empty"]')).not.toBeNull();
    expect(root.querySelector('[data-testid="grid"]')).toBeNull();
  });

  it('explains why there is no roster', async () => {
    await create(['s1'], null);
    await answer('s1', monday, { title: 'NoWorkLocation' }, 404);
    expect(root.querySelector('[data-testid="load-error"]')!.textContent).toContain('kein Arbeitsort');
    root.querySelector<HTMLButtonElement>('[data-action="previous"]')!.click();
    await answer('s1', addDays(monday, -7), { title: 'BcUnavailable' }, 503);
    expect(root.querySelector('[data-testid="load-error"]')!.textContent).toContain('nicht erreichbar');
  });

  it('shows a mixed roster with the store of every shift and people without a shift', async () => {
    await create(['s1'], null, true);
    http.expectOne('/api/mixed-rosters').flush([{ id: 'm1', name: 'Springerplan', people: [] }]);
    await new Promise((r) => setTimeout(r));
    await answer('s1', monday, []);
    const select = root.querySelector('select')!;
    expect(select.textContent).toContain('Springerplan');
    select.value = 'm1';
    select.dispatchEvent(new Event('change'));
    http
      .expectOne((r) => r.url === '/api/mixed-rosters/m1/roster' && r.params.get('from') === monday)
      .flush({ people: [{ employeeId: 'e1', name: 'Erika Mustermann' }, { employeeId: 'e2', name: 'Ben Frei' }], entries: [entry({ date: monday, workLocationName: 'Ulm' })] });
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();

    expect([...root.querySelectorAll('[data-testid="row"] th')].map((r) => r.textContent!.trim())).toEqual(['Ben Frei 0 Std.', 'Erika Mustermann 8 Std.']);
    expect(root.querySelector('[data-testid="location"]')!.textContent).toBe('Ulm');
  });

  it('asks for nothing without a store in reach', async () => {
    await create([]);
    expect(root.querySelector('[data-testid="no-stores"]')).not.toBeNull();
    http.verify();
  });
});
