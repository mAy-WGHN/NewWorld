import { Component, computed, inject, signal } from '@angular/core';
import { todayIso } from '../../core/dates';
import { AuthService } from '../../core/auth/auth.service';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import {
  Away,
  MyRequest,
  Occurrence,
  Offer,
  OfficeHoursApi,
  Rule,
  RuleDraft,
  Slot,
  Team,
  TeamCalendar,
  TeamRequest,
  WEEKDAYS,
  dateTimeLabel,
  dayLabel,
  formatDate,
  localDate,
  requestProblem,
  ruleText,
  statusLabel,
  timeLabel,
} from './office-hours.api';
import { DayMark, MonthGrid, shiftMonth } from './month-grid';

type Tab = 'ask' | 'mine' | 'team-requests' | 'team-calendar' | 'team-rules' | 'team-away';

/** A calendar date (ISO) some days later or earlier; counts calendar days, so a change of the clock does not shift it. */
const shiftDays = (iso: string, days: number): string => {
  const d = new Date(iso + 'T00:00:00');
  d.setDate(d.getDate() + days);
  return localDate(d);
};

/** Every calendar day from `from` to `to` (ISO, inclusive); a runaway range is cut at 400 days. */
const datesBetween = (from: string, to: string): string[] => {
  const dates: string[] = [];
  for (let d = from; d <= to && dates.length < 400; d = shiftDays(d, 1)) {
    dates.push(d);
  }
  return dates;
};

const emptyRule = (topicId: string): RuleDraft => ({
  id: null,
  topicId,
  startDate: localDate(new Date()),
  startTime: '13:00',
  endTime: '14:00',
  slotMinutes: 20,
  frequency: 'weekly',
  interval: 1,
  weekdays: [2],
  mode: 'dayofmonth',
  day: 1,
  nth: 1,
  weekday: 2,
  end: 'never',
  until: '',
  count: 10,
});

/**
 * "Sprechstunden": everybody asks for an appointment at a department of the Head Office (by phone); the team of a department answers, sees the calendar, defines the
 * office hours like in a calendar and can go "Außer Haus". An appointment is only a **request** until somebody of the team confirms it. The screen guides; the
 * service decides who may do what.
 */
@Component({
  selector: 'app-office-hours',
  imports: [...PAGE_UI, MonthGrid],
  templateUrl: './office-hours.page.html',
})
export class OfficeHoursPage {
  private readonly api = inject(OfficeHoursApi);
  private readonly auth = inject(AuthService);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly canAsk = computed(() => this.auth.privileges().has('officehours:request-own'));

  protected readonly teams = signal<Team[]>([]);
  protected readonly tab = signal<Tab>('ask');
  protected readonly tabs = computed(() => [
    ...(this.canAsk() ? [{ id: 'ask' as Tab, label: 'Termin anfragen' }, { id: 'mine' as Tab, label: 'Meine Anfragen' }] : []),
    // In the preview of a role the team views are left out: the team is found by the real roles of the person, not by the previewed one.
    ...(this.teams().length > 0 && !this.auth.previewRole()
      ? [
          { id: 'team-requests' as Tab, label: 'Anfragen an mein Team' },
          { id: 'team-calendar' as Tab, label: 'Teamkalender' },
          { id: 'team-rules' as Tab, label: 'Meine Sprechstunden' },
          { id: 'team-away' as Tab, label: 'Außer Haus' },
        ]
      : []),
  ]);

  // ---------------------------------------------------------------- asking
  protected readonly offers = signal<Offer[] | null>(null);
  protected readonly departmentId = signal('');
  protected readonly topicId = signal('');
  protected readonly topics = computed(() => this.offers()?.find((o) => o.id === this.departmentId())?.topics ?? []);
  protected readonly today = signal(todayIso());
  /** First day of the month the booking calendar shows. */
  protected readonly month = signal(todayIso().slice(0, 8) + '01');
  /** The service shows at most this many days ahead; the calendar stops at the month this day is in. */
  protected readonly lastMonth = computed(() => shiftDays(this.today(), 60).slice(0, 8) + '01');
  protected readonly slots = signal<Slot[] | null>(null);
  protected readonly selectedDay = signal<string | null>(null);
  protected readonly slotsByDay = computed(() => {
    const byDay = new Map<string, Slot[]>();
    for (const slot of this.slots() ?? []) {
      const key = localDate(slot.start);
      byDay.set(key, [...(byDay.get(key) ?? []), slot]);
    }
    return byDay;
  });
  protected readonly slotMarks = computed(() => {
    const marks: Record<string, DayMark[]> = {};
    for (const [date, list] of this.slotsByDay()) {
      const free = list.filter((s) => !s.requestedByMe).length;
      marks[date] = [
        ...(free > 0 ? [{ text: free + (free === 1 ? ' Termin frei' : ' Termine frei'), tone: 'free' as const }] : []),
        ...(list.some((s) => s.requestedByMe) ? [{ text: 'angefragt', tone: 'info' as const }] : []),
      ];
    }
    return marks;
  });
  protected readonly daySlots = computed(() => (this.selectedDay() ? (this.slotsByDay().get(this.selectedDay()!) ?? []) : []));
  protected readonly chosen = signal<Slot | null>(null);
  protected readonly note = signal('');
  protected readonly callback = signal('');

  protected readonly mine = signal<MyRequest[] | null>(null);
  protected readonly confirmCancel = signal<string | null>(null);

  // ---------------------------------------------------------------- team
  protected readonly teamId = signal('');
  protected readonly team = computed(() => this.teams().find((t) => t.id === this.teamId()) ?? null);
  protected readonly teamRequests = signal<TeamRequest[]>([]);
  protected readonly deciding = signal<{ id: string; reason: string } | null>(null);
  protected readonly calendar = signal<TeamCalendar | null>(null);
  /** The team calendar as a month: first day of the month, the picked day, what each day shows. */
  protected readonly calMonth = signal(todayIso().slice(0, 8) + '01');
  protected readonly calDay = signal<string | null>(null);
  protected readonly calendarMarks = computed(() => {
    const marks: Record<string, DayMark[]> = {};
    const add = (date: string, mark: DayMark) => (marks[date] = [...(marks[date] ?? []), mark]);
    const c = this.calendar();
    for (const r of c?.requests ?? []) {
      add(localDate(r.start), { text: `${timeLabel(r.start)} ${r.requesterName}`, tone: r.status === 'confirmed' ? 'free' : 'busy' });
    }
    for (const a of c?.away ?? []) {
      for (const date of datesBetween(a.from, a.to)) {
        add(date, { text: `${a.name}: außer Haus`, tone: 'info' });
      }
    }
    return marks;
  });
  protected readonly dayRequests = computed(() => (this.calendar()?.requests ?? []).filter((r) => localDate(r.start) === this.calDay()));
  protected readonly dayAway = computed(() => (this.calendar()?.away ?? []).filter((a) => a.from <= (this.calDay() ?? '') && (this.calDay() ?? '') <= a.to));
  protected readonly rules = signal<Rule[]>([]);
  /** The month view where the team maintains its office hours: first day of the month, the days of the rules in it and the picked day. */
  protected readonly ruleMonth = signal(todayIso().slice(0, 8) + '01');
  protected readonly occurrences = signal<Occurrence[]>([]);
  protected readonly ruleDay = signal<string | null>(null);
  protected readonly occurrenceMarks = computed(() => {
    const marks: Record<string, DayMark[]> = {};
    for (const o of this.occurrences()) {
      const tone: DayMark['tone'] = o.cancelled ? 'off' : o.requested > 0 ? 'busy' : 'free';
      marks[o.date] = [...(marks[o.date] ?? []), { text: `${o.startTime.slice(0, 5)} ${o.topicName}`, tone }];
    }
    return marks;
  });
  protected readonly dayOccurrences = computed(() => this.occurrences().filter((o) => o.date === this.ruleDay()));
  protected readonly ruleDraft = signal<RuleDraft | null>(null);
  protected readonly away = signal<Away[]>([]);
  protected readonly awayDraft = signal({ from: localDate(new Date()), to: localDate(new Date()), topicId: '' });

  protected readonly weekdays = WEEKDAYS;
  protected readonly statusLabel = statusLabel;
  protected readonly dateTimeLabel = dateTimeLabel;
  protected readonly dayLabel = dayLabel;
  protected readonly formatDate = formatDate;
  protected readonly timeLabel = timeLabel;
  protected readonly ruleText = ruleText;

  constructor() {
    void this.start();
  }

  private async start(): Promise<void> {
    await this.action.run(async () => {
      this.teams.set(await this.api.teams());
      this.teamId.set(this.teams()[0]?.id ?? '');
    });
    const first = this.tabs()[0];
    if (first) {
      await this.open(first.id);
    }
  }

  protected async open(tab: Tab): Promise<void> {
    this.tab.set(tab);
    this.action.clear();
    await this.action.run(async () => {
      switch (tab) {
        case 'ask':
          this.offers.set(await this.api.offers());
          break;
        case 'mine':
          this.mine.set(await this.api.myRequests());
          break;
        case 'team-requests':
          this.teamRequests.set(await this.api.teamRequests(this.teamId()));
          break;
        case 'team-calendar':
          await this.loadCalendar();
          break;
        case 'team-rules':
          await this.reloadRules();
          break;
        case 'team-away':
          this.away.set(await this.api.myAway());
          break;
      }
    });
  }

  protected async selectTeam(event: Event): Promise<void> {
    this.teamId.set((event.target as HTMLSelectElement).value);
    this.ruleDraft.set(null);
    await this.open(this.tab());
  }

  // ---------------------------------------------------------------- asking actions
  protected selectDepartment(event: Event): void {
    this.departmentId.set((event.target as HTMLSelectElement).value);
    this.topicId.set('');
    this.slots.set(null);
    this.chosen.set(null);
    this.selectedDay.set(null);
  }

  protected selectTopic(event: Event): void {
    this.topicId.set((event.target as HTMLSelectElement).value);
    this.chosen.set(null);
    this.selectedDay.set(null);
    this.month.set(this.today().slice(0, 8) + '01');
    void this.loadSlots(true);
  }

  protected changeMonth(month: string): void {
    this.month.set(month);
    this.chosen.set(null);
    this.selectedDay.set(null);
    void this.loadSlots(false);
  }

  protected pickDay(date: string): void {
    this.selectedDay.set(date);
    this.chosen.set(null);
  }

  /** Loads the free slots of the shown month (from today on, at most 60 days ahead); with `jump` the first day with a free slot is selected. */
  protected async loadSlots(jump: boolean): Promise<void> {
    if (!this.departmentId() || !this.topicId()) {
      return;
    }
    await this.action.run(async () => {
      this.slots.set(await this.fetchMonth());
      if (jump) {
        this.selectFirstDay();
      }
    });
  }

  private async fetchMonth(): Promise<Slot[]> {
    const monthStart = this.month();
    const monthEnd = shiftMonth(monthStart, 1);
    const first = monthStart > this.today() ? monthStart : this.today();
    const limit = shiftDays(this.today(), 60);
    const last = shiftDays(monthEnd, -1);
    const to = last < limit ? last : limit;
    return first > to ? [] : this.api.slots(this.departmentId(), this.topicId(), first, to);
  }

  private selectFirstDay(): void {
    const first = [...this.slotsByDay().keys()].sort()[0];
    this.selectedDay.set(first ?? null);
  }

  protected choose(slot: Slot): void {
    this.chosen.set(slot);
    this.action.clear();
  }

  protected setNote(event: Event): void {
    this.note.set((event.target as HTMLTextAreaElement).value);
  }

  protected setCallback(event: Event): void {
    this.callback.set((event.target as HTMLInputElement).value);
  }

  protected async ask(): Promise<void> {
    const slot = this.chosen();
    if (!slot) {
      return;
    }
    const problem = requestProblem(this.note(), this.callback());
    if (problem) {
      this.action.error.set(problem);
      return;
    }
    const done = await this.action.run(async () => {
      await this.api.ask({ departmentId: this.departmentId(), topicId: this.topicId(), ruleId: slot.ruleId, start: slot.start, note: this.note().trim(), callbackNumber: this.callback().trim() });
      await this.loadSlotsQuietly();
    }, 'Deine Anfrage ist eingegangen. Es ist noch keine Zusage: Du bekommst eine Mitteilung, sobald das Team bestätigt oder ablehnt.');
    if (done) {
      this.chosen.set(null);
      this.note.set('');
    }
  }

  private async loadSlotsQuietly(): Promise<void> {
    this.slots.set(await this.fetchMonth());
  }

  protected async cancel(request: MyRequest): Promise<void> {
    if (this.confirmCancel() !== request.id) {
      this.confirmCancel.set(request.id);
      return;
    }
    this.confirmCancel.set(null);
    await this.action.run(async () => {
      await this.api.cancel(request.id);
      this.mine.set(await this.api.myRequests());
    }, 'Die Anfrage ist storniert.');
  }

  /** The calendar file of a request, handed to the browser as a download. */
  protected async downloadIcs(id: string): Promise<void> {
    await this.action.run(async () => {
      const blob = await this.api.ics(id);
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = 'sprechstunde.ics';
      link.click();
      URL.revokeObjectURL(url);
    });
  }

  // ---------------------------------------------------------------- team actions
  protected async confirm(request: TeamRequest): Promise<void> {
    await this.action.run(async () => {
      await this.api.confirm(request.id);
      this.teamRequests.set(await this.api.teamRequests(this.teamId()));
    }, `Bestätigt: ${request.requesterName}, ${dateTimeLabel(request.start)}. Der Termin ist jetzt deiner.`);
  }

  protected startDecline(request: TeamRequest): void {
    this.deciding.set({ id: request.id, reason: '' });
  }

  protected setReason(event: Event): void {
    const reason = (event.target as HTMLInputElement).value;
    this.deciding.update((d) => (d ? { ...d, reason } : d));
  }

  protected async decline(request: TeamRequest): Promise<void> {
    const reason = this.deciding()?.id === request.id ? this.deciding()!.reason.trim() : '';
    // The reason is optional: the person is told about the refusal either way.
    const done = await this.action.run(async () => {
      await this.api.decline(request.id, reason);
      this.teamRequests.set(await this.api.teamRequests(this.teamId()));
    }, 'Die Anfrage ist abgelehnt.');
    if (done) {
      this.deciding.set(null);
    }
  }

  protected async cancelAppointment(request: TeamRequest): Promise<void> {
    await this.action.run(async () => {
      await this.api.cancel(request.id, 'Der Termin muss leider entfallen.');
      await this.open('team-calendar');
    }, 'Der Termin ist abgesagt, die Person wird informiert.');
  }

  // ---- team calendar (month)
  /** Appointments, requests and "Außer Haus" of the shown month (a week more at both ends: the grid shows the days next to the month). */
  private async loadCalendar(): Promise<void> {
    const start = this.calMonth();
    this.calendar.set(await this.api.calendar(this.teamId(), shiftDays(start, -7), shiftDays(shiftMonth(start, 1), 6)));
  }

  protected async changeCalMonth(month: string): Promise<void> {
    this.calMonth.set(month);
    this.calDay.set(null);
    await this.action.run(() => this.loadCalendar());
  }

  protected pickCalDay(date: string): void {
    this.calDay.set(date);
  }

  // ---- rules
  /** Rules and the days they take place in the shown month (a week more at both ends: the grid shows the days next to the month). */
  private async reloadRules(): Promise<void> {
    this.rules.set(await this.api.rules(this.teamId()));
    const start = this.ruleMonth();
    const from = shiftDays(start, -7);
    const to = shiftDays(shiftMonth(start, 1), 6);
    this.occurrences.set(await this.api.occurrences(this.teamId(), from, to));
  }

  protected async changeRuleMonth(month: string): Promise<void> {
    this.ruleMonth.set(month);
    this.ruleDay.set(null);
    await this.action.run(() => this.reloadRules());
  }

  protected pickRuleDay(date: string): void {
    this.ruleDay.set(date);
  }

  /** A new office hour on the picked day: the day is the first date and sets the weekday, the day of the month and "n-th weekday" of the repetition. */
  protected newRuleOn(date: string): void {
    const [y, m, d] = date.split('-').map(Number);
    const weekday = new Date(Date.UTC(y, m - 1, d)).getUTCDay();
    this.newRule();
    this.ruleDraft.update((draft) => (draft ? { ...draft, startDate: date, weekdays: [weekday], weekday, day: d, nth: Math.ceil(d / 7) } : draft));
  }

  protected editRuleOf(o: Occurrence): void {
    const rule = this.rules().find((r) => r.id === o.ruleId);
    if (rule) {
      this.editRule(rule);
    }
  }

  protected async cancelOccurrence(o: Occurrence): Promise<void> {
    await this.action.run(async () => {
      await this.api.cancelDate(this.teamId(), o.ruleId, o.date);
      await this.reloadRules();
    }, `Der Termin am ${formatDate(o.date)} entfällt. Anfragen dafür werden abgesagt.`);
  }

  protected async restoreOccurrence(o: Occurrence): Promise<void> {
    await this.action.run(async () => {
      await this.api.restoreDate(this.teamId(), o.ruleId, o.date);
      await this.reloadRules();
    }, `Der Termin am ${formatDate(o.date)} wird wieder angeboten.`);
  }

  protected async deleteRuleOf(o: Occurrence): Promise<void> {
    const rule = this.rules().find((r) => r.id === o.ruleId);
    if (rule) {
      await this.deleteRule(rule);
    }
  }

  protected newRule(): void {
    this.ruleDraft.set(emptyRule(this.team()?.topics.find((t) => t.isActive)?.id ?? ''));
  }

  protected editRule(rule: Rule): void {
    this.ruleDraft.set({
      id: rule.id,
      topicId: rule.topicId,
      startDate: rule.startDate,
      startTime: rule.startTime,
      endTime: rule.endTime,
      slotMinutes: rule.slotMinutes,
      frequency: rule.frequency,
      interval: rule.interval,
      weekdays: [...rule.weekdays],
      mode: (rule.mode === 'none' ? 'dayofmonth' : rule.mode) as RuleDraft['mode'],
      day: rule.day,
      nth: rule.nth,
      weekday: rule.weekday,
      end: rule.until ? 'until' : rule.count ? 'count' : 'never',
      until: rule.until ?? '',
      count: rule.count ?? 10,
    });
  }

  protected setRule(field: keyof RuleDraft, event: Event): void {
    const element = event.target as HTMLInputElement | HTMLSelectElement;
    const numeric: (keyof RuleDraft)[] = ['slotMinutes', 'interval', 'day', 'nth', 'weekday', 'count'];
    const value = numeric.includes(field) ? Number(element.value) : element.value;
    this.ruleDraft.update((d) => (d ? ({ ...d, [field]: value } as RuleDraft) : d));
  }

  protected toggleWeekday(day: number, event: Event): void {
    const on = (event.target as HTMLInputElement).checked;
    this.ruleDraft.update((d) => (d ? { ...d, weekdays: on ? [...new Set([...d.weekdays, day])] : d.weekdays.filter((w) => w !== day) } : d));
  }

  protected async saveRule(): Promise<void> {
    const draft = this.ruleDraft();
    if (!draft) {
      return;
    }
    if (!draft.topicId) {
      this.action.error.set('Bitte einen Themenbereich wählen.');
      return;
    }
    const done = await this.action.run(async () => {
      await this.api.saveRule(this.teamId(), draft);
      await this.reloadRules();
    }, 'Die Sprechstunde ist gespeichert.');
    if (done) {
      this.ruleDraft.set(null);
    }
  }

  protected async deleteRule(rule: Rule): Promise<void> {
    await this.action.run(async () => {
      await this.api.deleteRule(this.teamId(), rule.id);
      await this.reloadRules();
    }, 'Die Sprechstunde ist entfernt. Offene Anfragen dafür werden abgesagt.');
  }

  protected async cancelDate(rule: Rule, event: Event): Promise<void> {
    const input = (event.target as HTMLElement).closest('[data-testid="cancel-date-form"]')?.querySelector<HTMLInputElement>('input');
    const date = input?.value ?? '';
    if (!date) {
      this.action.error.set('Bitte den Tag wählen, der entfallen soll.');
      return;
    }
    await this.action.run(async () => {
      await this.api.cancelDate(this.teamId(), rule.id, date);
      await this.reloadRules();
    }, `Der Termin am ${formatDate(date)} entfällt. Anfragen dafür werden abgesagt.`);
  }

  protected async restoreDate(rule: Rule, date: string): Promise<void> {
    await this.action.run(async () => {
      await this.api.restoreDate(this.teamId(), rule.id, date);
      await this.reloadRules();
    });
  }

  // ---- away
  protected setAway(field: 'from' | 'to' | 'topicId', event: Event): void {
    const value = (event.target as HTMLInputElement | HTMLSelectElement).value;
    this.awayDraft.update((d) => ({ ...d, [field]: value }));
  }

  protected async addAway(): Promise<void> {
    const draft = this.awayDraft();
    if (!draft.from || !draft.to || draft.to < draft.from) {
      this.action.error.set('Bitte von und bis angeben, das Ende nicht vor dem Beginn.');
      return;
    }
    await this.action.run(async () => {
      await this.api.addAway(draft.from, draft.to, draft.topicId || null);
      this.away.set(await this.api.myAway());
    }, 'Du bist als „Außer Haus“ eingetragen. Deine Termine in dieser Zeit entfallen, die Sprechstunden bleiben bestehen.');
  }

  protected async removeAway(a: Away): Promise<void> {
    await this.action.run(async () => {
      await this.api.deleteAway(a.id);
      this.away.set(await this.api.myAway());
    });
  }
}
