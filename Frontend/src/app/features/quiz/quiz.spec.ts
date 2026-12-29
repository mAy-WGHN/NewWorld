import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AuthService } from '../../core/auth/auth.service';
import { PrivilegeSet } from '../../core/auth/privileges';
import { QuizManagePage } from './quiz-manage.page';
import {
  QuizMyAssignment,
  QuizPerson,
  QuizQuestion,
  QuizResult,
  QuizRun,
  QuizSegment,
  countsText,
  decisionText,
  formatDate,
  outcomeLabel,
  questionProblem,
  quizError,
  settingsProblem,
  statusLabel,
} from './quiz-models';
import { QuizApi } from './quiz.api';
import { QuizPage } from './quiz.page';

const grant = (...keys: string[]) => new PrivilegeSet(keys.map((key) => ({ key, unrestricted: true, storeIds: [], employeeIds: [] })));

const assignment = (patch: Partial<QuizMyAssignment> = {}): QuizMyAssignment => ({
  id: 'a1',
  reason: 'initial',
  dueOn: '2026-12-11',
  state: 'open',
  overdue: false,
  createdAt: '2026-11-27T08:00:00Z',
  completedAt: null,
  segments: [],
  openRunId: null,
  runs: [],
  ...patch,
});

const run = (): QuizRun => ({
  id: 'r1',
  assignmentId: 'a1',
  startedAt: '2026-11-27T09:00:00Z',
  submittedAt: null,
  segments: [{ segmentId: 's1', name: 'Sales', asked: 2 }],
  questions: [
    { id: 'q1', segmentId: 's1', position: 0, text: 'Wie hoch ist der Rabatt?', kind: 'singlechoice', options: [{ id: 'o1', text: '5 %', selected: false }, { id: 'o2', text: '10 %', selected: false }] },
    { id: 'q2', segmentId: 's1', position: 1, text: 'Welche Karten gelten?', kind: 'multiplechoice', options: [{ id: 'o3', text: 'A', selected: false }, { id: 'o4', text: 'B', selected: false }] },
  ],
});

const result = (patch: Partial<QuizResult> = {}): QuizResult => ({
  runId: 'r1',
  submittedAt: '2026-11-27T09:30:00Z',
  score: { correct: 1, asked: 2 },
  segments: [{ segmentId: 's1', name: 'Sales', asked: 2, correct: 1, wrong: 1, underReview: 0, threshold: 2, outcome: 'failed' }],
  questions: [
    { id: 'q1', segmentId: 's1', position: 0, text: 'Wie hoch ist der Rabatt?', kind: 'singlechoice', grade: 'correct', options: [{ id: 'o1', text: '5 %', correct: false, selected: false }, { id: 'o2', text: '10 %', correct: true, selected: true }], appeal: null },
    { id: 'q2', segmentId: 's1', position: 1, text: 'Welche Karten gelten?', kind: 'multiplechoice', grade: 'wrong', options: [{ id: 'o3', text: 'A', correct: true, selected: false }, { id: 'o4', text: 'B', correct: false, selected: true }], appeal: null },
  ],
  decision: 'repeatsegments',
  repeatSegmentIds: ['s1'],
  nextDueOn: '2026-12-11',
  ...patch,
});

const segment = (patch: Partial<QuizSegment> = {}): QuizSegment => ({
  id: 's1',
  key: 'sales',
  name: 'Sales',
  isActive: true,
  questionsPerRun: 2,
  passThreshold: 1,
  activeQuestions: 4,
  totalQuestions: 5,
  notSetUp: false,
  bankIsSmall: true,
  ...patch,
});

const question = (patch: Partial<QuizQuestion> = {}): QuizQuestion => ({
  id: 'q1',
  text: 'Wie hoch ist der Rabatt?',
  kind: 'singlechoice',
  isActive: true,
  changedAt: '2026-11-27T08:00:00Z',
  options: [{ id: 'o1', text: '5 %', correct: false }, { id: 'o2', text: '10 %', correct: true }],
  ...patch,
});

const person = (patch: Partial<QuizPerson> = {}): QuizPerson => ({
  employeeId: 'e1',
  name: 'Erika Mustermann',
  homeStoreId: 's10',
  status: 'overdue',
  dueOn: '2026-11-20',
  lastCompletedAt: null,
  score: null,
  sharedFailedSegments: [],
  ...patch,
});

describe('quiz models', () => {
  it('writes the counts with "zu prüfen" only when there is one', () => {
    expect(countsText(87, 12, 0)).toBe('87 richtig, 12 falsch');
    expect(countsText(87, 12, 1)).toBe('87 richtig, 12 falsch, 1 zu prüfen');
  });

  it('names states and outcomes in German and leaves unknown ones as they are', () => {
    expect(statusLabel('overdue')).toBe('Überfällig');
    expect(statusLabel('neu')).toBe('neu');
    expect(outcomeLabel('failed')).toBe('Nicht bestanden');
  });

  it('formats a date without a time and leaves a broken value', () => {
    expect(formatDate('2026-11-27')).toBe('27.11.2026');
    expect(formatDate('kaputt')).toBe('kaputt');
  });

  it('tells what the result means: passed, one segment again, everything again, or still open', () => {
    expect(decisionText(result({ decision: 'passed' }))).toContain('Bestanden');
    expect(decisionText(result())).toBe('Nicht bestanden: bitte Sales wiederholen bis 11.12.2026.'.replace('11.12.2026', '11.12.2026'));
    expect(decisionText(result({ decision: 'repeatall', nextDueOn: null }))).toBe('Nicht bestanden: bitte das ganze Quiz wiederholen.');
    expect(decisionText(result({ decision: 'undecided' }))).toContain('Einsprüchen');
  });

  it('knows what a question needs before the service says it', () => {
    const base = { text: 'Frage?', kind: 'singlechoice' as const, options: [{ text: 'a', correct: true }, { text: 'b', correct: false }] };
    expect(questionProblem(base)).toBeNull();
    expect(questionProblem({ ...base, text: ' ' })).toContain('Frage');
    expect(questionProblem({ ...base, options: [{ text: 'a', correct: true }] })).toContain('2 bis 10');
    expect(questionProblem({ ...base, options: [{ text: 'a', correct: true }, { text: 'A', correct: false }] })).toContain('denselben Text');
    expect(questionProblem({ ...base, options: [{ text: 'a', correct: false }, { text: 'b', correct: false }] })).toContain('genau eine');
    expect(questionProblem({ ...base, options: [{ text: 'a', correct: true }, { text: 'b', correct: true }] })).toContain('genau eine');
    expect(questionProblem({ ...base, kind: 'multiplechoice', options: [{ text: 'a', correct: true }, { text: 'b', correct: true }] })).toBeNull();
    expect(questionProblem({ ...base, kind: 'multiplechoice', options: [{ text: 'a', correct: false }, { text: 'b', correct: false }] })).toContain('mindestens eine');
  });

  it('checks n and k against the active questions like the service', () => {
    expect(settingsProblem(0, 0, 4)).toBeNull(); // not set up
    expect(settingsProblem(2, 1, 4)).toBeNull();
    expect(settingsProblem(5, 1, 4)).toContain('nur 4 aktive');
    expect(settingsProblem(2, 3, 4)).toContain('höchstens 2');
    expect(settingsProblem(0, 1, 4)).toContain('mindestens 1');
  });

  it('takes the messages of the service for a failed call', () => {
    const conflict = new HttpErrorResponse({ status: 409, error: { success: false, message: 'Das Quiz wurde schon abgegeben.', errors: [] } });
    expect(quizError(conflict)).toBe('Das Quiz wurde schon abgegeben.');
    expect(quizError(new Error('boom'))).toContain('nicht geklappt');
  });
});

describe('QuizApi', () => {
  let api: QuizApi;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    api = TestBed.inject(QuizApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('unwraps my obligations', async () => {
    const done = api.mine();
    http.expectOne('/svc/portal/api/quiz/me').flush({ success: true, data: { items: [assignment()] } });
    expect(await done).toEqual([assignment()]);
  });

  it('starts a run, saves answers and submits', async () => {
    const started = api.startRun('a1');
    const start = http.expectOne('/svc/portal/api/quiz/runs');
    expect(start.request.body).toEqual({ assignmentId: 'a1' });
    start.flush({ success: true, data: run() });
    await started;

    const saved = api.saveAnswers('r1', [{ questionId: 'q1', optionIds: ['o1'] }]);
    const save = http.expectOne('/svc/portal/api/quiz/runs/r1');
    expect(save.request.method).toBe('PUT');
    expect(save.request.body).toEqual({ answers: [{ questionId: 'q1', optionIds: ['o1'] }] });
    save.flush({ success: true, data: run() });
    await saved;

    const submitted = api.submit('r1');
    const submit = http.expectOne('/svc/portal/api/quiz/runs/r1/submit');
    expect(submit.request.method).toBe('POST');
    submit.flush({ success: true, data: result() });
    expect((await submitted).score.asked).toBe(2);
  });

  it('sends an appeal with its reason to the question', async () => {
    const done = api.appeal('r1', 'q2', 'Unklar.');
    const request = http.expectOne('/svc/portal/api/quiz/runs/r1/questions/q2/appeal');
    expect(request.request.body).toEqual({ reason: 'Unklar.' });
    request.flush({ success: true, data: { id: 'p1', state: 'open', reason: 'Unklar.', decisionReason: null } });
    expect((await done).state).toBe('open');
  });

  it('creates and changes questions and takes them out', async () => {
    const draft = { id: null, text: ' Frage? ', kind: 'singlechoice' as const, options: [{ text: ' a ', correct: true }, { text: 'b', correct: false }] };
    const created = api.saveQuestion('sales', draft, true);
    const create = http.expectOne('/svc/portal/api/quiz/segments/sales/questions');
    expect(create.request.method).toBe('POST');
    expect(create.request.body).toEqual({ text: 'Frage?', kind: 'singlechoice', isActive: true, options: [{ text: 'a', correct: true }, { text: 'b', correct: false }] });
    create.flush({ success: true, data: question() });
    await created;

    const changed = api.saveQuestion('sales', { ...draft, id: 'q1' });
    const change = http.expectOne('/svc/portal/api/quiz/segments/sales/questions/q1');
    expect(change.request.method).toBe('PUT');
    change.flush({ success: true, data: question() });
    await changed;

    const out = api.takeOutQuestion('sales', 'q1');
    const del = http.expectOne('/svc/portal/api/quiz/segments/sales/questions/q1');
    expect(del.request.method).toBe('DELETE');
    del.flush({});
    await out;
  });

  it('decides an appeal and asks for all appeals when wanted', async () => {
    const decided = api.decide('sales', 'p1', false, 'Eindeutig.');
    const decide = http.expectOne('/svc/portal/api/quiz/segments/sales/appeals/p1/decide');
    expect(decide.request.body).toEqual({ accept: false, reason: 'Eindeutig.' });
    decide.flush({ success: true, data: {} });
    await decided;

    const all = api.appeals('sales', true);
    const request = http.expectOne((r) => r.url === '/svc/portal/api/quiz/segments/sales/appeals');
    expect(request.request.params.get('state')).toBe('all');
    request.flush({ success: true, data: [] });
    expect(await all).toEqual([]);
  });

  it('asks for the people with a search text and triggers the whole quiz', async () => {
    const people = api.people('erik');
    const list = http.expectOne((r) => r.url === '/svc/portal/api/quiz/people');
    expect(list.request.params.get('query')).toBe('erik');
    list.flush({ success: true, data: [person()] });
    expect(await people).toHaveLength(1);

    const assigned = api.assign(['e1']);
    const assign = http.expectOne('/svc/portal/api/quiz/assignments');
    expect(assign.request.body).toEqual({ employeeIds: ['e1'] });
    assign.flush({ success: true, data: { created: [], skipped: ['e1'] } });
    expect((await assigned).skipped).toEqual(['e1']);
  });
});

describe('QuizPage', () => {
  let api: Record<'mine' | 'startRun' | 'saveAnswers' | 'submit' | 'result' | 'appeal', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<QuizPage>;
  let root: HTMLElement;

  async function settle(): Promise<void> {
    for (let i = 0; i < 4; i++) {
      await fixture.whenStable();
      await new Promise((r) => setTimeout(r));
    }
  }

  async function create(): Promise<void> {
    TestBed.configureTestingModule({
      providers: [
        { provide: QuizApi, useValue: api },
        { provide: AuthService, useValue: { privileges: signal(grant('quiz:take-own')) } },
      ],
    });
    fixture = TestBed.createComponent(QuizPage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  const q = <T extends Element = HTMLElement>(selector: string): T | null => root.querySelector<T>(selector);
  const all = (selector: string) => [...root.querySelectorAll<HTMLElement>(selector)];
  const click = async (element: HTMLElement | null) => {
    element!.click();
    await settle();
  };

  beforeEach(() => {
    api = {
      mine: vi.fn().mockResolvedValue([assignment()]),
      startRun: vi.fn().mockResolvedValue(run()),
      saveAnswers: vi.fn().mockResolvedValue(run()),
      submit: vi.fn().mockResolvedValue(result()),
      result: vi.fn().mockResolvedValue(result()),
      appeal: vi.fn().mockResolvedValue({ id: 'p1', state: 'open', reason: 'x', decisionReason: null }),
    };
  });

  it('says so when nothing is assigned', async () => {
    api.mine.mockResolvedValue([]);
    await create();

    expect(q('[data-testid="empty"]')).not.toBeNull();
  });

  it('shows the open quiz with its due date and marks an overdue one', async () => {
    api.mine.mockResolvedValue([assignment({ overdue: true, segments: [{ id: 's1', name: 'Sales' }] })]);
    await create();

    const row = q('[data-testid="open-assignment"]')!;
    expect(row.textContent).toContain('Wiederholung: Sales');
    expect(row.textContent).toContain('11.12.2026');
    expect(q('[data-testid="overdue"]')).not.toBeNull();
    expect(row.querySelector('[data-action="start"]')!.textContent).toContain('Quiz starten');
  });

  it('offers to continue a run that was begun', async () => {
    api.mine.mockResolvedValue([assignment({ openRunId: 'r1' })]);
    await create();

    expect(q('[data-action="start"]')!.textContent).toContain('Fortsetzen');
  });

  it('takes a run: answers are saved on the way and a submitted run shows the result', async () => {
    await create();
    await click(q('[data-action="start"]'));

    expect(api.startRun).toHaveBeenCalledWith('a1');
    expect(all('[data-testid="question"]')).toHaveLength(2);
    expect(all('input[type="radio"]')).toHaveLength(2); // single choice
    expect(all('input[type="checkbox"]')).toHaveLength(2); // multiple choice
    expect(q('[data-testid="progress"]')!.textContent).toContain('0 von 2');

    await click(all('input[type="radio"]')[1]);
    expect(api.saveAnswers).toHaveBeenCalledWith('r1', [{ questionId: 'q1', optionIds: ['o2'] }]);
    expect(q('[data-testid="progress"]')!.textContent).toContain('1 von 2');

    await click(q('[data-testid="submit"]'));
    expect(q('[data-action="submit-confirm"]')).not.toBeNull(); // asks first, with the open question
    await click(q('[data-action="submit-confirm"]'));

    expect(api.submit).toHaveBeenCalledWith('r1');
    expect(q('[data-testid="score"]')!.textContent).toContain('1/2');
    expect(q('[data-testid="decision"]')!.textContent).toContain('Sales wiederholen');
  });

  it('opens a segment of the result to see the own choice and the right answer, and appeals a wrong question', async () => {
    api.mine.mockResolvedValue([assignment({ state: 'passed', completedAt: '2026-11-27T10:00:00Z', runs: [{ id: 'r1', startedAt: '2026-11-27T09:00:00Z', submittedAt: '2026-11-27T09:30:00Z' }] })]);
    await create();
    await click(q('[data-action="result"]'));

    expect(api.result).toHaveBeenCalledWith('r1');
    expect(q('[data-testid="segment-counts"]')!.textContent).toBe('1 richtig, 1 falsch');
    expect(q('[data-testid="segment-outcome"]')!.textContent).toContain('Nicht bestanden');
    expect(all('[data-testid="result-question"]')).toHaveLength(0); // closed

    await click(q('[data-testid="segment-toggle"]'));
    expect(all('[data-testid="result-question"]')).toHaveLength(2);
    expect(all('[data-testid="result-option"]').some((o) => o.textContent!.includes('(richtig)'))).toBe(true);
    expect(all('[data-action="appeal"]')).toHaveLength(1); // only the wrong one

    api.result.mockResolvedValue(result({ questions: result().questions.map((x) => (x.id === 'q2' ? { ...x, grade: 'underreview', appeal: { id: 'p1', state: 'open', reason: 'Unklar.', decisionReason: null } } : x)) }));
    await click(q('[data-action="appeal"]'));
    const text = q<HTMLTextAreaElement>('#appeal-reason')!;
    text.value = 'Unklar.';
    text.dispatchEvent(new Event('input'));
    await settle();
    await click(q('[data-testid="appeal-send"]'));

    expect(api.appeal).toHaveBeenCalledWith('r1', 'q2', 'Unklar.');
    expect(q('[data-testid="status"]')!.textContent).toContain('weder als richtig noch als falsch');
    expect(all('[data-testid="grade"]').some((g) => g.textContent!.includes('Zu prüfen'))).toBe(true);
  });

  it('wants a reason for an appeal', async () => {
    api.mine.mockResolvedValue([assignment({ state: 'passed', runs: [{ id: 'r1', startedAt: '2026-11-27T09:00:00Z', submittedAt: '2026-11-27T09:30:00Z' }] })]);
    await create();
    await click(q('[data-action="result"]'));
    await click(q('[data-testid="segment-toggle"]'));
    await click(q('[data-action="appeal"]'));

    await click(q('[data-testid="appeal-send"]'));

    expect(api.appeal).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('begründen');
  });

  it('says what went wrong when the service refuses', async () => {
    api.startRun.mockRejectedValue(new HttpErrorResponse({ status: 409, error: { success: false, message: 'Im Moment gibt es keine Fragen für dieses Quiz.', errors: [] } }));
    await create();
    await click(q('[data-action="start"]'));

    expect(q('[data-testid="error"]')!.textContent).toContain('keine Fragen');
  });
});

describe('QuizManagePage', () => {
  let api: Record<'segments' | 'questions' | 'appeals' | 'saveSegmentSettings' | 'saveQuestion' | 'takeOutQuestion' | 'decide' | 'statistics' | 'people' | 'assign' | 'stores' | 'assignStore' |'shareFailures' | 'settings' | 'saveSettings' | 'createSegment' | 'updateSegment', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<QuizManagePage>;
  let root: HTMLElement;

  async function settle(): Promise<void> {
    for (let i = 0; i < 4; i++) {
      await fixture.whenStable();
      await new Promise((r) => setTimeout(r));
    }
  }

  async function create(...privileges: string[]): Promise<void> {
    TestBed.configureTestingModule({
      providers: [
        { provide: QuizApi, useValue: api },
        { provide: AuthService, useValue: { privileges: signal(grant(...privileges)) } },
      ],
    });
    fixture = TestBed.createComponent(QuizManagePage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  const q = <T extends Element = HTMLElement>(selector: string): T | null => root.querySelector<T>(selector);
  const all = (selector: string) => [...root.querySelectorAll<HTMLElement>(selector)];
  const click = async (element: HTMLElement | null) => {
    element!.click();
    await settle();
  };
  const type = async (selector: string, value: string, event = 'input') => {
    const element = q<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>(selector)!;
    element.value = value;
    element.dispatchEvent(new Event(event));
    await settle();
  };

  beforeEach(() => {
    api = {
      segments: vi.fn().mockResolvedValue([segment(), segment({ id: 's2', key: 'hr', name: 'Personal', notSetUp: true, questionsPerRun: 0, passThreshold: 0, bankIsSmall: false })]),
      questions: vi.fn().mockResolvedValue([question(), question({ id: 'q2', text: 'Alt', isActive: false })]),
      appeals: vi.fn().mockResolvedValue([
        { id: 'p1', state: 'open', questionText: 'Wie hoch ist der Rabatt?', kind: 'singlechoice', reason: 'Unklar.', personName: 'Erika Mustermann', createdAt: '2026-11-27T09:00:00Z', decidedAt: null, decisionReason: null, options: [{ text: '5 %', correct: false, selected: true }, { text: '10 %', correct: true, selected: false }] },
      ]),
      saveSegmentSettings: vi.fn().mockResolvedValue(segment()),
      saveQuestion: vi.fn().mockResolvedValue(question()),
      takeOutQuestion: vi.fn().mockResolvedValue(undefined),
      decide: vi.fn().mockResolvedValue({}),
      statistics: vi.fn().mockResolvedValue({ runs: 7, questions: [{ questionId: 'q1', text: 'Wie hoch ist der Rabatt?', isActive: true, asked: 5, correct: 1, wrong: 4, underReview: 0, wrongRate: 0.8, openAppeals: 1, acceptedAppeals: 0, rejectedAppeals: 0 }] }),
      people: vi.fn().mockResolvedValue([person(), person({ employeeId: 'e2', name: 'Ben Beispiel', status: 'done', dueOn: null, score: { submittedAt: '2026-11-20T10:00:00Z', correct: 3, asked: 4, segments: [{ name: 'Sales', asked: 4, correct: 3, wrong: 1, underReview: 0, outcome: 'passed' }] } })]),
      assign: vi.fn().mockResolvedValue({ created: [{ id: 'a9', employeeId: 'e2', dueOn: '2026-12-11' }], skipped: [] }),
      stores: vi.fn().mockResolvedValue([{ storeId: 'st1', storeNumber: '017', name: 'Store A', people: 2 }]),
      assignStore: vi.fn().mockResolvedValue({ created: [{ id: 'a8', employeeId: 'e1', dueOn: '2026-12-11' }], skipped: ['e2'] }),
      shareFailures: vi.fn().mockResolvedValue({ shared: ['Sales'] }),
      settings: vi.fn().mockResolvedValue({ assignFrom: null, refreshMonths: 0, newHireDays: 14, retryDays: 14, appealDays: 14, overdueDays: 14 }),
      saveSettings: vi.fn().mockImplementation((s) => Promise.resolve(s)),
      createSegment: vi.fn().mockResolvedValue(segment()),
      updateSegment: vi.fn().mockResolvedValue(segment()),
    };
  });

  it('offers only the areas the privileges allow', async () => {
    await create('quiz-sales:manage');
    expect(all('[data-tab]').map((t) => t.dataset['tab'])).toEqual(['questions']);

    fixture.destroy();
    TestBed.resetTestingModule();
    await create('quiz:read-status', 'quiz:manage-settings');
    expect(all('[data-tab]').map((t) => t.dataset['tab'])).toEqual(['questions', 'people', 'settings']);
  });

  it('shows the questions of the segment with its facts and the hints for the team', async () => {
    await create('quiz-sales:manage');

    expect(api.questions).toHaveBeenCalledWith('sales');
    expect(q('[data-testid="segment-facts"]')!.textContent).toContain('4 aktive Fragen von 5');
    expect(q('[data-testid="bank-small"]')).not.toBeNull();
    expect(all('[data-testid="question-row"]')).toHaveLength(2);
    expect(all('[data-testid="question-row"]')[1].textContent).toContain('herausgenommen');
    expect(all('[data-testid="appeal-row"]')).toHaveLength(1);
  });

  it('says a segment is not set up yet and checks n against the active questions before saving', async () => {
    await create('quiz-sales:manage', 'quiz-hr:manage');
    await type('[data-testid="segment-select"]', 'hr', 'change');
    expect(q('[data-testid="not-set-up"]')).not.toBeNull();

    await type('[data-testid="per-run"]', '9');
    await type('[data-testid="threshold"]', '1');
    await click(q('[data-testid="settings-save"]'));

    expect(api.saveSegmentSettings).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('nur 4 aktive');
  });

  it('saves n and k of the segment', async () => {
    await create('quiz-sales:manage');
    await type('[data-testid="per-run"]', '3');
    await type('[data-testid="threshold"]', '2');
    await click(q('[data-testid="settings-save"]'));

    expect(api.saveSegmentSettings).toHaveBeenCalledWith('sales', 3, 2);
  });

  it('creates a question with its answers and refuses one that breaks the rules', async () => {
    await create('quiz-sales:manage');
    await click(q('[data-testid="create-question"]'));
    await type('[data-testid="question-text"]', 'Welche Farbe hat das Siegel?');
    await click(q('[data-testid="question-save"]'));

    expect(api.saveQuestion).not.toHaveBeenCalled(); // the answers are empty
    expect(q('[data-testid="error"]')!.textContent).toContain('Antwort');

    const texts = all('[data-testid="option-text"]');
    for (const [i, text] of ['Rot', 'Blau'].entries()) {
      texts[i].setAttribute('value', text);
      (texts[i] as HTMLInputElement).value = text;
      texts[i].dispatchEvent(new Event('input'));
    }
    await settle();
    await click(q('[data-testid="question-save"]'));

    expect(api.saveQuestion).toHaveBeenCalledTimes(1);
    const [key, draft] = api.saveQuestion.mock.calls[0];
    expect(key).toBe('sales');
    expect(draft).toMatchObject({ id: null, text: 'Welche Farbe hat das Siegel?', kind: 'singlechoice', options: [{ text: 'Rot', correct: true }, { text: 'Blau', correct: false }] });
    expect(q('[data-testid="question-form"]')).toBeNull(); // closed after saving
  });

  it('takes a question out after asking and brings it back', async () => {
    await create('quiz-sales:manage');
    const first = all('[data-testid="question-row"]')[0];

    await click(first.querySelector<HTMLElement>('[data-action="take-out"]'));
    expect(api.takeOutQuestion).not.toHaveBeenCalled();
    expect(first.querySelector('[data-action="take-out"]')!.textContent).toContain('Wirklich');
    await click(all('[data-testid="question-row"]')[0].querySelector<HTMLElement>('[data-action="take-out"]'));
    expect(api.takeOutQuestion).toHaveBeenCalledWith('sales', 'q1');

    await click(all('[data-testid="question-row"]')[1].querySelector<HTMLElement>('[data-action="bring-back"]'));
    expect(api.saveQuestion.mock.calls.at(-1)![2]).toBe(true);
  });

  it('decides an appeal: a rejection needs a reason, an acceptance does not', async () => {
    await create('quiz-sales:manage');
    await click(q('[data-action="decide"]'));
    await click(q('[data-action="reject"]'));
    expect(api.decide).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('begründen');

    await type('[data-testid="decision-reason"]', 'Steht eindeutig im Handbuch.');
    await click(q('[data-action="reject"]'));
    expect(api.decide).toHaveBeenCalledWith('sales', 'p1', false, 'Steht eindeutig im Handbuch.');

    await click(q('[data-action="decide"]'));
    await click(q('[data-action="accept"]'));
    expect(api.decide).toHaveBeenLastCalledWith('sales', 'p1', true, null);
  });

  it('shows the statistics of the segment on request', async () => {
    await create('quiz-sales:manage');
    await click(q('[data-testid="statistics-toggle"]'));

    const row = q('[data-testid="statistic-row"]')!;
    expect(row.textContent).toContain('80 % falsch');
    expect(row.textContent).toContain('1 offen');
    expect(q('[data-testid="statistics"]')!.textContent).toContain('7 abgegebene Durchläufe');
  });

  it('lists the participants with their status, shows points only to those who may see them and triggers the quiz', async () => {
    await create('quiz:read-status', 'quiz:assign');
    await click(q('[data-tab="people"]'));

    const rows = all('[data-testid="person-row"]');
    expect(rows).toHaveLength(2);
    expect(rows[1].textContent).toContain('Überfällig'); // sorted by name: Ben, Erika
    expect(q('[data-testid="person-score"]')).toBeNull(); // no right to the points: no column

    await click(rows[0].querySelector<HTMLElement>('[data-action="assign"]'));
    expect(api.assign).toHaveBeenCalledWith(['e2']);
    expect(q('[data-testid="status"]')!.textContent).toContain('bekommt das ganze Quiz');
  });

  it('assigns a whole store and says how many were skipped', async () => {
    await create('quiz:read-status', 'quiz:assign');
    await click(q('[data-tab="people"]'));
    expect(q<HTMLButtonElement>('[data-action="assign-store"]')!.disabled).toBe(true); // no store chosen

    await type('[data-testid="store-select"]', 'st1', 'change');
    expect(q('[data-action="assign-store"]')!.textContent).toContain('An 2 Personen zuweisen');
    await click(q('[data-action="assign-store"]'));

    expect(api.assignStore).toHaveBeenCalledWith('st1');
    expect(q('[data-testid="status"]')!.textContent).toContain('1 Person bekommt das ganze Quiz, 1 übersprungen');
  });

  it('shows the points to the special role and offers to show failed segments only to a team with the right', async () => {
    await create('quiz:read-scores', 'quiz:share-failures', 'quiz-sales:manage');
    await click(q('[data-tab="people"]'));

    expect(q('[data-testid="person-score"]')!.textContent).toContain('3/4');
    await click(all('[data-testid="person-row"]')[1].querySelector<HTMLElement>('[data-action="share"]'));
    expect(api.shareFailures).toHaveBeenCalledWith('e1');
    expect(q('[data-testid="status"]')!.textContent).toContain('nur die Segmente, keine Details');
  });

  it('lets the administration set intervals and create a segment', async () => {
    await create('quiz:manage-settings');
    expect(all('[data-tab]').map((t) => t.dataset['tab'])).toEqual(['questions', 'settings']);
    await click(q('[data-tab="settings"]'));

    await type('[data-testid="refresh-months"]', '12');
    await type('[data-testid="assign-from"]', '2026-11-01');
    await click(q('[data-testid="admin-save"]'));
    expect(api.saveSettings).toHaveBeenCalledWith({ assignFrom: '2026-11-01', refreshMonths: 12, newHireDays: 14, retryDays: 14, appealDays: 14, overdueDays: 14 });

    await type('[data-testid="segment-key"]', 'vertrieb');
    await type('[data-testid="segment-name"]', 'Vertrieb');
    await click(q('[data-testid="segment-create"]'));
    expect(api.createSegment).toHaveBeenCalledWith('vertrieb', 'Vertrieb');
    expect(all('[data-testid="segment-row"]')).toHaveLength(2);
  });
});
