import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AuthService } from '../../core/auth/auth.service';
import { PrivilegeSet } from '../../core/auth/privileges';
import { OfficeHoursAdminPage } from './office-hours-admin.page';
import {
  AdminDepartment,
  MyRequest,
  Occurrence,
  Offer,
  OfficeHoursApi,
  Rule,
  Slot,
  Team,
  TeamCalendar,
  TeamRequest,
  dayLabel,
  requestProblem,
  ruleText,
  statusLabel,
} from './office-hours.api';
import { OfficeHoursPage } from './office-hours.page';

const grant = (...keys: string[]) => new PrivilegeSet(keys.map((key) => ({ key, unrestricted: true, storeIds: [], employeeIds: [] })));

const rule = (patch: Partial<Rule> = {}): Rule => ({
  id: 'r1',
  topicId: 't1',
  topicName: 'Datenschutz',
  createdByName: 'Anna Admin',
  startDate: '2026-12-01',
  startTime: '13:00',
  endTime: '14:00',
  slotMinutes: 20,
  frequency: 'weekly',
  interval: 2,
  weekdays: [2],
  mode: 'none',
  day: 1,
  nth: 1,
  weekday: 1,
  until: null,
  count: null,
  isActive: true,
  cancelledDates: [],
  ...patch,
});

describe('office hour helpers', () => {
  it('says "Angefragt" for a request and never "gebucht"', () => {
    expect(statusLabel('requested')).toBe('Angefragt');
    expect(statusLabel('confirmed')).toBe('Bestätigt');
    expect(statusLabel('declined')).toBe('Abgelehnt');
    expect(statusLabel('cancelled')).toBe('Storniert');
    expect(Object.values(['requested', 'confirmed', 'declined', 'cancelled']).map(statusLabel).join(' ')).not.toMatch(/gebucht/i);
  });

  it('writes a rule like a calendar would', () => {
    expect(ruleText(rule())).toBe('alle 2 Wochen am Dienstag, 13:00 bis 14:00 Uhr, ab 01.12.2026');
    expect(ruleText(rule({ frequency: 'weekly', interval: 1, weekdays: [1, 3] }))).toContain('jede Woche am Montag, Mittwoch');
    expect(ruleText(rule({ frequency: 'monthly', interval: 1, mode: 'dayofmonth', day: 1 }))).toContain('jeden Monat am 1.');
    expect(ruleText(rule({ frequency: 'monthly', interval: 1, mode: 'nthweekday', nth: 2, weekday: 1 }))).toContain('am 2. Montag');
    expect(ruleText(rule({ frequency: 'monthly', interval: 1, mode: 'nthweekday', nth: 5, weekday: 5 }))).toContain('am letzten Freitag');
    expect(ruleText(rule({ frequency: 'monthly', interval: 1, mode: 'lastday' }))).toContain('am letzten Tag');
    expect(ruleText(rule({ frequency: 'none' }))).toBe('einmalig am 01.12.2026, 13:00 bis 14:00 Uhr');
    expect(ruleText(rule({ until: '2027-01-31' }))).toContain(', bis 31.01.2027');
    expect(ruleText(rule({ count: 6 }))).toContain(', 6 Termine');
  });

  it('knows the weekday of a date and what a request needs', () => {
    expect(dayLabel('2026-10-27')).toBe('Di, 27.10.2026');
    expect(dayLabel('kaputt')).toBe('kaputt');
    expect(requestProblem('', '0821 123456')).toContain('Anliegen');
    expect(requestProblem('Frage', 'bitte anrufen')).toContain('Rückrufnummer');
    expect(requestProblem('Frage', '0821 123456')).toBeNull();
    expect(requestProblem('Frage', '+49 821 123-456')).toBeNull();
  });
});

describe('OfficeHoursPage', () => {
  type Api = Record<
    | 'teams' | 'offers' | 'slots' | 'ask' | 'myRequests' | 'cancel' | 'ics' | 'calendar' | 'teamRequests' | 'confirm' | 'decline' | 'rules' | 'saveRule' | 'deleteRule'
    | 'occurrences' | 'cancelDate' | 'restoreDate' | 'myAway' | 'addAway' | 'deleteAway',
    ReturnType<typeof vi.fn>
  >;
  let api: Api;
  const previewRole = signal<string | null>(null);
  let fixture: ComponentFixture<OfficeHoursPage>;
  let root: HTMLElement;

  const offers: Offer[] = [{ id: 'd1', name: 'Personal', topics: [{ id: 't1', name: 'Datenschutz' }, { id: 't2', name: 'Urlaub' }] }];
  const slot = (start: string, requestedByMe = false): Slot => ({ ruleId: 'r1', start, end: start, requestedByMe });
  const team: Team = { id: 'd1', name: 'Personal', topics: [{ id: 't1', name: 'Datenschutz', isActive: true, iAnswer: true }, { id: 't2', name: 'Urlaub', isActive: true, iAnswer: false }], members: [{ id: 'e1', name: 'Anna' }] };
  const mine = (patch: Partial<MyRequest> = {}): MyRequest => ({
    id: 'q1',
    departmentId: 'd1',
    departmentName: 'Personal',
    topicId: 't2',
    topicName: 'Urlaub',
    start: '2026-12-08T12:00:00Z',
    end: '2026-12-08T12:20:00Z',
    status: 'requested',
    confirmedByName: null,
    decisionReason: null,
    note: 'Frage',
    callbackNumber: '0821 123456',
    canCancel: true,
    outlookLink: 'https://outlook.office.com/calendar/0/deeplink/compose?x=1',
    ...patch,
  });
  const teamRequest = (patch: Partial<TeamRequest> = {}): TeamRequest => ({
    id: 'q1',
    topicId: 't1',
    topicName: 'Datenschutz',
    start: '2026-12-08T12:00:00Z',
    end: '2026-12-08T12:20:00Z',
    status: 'requested',
    requesterId: 'e9',
    requesterName: 'Erika Mustermann',
    note: 'Darf ich Fotos von Kunden machen?',
    callbackNumber: '0821 123456',
    confirmedBy: null,
    confirmedByName: null,
    decisionReason: null,
    canAnswer: true,
    ...patch,
  });

  async function settle(): Promise<void> {
    for (let i = 0; i < 4; i++) {
      await fixture.whenStable();
      await new Promise((r) => setTimeout(r));
    }
  }

  async function create(teams: Team[] = []): Promise<void> {
    api.teams.mockResolvedValue(teams);
    TestBed.configureTestingModule({
      providers: [
        { provide: OfficeHoursApi, useValue: api },
        { provide: AuthService, useValue: { privileges: signal(grant('officehours:request-own')), previewRole } },
      ],
    });
    fixture = TestBed.createComponent(OfficeHoursPage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const all = (s: string) => [...root.querySelectorAll<HTMLElement>(s)];
  const click = async (e: HTMLElement | null) => {
    e!.click();
    await settle();
  };
  const type = async (s: string, value: string, event = 'input') => {
    const e = q<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>(s)!;
    e.value = value;
    e.dispatchEvent(new Event(event));
    await settle();
  };

  beforeEach(() => {
    previewRole.set(null);
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-01T10:00:00'));
    api = {
      teams: vi.fn().mockResolvedValue([]),
      offers: vi.fn().mockResolvedValue(offers),
      slots: vi.fn().mockResolvedValue([slot('2026-12-08T12:00:00Z'), slot('2026-12-08T12:20:00Z', true), slot('2026-12-15T12:00:00Z')]),
      ask: vi.fn().mockResolvedValue(mine()),
      myRequests: vi.fn().mockResolvedValue([mine(), mine({ id: 'q2', status: 'confirmed', confirmedByName: 'Anna Admin' }), mine({ id: 'q3', status: 'declined', canCancel: false, decisionReason: 'Bitte an IT wenden.' })]),
      cancel: vi.fn().mockResolvedValue(undefined),
      ics: vi.fn().mockResolvedValue(new Blob(['BEGIN:VCALENDAR'], { type: 'text/calendar' })),
      calendar: vi.fn().mockResolvedValue({
        requests: [teamRequest({ id: 'q5', status: 'confirmed', confirmedBy: 'e1', confirmedByName: 'Anna Admin' }), teamRequest({ id: 'q6' })],
        away: [{ id: 'a1', employeeId: 'e1', name: 'Anna Admin', from: '2026-12-14', to: '2026-12-18', topicId: 't1', topicName: 'Datenschutz' }],
      } satisfies TeamCalendar),
      teamRequests: vi.fn().mockResolvedValue([teamRequest(), teamRequest({ id: 'q7', topicName: 'Urlaub', canAnswer: false })]),
      confirm: vi.fn().mockResolvedValue(undefined),
      decline: vi.fn().mockResolvedValue(undefined),
      rules: vi.fn().mockResolvedValue([rule({ cancelledDates: ['2026-12-15'] })]),
      occurrences: vi.fn().mockResolvedValue([
        { ruleId: 'r1', topicId: 't1', topicName: 'Datenschutz', date: '2026-12-08', startTime: '13:00:00', endTime: '14:00:00', cancelled: false, requested: 2, confirmed: 1 },
        { ruleId: 'r1', topicId: 't1', topicName: 'Datenschutz', date: '2026-12-22', startTime: '13:00:00', endTime: '14:00:00', cancelled: true, requested: 0, confirmed: 0 },
      ] satisfies Occurrence[]),
      saveRule: vi.fn().mockResolvedValue(undefined),
      deleteRule: vi.fn().mockResolvedValue(undefined),
      cancelDate: vi.fn().mockResolvedValue(undefined),
      restoreDate: vi.fn().mockResolvedValue(undefined),
      myAway: vi.fn().mockResolvedValue([{ id: 'a1', employeeId: 'e1', name: '', from: '2026-12-14', to: '2026-12-18', topicId: null, topicName: null }]),
      addAway: vi.fn().mockResolvedValue(undefined),
      deleteAway: vi.fn().mockResolvedValue(undefined),
    };
  });

  afterEach(() => vi.useRealTimers());

  it('tells that the appointment is by phone and that a request is no promise, and offers only the tabs for asking to a person without a team', async () => {
    await create();

    expect(all('[data-tab]').map((t) => t.dataset['tab'])).toEqual(['ask', 'mine']);
    expect(q('[data-testid="phone-info"]')!.textContent).toContain('telefonisch');
    expect(q('[data-testid="phone-info"]')!.textContent).toContain('noch keine Zusage');
  });

  it('shows the free slots by day after choosing department and topic and marks what was asked already', async () => {
    await create();
    await type('[data-testid="department"]', 'd1', 'change');
    expect(all('[data-testid="topic"] option').map((o) => o.textContent!.trim())).toEqual(['Thema wählen', 'Datenschutz', 'Urlaub']);
    await type('[data-testid="topic"]', 't2', 'change');

    expect(api.slots).toHaveBeenCalledWith('d1', 't2', expect.any(String), expect.any(String));
    expect(q('[data-testid="booking-calendar"]')).not.toBeNull();
    // the calendar marks the days with free slots and the first of them is open
    expect(q('[data-date="2026-12-08"]')!.textContent).toContain('1 Termin frei');
    expect(q('[data-date="2026-12-08"]')!.textContent).toContain('angefragt');
    expect(q('[data-date="2026-12-15"]')!.textContent).toContain('1 Termin frei');
    const slots = all('[data-testid="slot"]');
    expect(slots).toHaveLength(2);
    expect(slots[1].textContent).toContain('angefragt');
    expect((slots[1] as HTMLButtonElement).disabled).toBe(true);
  });

  it('shows the free slots of another month after switching the month and of the day that was picked', async () => {
    api.slots.mockImplementation(async (_d: string, _t: string, from: string) => (from.startsWith('2027-01') ? [slot('2027-01-12T12:00:00Z')] : [slot('2026-12-08T12:00:00Z')]));
    await create();
    await type('[data-testid="department"]', 'd1', 'change');
    await type('[data-testid="topic"]', 't2', 'change');
    expect(q('[data-testid="month-title"]')!.textContent).toBe('Dezember 2026');
    expect(q<HTMLButtonElement>('[data-action="previous-month"]')!.disabled).toBe(true); // nothing before today

    await click(q('[data-action="next-month"]'));

    expect(q('[data-testid="month-title"]')!.textContent).toBe('Januar 2027');
    expect(api.slots).toHaveBeenLastCalledWith('d1', 't2', '2027-01-01', '2027-01-30');
    expect(all('[data-testid="slot"]')).toHaveLength(0); // nothing picked in the new month yet
    await click(q('[data-date="2027-01-12"]'));
    expect(all('[data-testid="slot"]')).toHaveLength(1);
    expect(q('[data-testid="day"]')!.textContent).toContain('12.01.2027');
  });

  it('does not offer months beyond what the service shows (60 days)', async () => {
    await create();
    await type('[data-testid="department"]', 'd1', 'change');
    await type('[data-testid="topic"]', 't2', 'change');
    await click(q('[data-action="next-month"]'));

    expect(q<HTMLButtonElement>('[data-action="next-month"]')!.disabled).toBe(true);
  });

  it('asks only with a note and a callback number and says "Anfrage", not "gebucht"', async () => {
    await create();
    await type('[data-testid="department"]', 'd1', 'change');
    await type('[data-testid="topic"]', 't2', 'change');
    await click(all('[data-testid="slot"]')[0]);
    expect(q('[data-testid="ask-form"]')!.textContent).toContain('telefonisch');

    await click(q('[data-testid="ask-button"]'));
    expect(api.ask).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('Anliegen');

    await type('[data-testid="note"]', 'Wie viele Urlaubstage habe ich?');
    await type('[data-testid="callback"]', 'bitte anrufen');
    await click(q('[data-testid="ask-button"]'));
    expect(api.ask).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('Rückrufnummer');

    await type('[data-testid="callback"]', '0821 123456');
    await click(q('[data-testid="ask-button"]'));

    expect(api.ask).toHaveBeenCalledWith({ departmentId: 'd1', topicId: 't2', ruleId: 'r1', start: '2026-12-08T12:00:00Z', note: 'Wie viele Urlaubstage habe ich?', callbackNumber: '0821 123456' });
    expect(q('[data-testid="status"]')!.textContent).toContain('noch keine Zusage');
    expect(root.textContent).not.toMatch(/gebucht/i);
  });

  it('shows my requests with their state, the reason of a refusal, the calendar link and the file, and cancels after asking', async () => {
    await create();
    await click(q('[data-tab="mine"]'));

    const rows = all('[data-testid="my-request"]');
    expect(rows).toHaveLength(3);
    expect(rows[0].querySelector('[data-testid="status-chip"]')!.textContent).toBe('Angefragt');
    expect(rows[0].textContent).toContain('Noch keine Zusage');
    expect(rows[1].textContent).toContain('von Anna Admin');
    expect(rows[2].querySelector('[data-testid="reason"]')!.textContent).toContain('Bitte an IT wenden.');
    expect(rows[0].querySelector<HTMLAnchorElement>('[data-action="outlook"]')!.href).toContain('outlook.office.com');
    expect(rows[2].querySelector('[data-action="outlook"]')).toBeNull(); // nothing to add for a refused one
    expect(rows[2].querySelector('[data-action="cancel"]')).toBeNull();

    await click(rows[0].querySelector<HTMLElement>('[data-action="cancel"]'));
    expect(api.cancel).not.toHaveBeenCalled();
    await click(all('[data-testid="my-request"]')[0].querySelector<HTMLElement>('[data-action="cancel"]'));
    expect(api.cancel).toHaveBeenCalledWith('q1');
  });

  it('hands the calendar file to the browser', async () => {
    URL.createObjectURL = vi.fn().mockReturnValue('blob:x');
    URL.revokeObjectURL = vi.fn();
    await create();
    await click(q('[data-tab="mine"]'));

    await click(all('[data-testid="my-request"]')[0].querySelector<HTMLElement>('[data-action="ics"]'));

    expect(api.ics).toHaveBeenCalledWith('q1');
    expect(URL.createObjectURL).toHaveBeenCalled();
  });

  it('shows the team tabs, answers requests: confirm at once, decline only with a reason, and says which topics others answer', async () => {
    await create([team]);
    expect(all('[data-tab]').map((t) => t.dataset['tab'])).toEqual(['ask', 'mine', 'team-requests', 'team-calendar', 'team-rules', 'team-away']);
    await click(q('[data-tab="team-requests"]'));

    const rows = all('[data-testid="team-request"]');
    expect(rows).toHaveLength(2);
    expect(rows[0].querySelector('[data-testid="request-note"]')!.textContent).toContain('Fotos von Kunden');
    expect(rows[1].querySelector('[data-testid="not-yours"]')).not.toBeNull();
    expect(rows[1].querySelector('[data-action="confirm"]')).toBeNull();

    await click(rows[0].querySelector<HTMLElement>('[data-action="decline"]'));
    await click(q('[data-action="decline-confirm"]'));
    expect(api.decline).toHaveBeenCalledWith('q1', ''); // a reason is optional
    expect(q('[data-testid="error"]')).toBeNull();
    await click(all('[data-testid="team-request"]')[0].querySelector<HTMLElement>('[data-action="decline"]'));
    await type('[data-testid="reason-input"]', 'Bitte an die IT wenden.');
    await click(q('[data-action="decline-confirm"]'));
    expect(api.decline).toHaveBeenLastCalledWith('q1', 'Bitte an die IT wenden.');

    await click(all('[data-testid="team-request"]')[0].querySelector<HTMLElement>('[data-action="confirm"]'));
    expect(api.confirm).toHaveBeenCalledWith('q1');
    expect(q('[data-testid="status"]')!.textContent).toContain('Der Termin ist jetzt deiner');
  });

  it('leaves the team views out in the preview of a role, whatever the person really is', async () => {
    previewRole.set('Public User');
    await create([team]);

    expect(all('[data-tab]').map((t) => t.dataset['tab'])).toEqual(['ask', 'mine']);
  });

  it('shows the team calendar as a month: confirmed and open requests and who is away, and the details of a picked day', async () => {
    await create([team]);
    await click(q('[data-tab="team-calendar"]'));

    expect(api.calendar).toHaveBeenCalledWith('d1', '2026-11-24', '2027-01-07');
    expect(q('[data-testid="team-calendar-grid"]')).not.toBeNull();
    expect(q('[data-testid="no-day-picked"]')).not.toBeNull();
    expect(q('[data-date="2026-12-08"]')!.textContent).toContain('Erika Mustermann');
    expect(q('[data-date="2026-12-16"]')!.textContent).toContain('Anna Admin: außer Haus'); // every day of the absence is marked
    expect(q('[data-date="2026-12-19"]')!.textContent).not.toContain('außer Haus');

    await click(q('[data-date="2026-12-08"]'));
    const rows = all('[data-testid="appointment"]');
    expect(rows[0].querySelector('[data-testid="appointment-status"]')!.textContent).toContain('bestätigt von Anna Admin');
    expect(rows[1].querySelector('[data-testid="appointment-status"]')!.textContent).toContain('angefragt, noch nicht beantwortet');
    expect(q('[data-testid="away-row"]')).toBeNull();
    await click(rows[0].querySelector<HTMLElement>('[data-action="cancel-appointment"]'));
    expect(api.cancel).toHaveBeenCalledWith('q5', expect.any(String));

    await click(q('[data-date="2026-12-14"]'));
    expect(q('[data-testid="away-row"]')!.textContent).toContain('Anna Admin: Außer Haus 14.12.2026 bis 18.12.2026 (nur Datenschutz)');
    expect(q('[data-testid="no-appointments"]')).not.toBeNull();
  });

  it('loads another month of the team calendar', async () => {
    await create([team]);
    await click(q('[data-tab="team-calendar"]'));

    await click(q('[data-action="next-month"]'));

    expect(q('[data-testid="month-title"]')!.textContent).toBe('Januar 2027');
    expect(api.calendar).toHaveBeenLastCalledWith('d1', '2026-12-25', '2027-02-07');
  });

  it('lists the rules as sentences, cancels one date and brings it back, and removes a rule', async () => {
    await create([team]);
    await click(q('[data-tab="team-rules"]'));

    expect(q('[data-testid="rule-text"]')!.textContent).toContain('alle 2 Wochen am Dienstag');
    expect(q('[data-testid="cancelled-dates"]')!.textContent).toContain('15.12.2026');
    await click(q('[data-action="restore-date"]'));
    expect(api.restoreDate).toHaveBeenCalledWith('d1', 'r1', '2026-12-15');

    const date = q<HTMLInputElement>('[data-testid="cancel-date-form"] input')!;
    await click(q('[data-action="cancel-date"]'));
    expect(api.cancelDate).not.toHaveBeenCalled();
    date.value = '2026-12-22';
    await click(q('[data-action="cancel-date"]'));
    expect(api.cancelDate).toHaveBeenCalledWith('d1', 'r1', '2026-12-22');

    await click(q('[data-action="delete-rule"]'));
    expect(api.deleteRule).toHaveBeenCalledWith('d1', 'r1');
  });

  it('creates a monthly rule on the second Tuesday with a count', async () => {
    await create([team]);
    await click(q('[data-tab="team-rules"]'));
    await click(q('[data-action="new-rule"]'));

    await type('[data-testid="rule-frequency"]', 'monthly', 'change');
    expect(q('[data-testid="rule-weekdays"]')).toBeNull();
    await type('[data-testid="rule-mode"]', 'nthweekday', 'change');
    await type('[data-testid="rule-nth"]', '2', 'change');
    await type('[data-testid="rule-weekday"]', '2', 'change');
    await type('[data-testid="rule-end-kind"]', 'count', 'change');
    await type('[data-testid="rule-count"]', '6');
    await click(q('[data-testid="rule-save"]'));

    expect(api.saveRule).toHaveBeenCalledTimes(1);
    const [departmentId, draft] = api.saveRule.mock.calls[0];
    expect(departmentId).toBe('d1');
    expect(draft).toMatchObject({ id: null, topicId: 't1', frequency: 'monthly', mode: 'nthweekday', nth: 2, weekday: 2, end: 'count', count: 6, startTime: '13:00', endTime: '14:00', slotMinutes: 20 });
  });

  it('creates a weekly rule for chosen weekdays', async () => {
    await create([team]);
    await click(q('[data-tab="team-rules"]'));
    await click(q('[data-action="new-rule"]'));

    await click(q('[data-weekday="4"]'));
    await click(q('[data-weekday="2"]')); // Tuesday is on by default: switch it off
    await click(q('[data-testid="rule-save"]'));

    expect(api.saveRule.mock.calls[0][1]).toMatchObject({ frequency: 'weekly', weekdays: [4] });
  });

  it('goes away for a time, for all topics or for one, and takes it back', async () => {
    await create([team]);
    await click(q('[data-tab="team-away"]'));
    expect(all('[data-testid="my-away"]')).toHaveLength(1);

    await type('[data-testid="away-from"]', '2026-12-21');
    await type('[data-testid="away-to"]', '2026-12-20');
    await click(q('[data-testid="away-add"]'));
    expect(api.addAway).not.toHaveBeenCalled(); // the end is before the start
    expect(q('[data-testid="error"]')!.textContent).toContain('Ende');

    await type('[data-testid="away-to"]', '2026-12-31');
    await type('[data-testid="away-topic"]', 't1', 'change');
    await click(q('[data-testid="away-add"]'));
    expect(api.addAway).toHaveBeenCalledWith('2026-12-21', '2026-12-31', 't1');
    expect(q('[data-testid="status"]')!.textContent).toContain('Außer Haus');

    await click(q('[data-action="remove-away"]'));
    expect(api.deleteAway).toHaveBeenCalledWith('a1');
  });

  it('maintains the office hours in a month view: days with marks, cancel and restore one day, change or remove the repetition', async () => {
    await create([team]);
    await click(q('[data-tab="team-rules"]'));

    expect(api.occurrences).toHaveBeenCalledWith('d1', '2026-11-24', '2027-01-07');
    expect(q('[data-date="2026-12-08"]')!.textContent).toContain('13:00 Datenschutz');
    expect(q('[data-date="2026-12-22"]')!.textContent).toContain('13:00 Datenschutz');

    await click(q('[data-date="2026-12-08"]'));
    expect(q('[data-testid="occurrence-counts"]')!.textContent).toContain('2 offene Anfragen, 1 bestätigt');
    await click(q('[data-action="cancel-occurrence"]'));
    expect(api.cancelDate).toHaveBeenCalledWith('d1', 'r1', '2026-12-08');

    await click(q('[data-date="2026-12-22"]'));
    expect(q('[data-testid="occurrence-counts"]')!.textContent).toContain('Entfällt an diesem Tag');
    await click(q('[data-action="restore-occurrence"]'));
    expect(api.restoreDate).toHaveBeenCalledWith('d1', 'r1', '2026-12-22');

    await click(q('[data-action="edit-occurrence-rule"]'));
    expect(q<HTMLInputElement>('[data-testid="rule-date"]')!.value).toBe('2026-12-01');
    await click(q('[data-action="delete-occurrence-rule"]'));
    expect(api.deleteRule).toHaveBeenCalledWith('d1', 'r1');
  });

  it('starts a new office hour on the picked day with its weekday, day of the month and n-th weekday', async () => {
    await create([team]);
    await click(q('[data-tab="team-rules"]'));

    await click(q('[data-date="2026-12-17"]')); // a Thursday, the third of the month
    expect(q('[data-testid="no-day-rules"]')).not.toBeNull();
    await click(q('[data-action="new-rule-on"]'));

    expect(q<HTMLInputElement>('[data-testid="rule-date"]')!.value).toBe('2026-12-17');
    expect(q<HTMLInputElement>('[data-weekday="4"]')!.checked).toBe(true);
    expect(q<HTMLInputElement>('[data-weekday="2"]')!.checked).toBe(false);
    await click(q('[data-testid="rule-save"]'));
    expect(api.saveRule.mock.calls[0][1]).toMatchObject({ id: null, startDate: '2026-12-17', weekdays: [4], weekday: 4, day: 17, nth: 3 });
  });

  it('loads the days of another month when the month is switched', async () => {
    await create([team]);
    await click(q('[data-tab="team-rules"]'));

    await click(q('[data-action="next-month"]'));

    expect(q('[data-testid="month-title"]')!.textContent).toBe('Januar 2027');
    expect(api.occurrences).toHaveBeenLastCalledWith('d1', '2026-12-25', '2027-02-07');
  });

  it('says what the service refuses', async () => {
    api.ask.mockRejectedValue(new HttpErrorResponse({ status: 409, error: { success: false, message: 'Dieser Termin ist nicht (mehr) frei. Bitte einen anderen wählen.', errors: [] } }));
    await create();
    await type('[data-testid="department"]', 'd1', 'change');
    await type('[data-testid="topic"]', 't2', 'change');
    await click(all('[data-testid="slot"]')[0]);
    await type('[data-testid="note"]', 'Frage');
    await type('[data-testid="callback"]', '0821 123456');
    await click(q('[data-testid="ask-button"]'));

    expect(q('[data-testid="error"]')!.textContent).toContain('nicht (mehr) frei');
  });
});

describe('OfficeHoursAdminPage', () => {
  let api: Record<'adminRoles' | 'adminDepartments' | 'saveDepartment' | 'saveTopic' | 'people', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<OfficeHoursAdminPage>;
  let root: HTMLElement;

  const departments: AdminDepartment[] = [
    {
      id: 'd1',
      name: 'Personal',
      roleName: 'Personalabteilung',
      isActive: true,
      teamSize: 4,
      topics: [
        { id: 't1', name: 'Allgemein', isActive: true, persons: [] },
        { id: 't2', name: 'Datenschutz', isActive: true, persons: [{ id: 'e1', name: 'Anna Admin' }] },
      ],
    },
  ];

  async function settle(): Promise<void> {
    for (let i = 0; i < 4; i++) {
      await fixture.whenStable();
      await new Promise((r) => setTimeout(r));
    }
  }

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const all = (s: string) => [...root.querySelectorAll<HTMLElement>(s)];
  const click = async (e: HTMLElement | null) => {
    e!.click();
    await settle();
  };
  const type = async (s: string, value: string, event = 'input') => {
    const e = q<HTMLInputElement | HTMLSelectElement>(s)!;
    e.value = value;
    e.dispatchEvent(new Event(event));
    await settle();
  };

  beforeEach(async () => {
    api = {
      adminRoles: vi.fn().mockResolvedValue([{ name: 'Personalabteilung', members: 4 }, { name: 'Revision', members: 2 }]),
      adminDepartments: vi.fn().mockResolvedValue(departments),
      saveDepartment: vi.fn().mockResolvedValue(departments[0]),
      saveTopic: vi.fn().mockResolvedValue(departments[0]),
      people: vi.fn().mockResolvedValue([]),
    };
    TestBed.configureTestingModule({ providers: [{ provide: OfficeHoursApi, useValue: api }] });
    fixture = TestBed.createComponent(OfficeHoursAdminPage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  });

  it('lists the departments with their role, the team and who answers which topic', () => {
    const topics = all('[data-testid="topic"]');
    expect(q('[data-testid="department"]')!.textContent).toContain('Rolle „Personalabteilung“ · 4 Personen im Team');
    expect(topics[0].querySelector('[data-testid="topic-persons"]')!.textContent).toContain('ganzen Team');
    expect(topics[1].querySelector('[data-testid="topic-persons"]')!.textContent).toContain('Beantwortet von Anna Admin');
  });

  it('creates a department for a role and needs both a name and a role', async () => {
    await click(q('[data-testid="department-save"]'));
    expect(api.saveDepartment).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('Rolle');

    await type('[data-testid="department-name"]', 'Revision');
    await type('[data-testid="department-role"]', 'Revision', 'change');
    await click(q('[data-testid="department-save"]'));

    expect(api.saveDepartment).toHaveBeenCalledWith(null, 'Revision', 'Revision', true);
  });

  it('changes a department and a topic with its persons', async () => {
    await click(q('[data-action="edit-department"]'));
    expect(q<HTMLInputElement>('[data-testid="department-name"]')!.value).toBe('Personal');

    await click(all('[data-action="edit-topic"]')[1]);
    expect(all('[data-testid="topic-member"]')).toHaveLength(1);
    await click(q('[data-action="remove-person"]'));
    await type('[data-testid="topic-name"]', 'Datenschutz und Recht');
    await click(q('[data-testid="topic-save"]'));

    expect(api.saveTopic).toHaveBeenCalledWith('d1', 't2', 'Datenschutz und Recht', true, []);
  });

  it('adds a topic and wants a name for it', async () => {
    await click(q('[data-action="new-topic"]'));
    await click(q('[data-testid="topic-save"]'));
    expect(api.saveTopic).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('Namen');

    await type('[data-testid="topic-name"]', 'Gehalt');
    await click(q('[data-testid="topic-save"]'));

    expect(api.saveTopic).toHaveBeenCalledWith('d1', null, 'Gehalt', true, []);
  });
});
