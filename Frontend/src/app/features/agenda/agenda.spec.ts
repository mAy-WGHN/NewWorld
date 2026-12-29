import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { PrivilegeSet } from '../../core/auth/privileges';
import { todayIso } from '../../core/dates';
import { ProfileService } from '../../core/profile.service';
import { AbsencesApi } from '../absences/absences.api';
import { ChecklistApi } from '../checklists/checklist.api';
import { ItCheckApi } from '../it-check/it-check.api';
import { OfficeHoursApi } from '../office-hours/office-hours.api';
import { QuizApi } from '../quiz/quiz.api';
import { TeamAbsencesApi } from '../team-absences/team-absences.api';
import { TrainingsApi } from '../trainings/trainings.api';
import { AgendaCard, CARD_LIMIT } from './agenda-card';
import { AgendaSettings } from './agenda-settings';
import { AgendaPreferences, AgendaService, TEAM_DAYS } from './agenda.service';
import { AppointmentsPage } from './appointments.page';

const grant = (...grants: { key: string; unrestricted?: boolean; storeIds?: string[] }[]) =>
  new PrivilegeSet(grants.map((g) => ({ key: g.key, unrestricted: g.unrestricted ?? true, storeIds: g.storeIds ?? [], employeeIds: [] })));

const plus = (days: number): string => {
  const d = new Date();
  d.setDate(d.getDate() + days);
  return todayIso(d);
};

async function settle(fixture?: ComponentFixture<unknown>): Promise<void> {
  for (let i = 0; i < 4; i++) {
    await (fixture ? fixture.whenStable() : Promise.resolve());
    await new Promise((r) => setTimeout(r));
  }
}

describe('the agenda', () => {
  let apis: Record<'absences' | 'officeHours' | 'quiz' | 'trainings' | 'itCheck' | 'checklists' | 'team', Record<string, ReturnType<typeof vi.fn>>>;
  let privileges: ReturnType<typeof signal<PrivilegeSet>>;
  const mainStoreId = signal<string | null>(null);

  function configure(): void {
    privileges = signal(grant({ key: 'absence:read-own' }, { key: 'quiz:take-own' }, { key: 'training:take-own' }, { key: 'itcheck:submit' }));
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: { privileges, employeeId: signal('e1') } },
        { provide: ProfileService, useValue: { mainStoreId } },
        { provide: AbsencesApi, useValue: apis.absences },
        { provide: OfficeHoursApi, useValue: apis.officeHours },
        { provide: QuizApi, useValue: apis.quiz },
        { provide: TrainingsApi, useValue: apis.trainings },
        { provide: ItCheckApi, useValue: apis.itCheck },
        { provide: ChecklistApi, useValue: apis.checklists },
        { provide: TeamAbsencesApi, useValue: apis.team },
      ],
    });
  }

  const vacation = (id: string, from: string, to: string) => ({ id, employeeId: 'e1', type: 'Vacation', status: 'Approved', from, to, certificateStatus: null, certifiedThrough: null });

  beforeEach(() => {
    // The month view shows one month: the date is pinned (before the mocks read it) so that no entry falls into the next month.
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date(2026, 11, 7, 12));
    mainStoreId.set(null);
    apis = {
      absences: { list: vi.fn().mockResolvedValue([vacation('v1', plus(2), plus(4))]) },
      officeHours: { upcoming: vi.fn().mockResolvedValue([]) },
      quiz: { mine: vi.fn().mockResolvedValue([{ id: 'q1', dueOn: plus(9), state: 'open', overdue: false, segments: [] }]) },
      trainings: { mine: vi.fn().mockResolvedValue([{ assignmentId: 't1', name: 'Jugendschutz', dueOn: plus(12), state: 'open', overdue: false, needsReading: false }]) },
      itCheck: { mine: vi.fn().mockResolvedValue({ status: 'open', dueOn: plus(5), monthName: 'Dezember 2026' }) },
      checklists: { myTasks: vi.fn().mockResolvedValue([]) },
      team: { store: vi.fn().mockResolvedValue([]) },
    };
  });

  afterEach(() => void vi.useRealTimers());

  describe('the service', () => {
    it('collects the entries of every source the person has the privileges for', async () => {
      configure();
      const agenda = TestBed.inject(AgendaService);

      await agenda.load();

      expect(agenda.all().map((e) => e.kind).sort()).toEqual(['it-check', 'quiz', 'training', 'vacation']);
      expect(agenda.loaded()).toBe(true);
    });

    it('does not ask for what the person has no privilege for', async () => {
      configure();
      privileges.set(grant({ key: 'quiz:take-own' }));

      await TestBed.inject(AgendaService).load();

      expect(apis.absences['list']).not.toHaveBeenCalled();
      expect(apis.trainings['mine']).not.toHaveBeenCalled();
      expect(apis.itCheck['mine']).not.toHaveBeenCalled();
      expect(apis.team['store']).not.toHaveBeenCalled();
      expect(apis.quiz['mine']).toHaveBeenCalled();
      expect(apis.officeHours['upcoming']).toHaveBeenCalled(); // everybody may have office hours and tasks
    });

    it('leaves out a source that fails and keeps the others', async () => {
      configure();
      apis.quiz['mine'].mockRejectedValue(new Error('down'));
      const agenda = TestBed.inject(AgendaService);

      await agenda.load();

      expect(agenda.all().map((e) => e.kind).sort()).toEqual(['it-check', 'training', 'vacation']);
    });

    it('hides the kinds the person switched off, and remembers it in this browser only', async () => {
      configure();
      const agenda = TestBed.inject(AgendaService);
      const preferences = TestBed.inject(AgendaPreferences);
      await agenda.load();

      preferences.toggle('quiz');

      expect(agenda.entries().map((e) => e.kind)).not.toContain('quiz');
      expect(agenda.all().map((e) => e.kind)).toContain('quiz');
      expect(JSON.parse(localStorage.getItem('nw.agenda.hidden')!)).toEqual(['quiz']);
      preferences.toggle('quiz');
      expect(agenda.entries().map((e) => e.kind)).toContain('quiz');
    });

    it('reads the choice again and ignores what is not a kind', () => {
      configure();
      localStorage.setItem('nw.agenda.hidden', JSON.stringify(['team-absence', 'nonsense', 3]));

      expect(new AgendaPreferences().hidden()).toEqual(['team-absence']);
      localStorage.setItem('nw.agenda.hidden', 'kaputt');
      expect(new AgendaPreferences().hidden()).toEqual([]);
    });

    it('offers the kinds of the person to switch off, the team only for leaders', () => {
      configure();
      const agenda = TestBed.inject(AgendaService);
      expect(agenda.kinds()).toEqual(['vacation', 'office-hours', 'quiz', 'training', 'it-check', 'task']);

      privileges.set(grant({ key: 'absence:read-availability' }));
      expect(agenda.kinds()).toEqual(['office-hours', 'task', 'team-absence']);
    });

    describe('the absences of the team (leaders)', () => {
      const row = (employeeId: string, name: string) => ({ employeeName: name, period: { employeeId, from: plus(3), to: plus(5), status: 'Unavailable', kind: null } });

      it('asks the stores of a limited reach, at most three, for the next two weeks, and leaves out the own vacation', async () => {
        configure();
        privileges.set(grant({ key: 'absence:read-availability', unrestricted: false, storeIds: ['s1', 's2', 's3', 's4'] }));
        apis.team['store'].mockResolvedValue([row('e2', 'Ben Beispiel'), row('e1', 'Ich selbst')]);
        const agenda = TestBed.inject(AgendaService);

        await agenda.load();

        expect(apis.team['store']).toHaveBeenCalledTimes(3);
        expect(apis.team['store']).toHaveBeenCalledWith('s1', todayIso(), plus(TEAM_DAYS));
        expect(agenda.all().filter((e) => e.kind === 'team-absence').map((e) => e.title)).toEqual(['Ben Beispiel: abwesend', 'Ben Beispiel: abwesend', 'Ben Beispiel: abwesend']);
      });

      it('asks only the main store for a wide reach, and nothing without one', async () => {
        configure();
        privileges.set(grant({ key: 'absence:read-availability' }));
        const agenda = TestBed.inject(AgendaService);

        await agenda.load();
        expect(apis.team['store']).not.toHaveBeenCalled();

        mainStoreId.set('s9');
        await agenda.load();
        expect(apis.team['store']).toHaveBeenCalledTimes(1);
        expect(apis.team['store']).toHaveBeenCalledWith('s9', todayIso(), plus(TEAM_DAYS));
      });

      it('can be switched off on its own', async () => {
        configure();
        privileges.set(grant({ key: 'absence:read-availability', unrestricted: false, storeIds: ['s1'] }));
        apis.team['store'].mockResolvedValue([row('e2', 'Ben Beispiel')]);
        const agenda = TestBed.inject(AgendaService);
        await agenda.load();

        TestBed.inject(AgendaPreferences).toggle('team-absence');

        expect(agenda.entries().map((e) => e.kind)).not.toContain('team-absence');
      });
    });
  });

  describe('the card on the start page', () => {
    async function card(): Promise<{ fixture: ComponentFixture<AgendaCard>; root: HTMLElement }> {
      const fixture = TestBed.createComponent(AgendaCard);
      await settle(fixture);
      return { fixture, root: fixture.nativeElement as HTMLElement };
    }

    it('shows the entries by time with their kind, each leading into its area', async () => {
      configure();
      const { root } = await card();

      const items = [...root.querySelectorAll<HTMLElement>('[data-testid="appointment"]')];
      expect(items.map((i) => i.getAttribute('data-kind'))).toEqual(['vacation', 'it-check', 'quiz', 'training']);
      expect(items[0].querySelector('a')!.getAttribute('href')).toBe('/my-vacation');
      expect(items[1].querySelector('a')!.getAttribute('href')).toBe('/it-check');
      expect(items[0].textContent).toContain('Urlaub');
      expect(root.querySelector('[data-testid="agenda-all"]')!.getAttribute('href')).toBe('/appointments');
      expect(root.querySelectorAll('h3').length).toBeGreaterThan(0);
    });

    it('says when a vacation is running and shows today in the tile', async () => {
      configure();
      apis.absences['list'].mockResolvedValue([vacation('v1', plus(-1), plus(2))]);
      const { root } = await card();

      expect(root.querySelector('[data-testid="group-today"]')).not.toBeNull();
      expect(root.querySelector('[data-testid="appointment"]')!.textContent).toContain('läuft gerade');
      expect(root.querySelector('[data-testid="appointment"]')!.textContent).toContain(String(new Date().getDate()));
    });

    it('shows at most the limit and says so when nothing is due', async () => {
      configure();
      apis.checklists['myTasks'].mockResolvedValue(Array.from({ length: 10 }, (_, i) => ({ itemId: `i${i}`, checklistId: 'l', employeeId: 'e2', personName: 'Ben', kind: 'onboarding', title: `Aufgabe ${i}`, description: null, dueOn: plus(3), overdue: false })));
      const { root } = await card();
      expect(root.querySelectorAll('[data-testid="appointment"]').length).toBe(CARD_LIMIT);
    });

    it('says so when there is nothing', async () => {
      configure();
      for (const api of [apis.absences, apis.quiz, apis.trainings]) {
        for (const fn of Object.values(api)) {
          fn.mockResolvedValue([]);
        }
      }
      apis.itCheck['mine'].mockResolvedValue({ status: 'done', dueOn: plus(5), monthName: 'Dezember 2026' });
      const { root } = await card();

      expect(root.querySelector('[data-testid="agenda-empty"]')).not.toBeNull();
    });
  });

  describe('the overview page', () => {
    async function page(): Promise<{ fixture: ComponentFixture<AppointmentsPage>; root: HTMLElement }> {
      const fixture = TestBed.createComponent(AppointmentsPage);
      await settle(fixture);
      return { fixture, root: fixture.nativeElement as HTMLElement };
    }

    it('lists everything and marks the days in the month view', async () => {
      configure();
      const { root } = await page();

      expect(root.querySelectorAll('[data-testid="appointment"]').length).toBe(4);
      expect(root.querySelector('app-month-grid')).not.toBeNull();
      expect(root.querySelectorAll('[data-testid="day-mark"]').length).toBeGreaterThan(0);
    });

    it('shows what is on a picked day and everything again afterwards', async () => {
      configure();
      const { fixture, root } = await page();

      root.querySelector<HTMLElement>(`[data-date="${plus(9)}"]`)!.click();
      await settle(fixture);
      expect([...root.querySelectorAll('[data-testid="appointment"]')].map((i) => i.getAttribute('data-kind'))).toEqual(['quiz']);

      root.querySelector<HTMLElement>('[data-action="clear-day"]')!.click();
      await settle(fixture);
      expect(root.querySelectorAll('[data-testid="appointment"]').length).toBe(4);
    });

    it('says what is hidden and where to change it, and leaves it out', async () => {
      configure();
      TestBed.inject(AgendaPreferences).toggle('quiz');
      const { root } = await page();

      expect(root.querySelector('[data-testid="hidden-note"]')!.textContent).toContain('Quiz');
      expect(root.querySelector('[data-testid="hidden-note"] a')!.getAttribute('href')).toBe('/settings');
      expect([...root.querySelectorAll('[data-testid="appointment"]')].map((i) => i.getAttribute('data-kind'))).not.toContain('quiz');
    });

    it('gives the calendar file of what is shown', async () => {
      configure();
      const { root } = await page();
      let text = '';
      URL.createObjectURL = vi.fn((blob: Blob) => {
        void blob.text().then((t) => (text = t));
        return 'blob:x';
      });
      URL.revokeObjectURL = vi.fn();

      root.querySelector<HTMLElement>('[data-testid="download-ics"]')!.click();
      await settle();

      expect(text).toContain('BEGIN:VCALENDAR');
      expect(text.match(/BEGIN:VEVENT/g)).toHaveLength(4);
    });

    it('has no calendar file when there is nothing', async () => {
      configure();
      apis.absences['list'].mockResolvedValue([]);
      apis.quiz['mine'].mockResolvedValue([]);
      apis.trainings['mine'].mockResolvedValue([]);
      apis.itCheck['mine'].mockResolvedValue({ status: 'done', dueOn: plus(5), monthName: 'x' });
      const { root } = await page();

      expect(root.querySelector<HTMLButtonElement>('[data-testid="download-ics"]')!.disabled).toBe(true);
      expect(root.querySelector('[data-testid="empty"]')).not.toBeNull();
    });
  });

  describe('the settings', () => {
    async function settings(): Promise<{ fixture: ComponentFixture<AgendaSettings>; root: HTMLElement }> {
      const fixture = TestBed.createComponent(AgendaSettings);
      await settle(fixture);
      return { fixture, root: fixture.nativeElement as HTMLElement };
    }

    it('lets everybody switch off the kinds they have, and leaders the team as well', async () => {
      configure();
      privileges.set(grant({ key: 'absence:read-own' }, { key: 'absence:read-availability' }));
      const { fixture, root } = await settings();

      expect([...root.querySelectorAll('mat-checkbox')].map((c) => c.getAttribute('data-kind'))).toEqual(['vacation', 'office-hours', 'task', 'team-absence']);
      expect(root.textContent).toContain('Für mein Team');

      root.querySelector<HTMLInputElement>('mat-checkbox[data-kind="team-absence"] input')!.click();
      await settle(fixture);
      expect(TestBed.inject(AgendaPreferences).hidden()).toEqual(['team-absence']);
    });

    it('does not show the team to somebody who is no leader', async () => {
      configure();
      const { root } = await settings();

      expect(root.textContent).not.toContain('Für mein Team');
      expect(root.querySelector('mat-checkbox[data-kind="team-absence"]')).toBeNull();
    });
  });
});
