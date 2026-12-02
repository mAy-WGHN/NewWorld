import { Absence } from '../absences/absence-models';
import { MyTask } from '../checklists/checklist.api';
import { QuizMyAssignment } from '../quiz/quiz-models';
import { Upcoming } from '../office-hours/office-hours.api';
import { MyTraining } from '../trainings/trainings.api';
import {
  AGENDA_KINDS,
  AgendaEntry,
  KIND_META,
  buildIcs,
  groupEntries,
  isRunning,
  itCheckEntries,
  limitGroups,
  monthMarks,
  officeHourEntries,
  quizEntries,
  taskEntries,
  teamAbsenceEntries,
  tileOf,
  trainingEntries,
  vacationEntries,
  weekEnd,
} from './agenda-models';

const absence = (patch: Partial<Absence>): Absence => ({ id: 'a1', employeeId: 'e1', type: 'Vacation', status: 'Approved', from: '2026-12-21', to: '2026-12-31', certificateStatus: null, certifiedThrough: null, ...patch }) as Absence;

const TODAY = '2026-11-04'; // a Wednesday

describe('vacationEntries', () => {
  it('lists future and running vacation (requested or approved) with the period and the state', () => {
    const result = vacationEntries(
      [absence({ id: 'late' }), absence({ id: 'running', from: '2026-11-02', to: '2026-11-06' }), absence({ id: 'asked', status: 'Requested', from: '2026-11-20', to: '2026-11-22' })],
      TODAY,
    );

    expect(result.map((e) => e.id)).toEqual(['vacation:late', 'vacation:running', 'vacation:asked']);
    expect(result[2]).toMatchObject({ kind: 'vacation', title: 'Urlaub', detail: '20.11.2026 – 22.11.2026', note: 'Beantragt', link: '/my-vacation', date: '2026-11-20', endDate: '2026-11-22', deadline: false });
  });

  it('leaves out the past, other states, sick notes and open ends', () => {
    const result = vacationEntries(
      [
        absence({ id: 'past', from: '2026-10-01', to: '2026-10-05' }),
        absence({ id: 'yesterday', from: '2026-11-01', to: '2026-11-03' }),
        absence({ id: 'rejected', status: 'Rejected' }),
        absence({ id: 'withdrawn', status: 'Withdrawn' }),
        absence({ id: 'sick', type: 'Sickness', status: 'Reported', to: null }),
        absence({ id: 'today', from: '2026-11-04', to: '2026-11-04' }),
      ],
      TODAY,
    );

    expect(result.map((e) => e.id)).toEqual(['vacation:today']);
  });
});

describe('officeHourEntries', () => {
  const asked: Upcoming = { id: 'u1', start: '2099-04-10T11:00:00Z', end: '2099-04-10T11:20:00Z', departmentName: 'Personal', topicName: 'Urlaub', role: 'requester', otherName: 'Anna Admin', callbackNumber: '0821 1', outlookLink: '' };

  it('describes a confirmed office hour for the person who asked and for the one who confirmed it, with start and end', () => {
    const [mine, theirs] = officeHourEntries([asked, { ...asked, id: 'u2', role: 'confirmer', otherName: 'Erika Mustermann', callbackNumber: '0821 2' }], new Date('2099-01-01'));

    expect(mine).toMatchObject({ kind: 'office-hours', title: 'Sprechstunde Personal: Urlaub', link: '/office-hours', note: 'Bestätigt von Anna Admin, du wirst angerufen', deadline: false });
    expect(mine.time).toMatch(/^\d\d:\d\d$/);
    expect(mine.endTime).toMatch(/^\d\d:\d\d$/);
    expect(mine.detail).toContain('telefonisch');
    expect(theirs.note).toBe('Du hast bestätigt: Erika Mustermann, Rückruf unter 0821 2');
  });

  it('leaves out what is over', () => {
    expect(officeHourEntries([asked], new Date('2099-04-10T11:21:00Z'))).toEqual([]);
    expect(officeHourEntries([asked], new Date('2099-04-10T11:19:00Z'))).toHaveLength(1);
  });
});

describe('deadlines', () => {
  const quiz = (patch: Partial<QuizMyAssignment>): QuizMyAssignment => ({ id: 'q1', reason: 'initial', dueOn: '2026-11-18', state: 'open', overdue: false, createdAt: '', completedAt: null, segments: [], openRunId: null, runs: [], ...patch });
  const training = (patch: Partial<MyTraining>): MyTraining => ({ assignmentId: 't1', courseId: 'c1', name: 'Gesundheitsbelehrung', dueOn: '2026-11-10', state: 'open', overdue: false, needsReading: true, ...patch }) as MyTraining;
  const task = (patch: Partial<MyTask>): MyTask => ({ itemId: 'i1', checklistId: 'l1', employeeId: 'e2', personName: 'Ben Beispiel', kind: 'onboarding', title: 'Zugang einrichten', description: null, dueOn: '2026-11-06', overdue: false, ...patch });

  it('are deadlines of their own kind and leave out what is overdue or done (that is told as a reminder)', () => {
    expect(quizEntries([quiz({}), quiz({ id: 'q2', overdue: true, dueOn: '2026-11-01' }), quiz({ id: 'q3', state: 'passed' })], TODAY).map((e) => e.id)).toEqual(['quiz:q1']);
    expect(trainingEntries([training({}), training({ assignmentId: 't2', overdue: true }), training({ assignmentId: 't3', state: 'done' })], TODAY).map((e) => e.id)).toEqual(['training:t1']);
    expect(taskEntries([task({}), task({ itemId: 'i2', overdue: true })], TODAY).map((e) => e.id)).toEqual(['task:i1']);
    expect(itCheckEntries({ status: 'open', dueOn: '2026-11-10', monthName: 'November 2026' }, TODAY)).toHaveLength(1);
    expect(itCheckEntries({ status: 'overdue', dueOn: '2026-11-01', monthName: 'November 2026' }, TODAY)).toEqual([]);
    expect(itCheckEntries({ status: 'done', dueOn: '2026-11-10', monthName: 'November 2026' }, TODAY)).toEqual([]);
    expect(itCheckEntries(null, TODAY)).toEqual([]);
  });

  it('say what to do and until when, and where to do it', () => {
    expect(quizEntries([quiz({ segments: [{ id: 's', name: 'Kasse' }] })], TODAY)[0]).toMatchObject({ title: 'Quiz wiederholen', detail: 'bis 18.11.2026', note: 'Kasse', link: '/quiz', deadline: true });
    expect(quizEntries([quiz({})], TODAY)[0]).toMatchObject({ title: 'Quiz beantworten', note: 'Das ganze Quiz' });
    expect(trainingEntries([training({})], TODAY)[0]).toMatchObject({ title: 'Schulung: Gesundheitsbelehrung', note: 'Unterlage lesen, dann das Quiz', link: '/trainings', deadline: true });
    expect(trainingEntries([training({ needsReading: false })], TODAY)[0].note).toBe('Quiz ablegen');
    expect(taskEntries([task({ kind: 'offboarding' })], TODAY)[0]).toMatchObject({ note: 'Austritt: Ben Beispiel', link: '/tasks', deadline: true });
    expect(itCheckEntries({ status: 'open', dueOn: '2026-11-10', monthName: 'November 2026' }, TODAY)[0]).toMatchObject({ title: 'Sicherheitscheck November 2026', link: '/it-check', deadline: true });
  });

  it('keep a deadline that is today', () => {
    expect(quizEntries([quiz({ dueOn: TODAY })], TODAY)).toHaveLength(1);
  });
});

describe('teamAbsenceEntries', () => {
  const row = (employeeId: string, name: string, kind: string | null, from: string, to: string | null) => ({ employeeName: name, period: { employeeId, from, to, status: 'Unavailable', kind } });

  it('shows who is absent as "abwesend" only, whatever the kind, and leaves out the own and what is over', () => {
    const result = teamAbsenceEntries(
      [
        row('e2', 'Ben Beispiel', null, '2026-11-09', '2026-11-13'),
        row('e3', 'Rita Revisorin', 'KRANK', '2026-11-09', '2026-11-13'),
        row('e1', 'Ich selbst', null, '2026-11-09', '2026-11-13'),
        row('e4', 'Vor Tagen', null, '2026-10-01', '2026-10-05'),
        row('e6', 'Offen', null, '2026-11-09', null),
      ],
      TODAY,
      'e1',
    );

    expect(result.map((e) => e.title)).toEqual(['Ben Beispiel: abwesend', 'Rita Revisorin: abwesend', 'Offen: abwesend']);
    expect(result[0]).toMatchObject({ kind: 'team-absence', detail: '09.11.2026 – 13.11.2026', link: '/team-absences', date: '2026-11-09', endDate: '2026-11-13', note: '' });
    expect(JSON.stringify(result)).not.toContain('KRANK'); // a kind that is sent is never passed on
  });
});

describe('kinds', () => {
  it('are the same everywhere: only the vacation of the team is about others, and the deadlines are marked', () => {
    expect(AGENDA_KINDS.filter((k) => KIND_META[k].team)).toEqual(['team-absence']);
    expect(AGENDA_KINDS.filter((k) => KIND_META[k].deadline)).toEqual(['quiz', 'training', 'it-check', 'task']);
    for (const kind of AGENDA_KINDS) {
      expect(KIND_META[kind].label.length).toBeGreaterThan(0);
      expect(KIND_META[kind].description.length).toBeGreaterThan(0);
    }
  });
});

describe('weekEnd', () => {
  it('is the Sunday of the week, over the change of the month, the year and the leap day', () => {
    expect(weekEnd('2026-11-04')).toBe('2026-11-08'); // Wednesday
    expect(weekEnd('2026-11-08')).toBe('2026-11-08'); // Sunday itself
    expect(weekEnd('2026-11-09')).toBe('2026-11-15'); // Monday
    expect(weekEnd('2026-12-30')).toBe('2027-01-03');
    expect(weekEnd('2028-02-28')).toBe('2028-03-05'); // 29 February exists in 2028
    expect(weekEnd('2027-02-26')).toBe('2027-02-28'); // 2027 has none
  });
});

describe('groupEntries', () => {
  const e = (id: string, date: string, extra: Partial<AgendaEntry> = {}): AgendaEntry => ({ id, kind: 'task', title: id, detail: '', note: '', link: '/tasks', date, endDate: null, time: null, endTime: null, deadline: true, ...extra });

  it('puts today (and what is running), the rest of the week and later into their groups, soonest first', () => {
    const groups = groupEntries(
      [e('later', '2026-11-20'), e('week', '2026-11-07'), e('today-late', '2026-11-04', { time: '15:00' }), e('today-early', '2026-11-04', { time: '09:00' }), e('running', '2026-11-02', { endDate: '2026-11-06' }), e('sunday', '2026-11-08'), e('monday', '2026-11-09')],
      TODAY,
    );

    expect(groups.map((g) => [g.key, g.label, g.entries.map((x) => x.id)])).toEqual([
      ['today', 'Heute', ['running', 'today-early', 'today-late']],
      ['week', 'Diese Woche', ['week', 'sunday']],
      ['later', 'Später', ['monday', 'later']],
    ]);
  });

  it('leaves out what is over and empty groups', () => {
    expect(groupEntries([e('past', '2026-11-03'), e('ended', '2026-11-01', { endDate: '2026-11-03' })], TODAY)).toEqual([]);
    expect(groupEntries([e('later', '2026-12-01')], TODAY).map((g) => g.key)).toEqual(['later']);
  });

  it('knows what is running: begun before today and not over', () => {
    expect(isRunning(e('a', '2026-11-02', { endDate: '2026-11-04' }), TODAY)).toBe(true);
    expect(isRunning(e('a', '2026-11-02', { endDate: '2026-11-03' }), TODAY)).toBe(false);
    expect(isRunning(e('a', '2026-11-04', { endDate: '2026-11-06' }), TODAY)).toBe(false); // starts today: that is not "running"
    expect(isRunning(e('a', '2026-11-02'), TODAY)).toBe(false);
  });

  it('limits the entries over the groups and drops the groups that are left empty', () => {
    const groups = groupEntries([e('a', '2026-11-04'), e('b', '2026-11-05'), e('c', '2026-11-06'), e('d', '2026-11-20')], TODAY);

    expect(limitGroups(groups, 2).map((g) => g.entries.map((x) => x.id))).toEqual([['a'], ['b']]);
    expect(limitGroups(groups, 3).map((g) => g.key)).toEqual(['today', 'week']);
    expect(limitGroups(groups, 0)).toEqual([]);
    expect(limitGroups(groups, 10).flatMap((g) => g.entries)).toHaveLength(4);
  });
});

describe('tileOf', () => {
  it('abbreviates every month in German', () => {
    const months = Array.from({ length: 12 }, (_, i) => tileOf(`2027-${String(i + 1).padStart(2, '0')}-10`).month);

    expect(months).toEqual(['JAN', 'FEB', 'MÄR', 'APR', 'MAI', 'JUN', 'JUL', 'AUG', 'SEP', 'OKT', 'NOV', 'DEZ']);
    expect(tileOf('2026-11-04')).toEqual({ month: 'NOV', day: 4 });
  });
});

describe('monthMarks', () => {
  const e = (id: string, date: string, extra: Partial<AgendaEntry> = {}): AgendaEntry => ({ id, kind: 'vacation', title: id, detail: '', note: '', link: '/', date, endDate: null, time: null, endTime: null, deadline: false, ...extra });

  it('marks every day of a period and shows deadlines as busy, appointments with their time', () => {
    const marks = monthMarks([e('v', '2026-11-30', { endDate: '2026-12-02' }), e('q', '2026-12-01', { kind: 'quiz', deadline: true }), e('s', '2026-12-01', { kind: 'office-hours', time: '11:00' })]);

    expect(Object.keys(marks).sort()).toEqual(['2026-11-30', '2026-12-01', '2026-12-02']);
    expect(marks['2026-12-01'].map((m) => [m.text, m.tone])).toEqual([
      ['Urlaub', 'info'],
      ['Quiz', 'busy'],
      ['11:00 Sprechstunde', 'info'],
    ]);
  });

  it('marks at most a month of one period', () => {
    expect(Object.keys(monthMarks([e('long', '2026-01-01', { endDate: '2026-12-31' })]))).toHaveLength(31);
  });
});

describe('buildIcs', () => {
  const now = new Date('2026-11-04T08:09:10Z');
  const e = (id: string, date: string, extra: Partial<AgendaEntry> = {}): AgendaEntry => ({ id, kind: 'vacation', title: id, detail: '', note: '', link: '/', date, endDate: null, time: null, endTime: null, deadline: false, ...extra });

  it('writes a calendar with CRLF lines, whole days with an exclusive end and appointments with their times', () => {
    const text = buildIcs([e('vacation:1', '2026-12-30', { endDate: '2027-01-02', title: 'Urlaub', detail: '30.12.2026 – 02.01.2027', note: 'Genehmigt' }), e('office-hours:2', '2026-11-10', { time: '11:00', endTime: '11:20' })], now);

    expect(text.startsWith('BEGIN:VCALENDAR\r\n')).toBe(true);
    expect(text.endsWith('END:VCALENDAR\r\n')).toBe(true);
    expect(text).toContain('UID:vacation:1@newworld');
    expect(text).toContain('DTSTAMP:20261104T080910Z');
    expect(text).toContain('DTSTART;VALUE=DATE:20261230');
    expect(text).toContain('DTEND;VALUE=DATE:20270103'); // the end day is not included: the day after the last day
    expect(text).toContain('DESCRIPTION:30.12.2026 – 02.01.2027 – Genehmigt');
    expect(text).toContain('DTSTART:20261110T110000');
    expect(text).toContain('DTEND:20261110T112000');
    expect(text.match(/BEGIN:VEVENT/g)).toHaveLength(2);
  });

  it('ends a one-day entry on the next day, also over the leap day, and escapes the characters of the format', () => {
    expect(buildIcs([e('a', '2028-02-28')], now)).toContain('DTEND;VALUE=DATE:20280229');
    expect(buildIcs([e('b', '2028-02-29')], now)).toContain('DTEND;VALUE=DATE:20280301');
    expect(buildIcs([e('c', '2026-11-10', { title: 'Eins, zwei; drei\nvier \\ fünf' })], now)).toContain('SUMMARY:Eins\\, zwei\\; drei\\nvier \\\\ fünf');
  });

  it('writes an empty calendar for nothing', () => {
    expect(buildIcs([], now)).not.toContain('BEGIN:VEVENT');
  });
});
