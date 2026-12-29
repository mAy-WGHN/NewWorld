import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { WghnSignaturePad } from '../../shared/wghn/wghn-signature-pad';
import { Course, MyTraining, Participant, Question, TrainingRun, TrainingsApi, dueText, emptyQuestion, formatDate, questionProblem } from './trainings.api';
import { TrainingsManagePage } from './trainings-manage.page';
import { TrainingsPage } from './trainings.page';

describe('training helpers', () => {
  it('writes the deadline in words', () => {
    expect(dueText({ state: 'open', overdue: false, dueOn: '2026-11-06', completedAt: null })).toBe('Fällig am 06.11.2026');
    expect(dueText({ state: 'open', overdue: true, dueOn: '2026-11-06', completedAt: null })).toBe('Überfällig seit 06.11.2026');
    expect(dueText({ state: 'done', overdue: false, dueOn: '2026-11-06', completedAt: '2026-11-03T10:00:00Z' })).toBe('Erledigt am 03.11.2026');
    expect(formatDate(null)).toBe('');
  });

  it('checks a question like the service does', () => {
    const ok = { ...emptyQuestion(), text: 'Frage', options: [{ text: 'a', correct: true }, { text: 'b', correct: false }] };
    expect(questionProblem(ok)).toBeNull();
    expect(questionProblem({ ...ok, text: ' ' })).toContain('Frage');
    expect(questionProblem({ ...ok, options: [{ text: 'a', correct: true }] })).toContain('2 bis 10');
    expect(questionProblem({ ...ok, options: [{ text: 'a', correct: true }, { text: '', correct: false }] })).toContain('Text');
    expect(questionProblem({ ...ok, options: [{ text: 'a', correct: true }, { text: 'A', correct: false }] })).toContain('denselben');
    expect(questionProblem({ ...ok, options: [{ text: 'a', correct: true }, { text: 'b', correct: true }] })).toContain('genau eine');
    expect(questionProblem({ ...ok, kind: 'multiplechoice', options: [{ text: 'a', correct: false }, { text: 'b', correct: false }] })).toContain('mindestens eine');
    expect(questionProblem({ ...ok, kind: 'multiplechoice', options: [{ text: 'a', correct: true }, { text: 'b', correct: true }] })).toBeNull();
    expect(questionProblem({ ...ok, options: Array.from({ length: 11 }, (_, i) => ({ text: 'x' + i, correct: i === 0 })) })).toContain('2 bis 10');
  });
});

const training = (patch: Partial<MyTraining> = {}): MyTraining => ({
  assignmentId: 'a1',
  courseId: 'c1',
  name: 'Gesundheitsbelehrung',
  description: 'Pflicht für alle',
  dueOn: '2026-11-06',
  state: 'open',
  overdue: false,
  reason: 'initial',
  hasDocument: true,
  documentName: 'Belehrung.pdf',
  needsReading: true,
  readAt: null,
  hasQuiz: true,
  questionsPerRun: 2,
  passThreshold: 2,
  step: 'read',
  completedAt: null,
  openRunId: null,
  lastCorrect: null,
  lastAsked: null,
  lastPassed: null,
  requiresSignature: false,
  ...patch,
});

const run = (patch: Partial<TrainingRun> = {}): TrainingRun => ({
  id: 'r1',
  assignmentId: 'a1',
  courseName: 'Gesundheitsbelehrung',
  asked: 2,
  threshold: 2,
  startedAt: '2026-10-23T12:00:00Z',
  submittedAt: null,
  correct: null,
  passed: null,
  questions: [
    {
      id: 'q1',
      text: 'Wie oft Hände waschen?',
      kind: 'singlechoice',
      grade: null,
      options: [
        { id: 'o1', text: 'Regelmäßig', selected: false, correct: null },
        { id: 'o2', text: 'Nie', selected: false, correct: null },
      ],
    },
    {
      id: 'q2',
      text: 'Wann?',
      kind: 'multiplechoice',
      grade: null,
      options: [
        { id: 'o3', text: 'Vor dem Essen', selected: false, correct: null },
        { id: 'o4', text: 'Nach dem WC', selected: false, correct: null },
        { id: 'o5', text: 'Nie', selected: false, correct: null },
      ],
    },
  ],
  ...patch,
});

async function settle(fixture: ComponentFixture<unknown>): Promise<void> {
  for (let i = 0; i < 4; i++) {
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r));
  }
}

describe('TrainingsPage', () => {
  type Api = Record<'mine' | 'document' | 'markRead' | 'startRun' | 'saveAnswers' | 'submit', ReturnType<typeof vi.fn>>;
  let api: Api;
  let fixture: ComponentFixture<TrainingsPage>;
  let root: HTMLElement;

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const all = (s: string) => [...root.querySelectorAll<HTMLElement>(s)];
  const click = async (e: HTMLElement | null) => {
    e!.click();
    await settle(fixture);
  };
  const tick = async (e: HTMLElement | null, checked = true) => {
    const input = e as HTMLInputElement;
    input.checked = checked;
    input.dispatchEvent(new Event('change'));
    await settle(fixture);
  };

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: TrainingsApi, useValue: api }] });
    fixture = TestBed.createComponent(TrainingsPage);
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  }

  beforeEach(() => {
    api = {
      mine: vi.fn().mockResolvedValue([training()]),
      document: vi.fn().mockResolvedValue(new Blob(['%PDF-'], { type: 'application/pdf' })),
      markRead: vi.fn().mockResolvedValue(undefined),
      startRun: vi.fn().mockResolvedValue(run()),
      saveAnswers: vi.fn().mockResolvedValue(run()),
      submit: vi.fn().mockResolvedValue(run({ submittedAt: '2026-10-23T12:10:00Z', correct: 2, passed: true })),
    };
  });

  it('shows the training with its two steps, the deadline and the quiz locked until the document is confirmed', async () => {
    await create();

    const card = q('[data-testid="training"]')!;
    expect(card.textContent).toContain('Gesundheitsbelehrung');
    expect(card.querySelector('[data-testid="due"]')!.textContent).toContain('Fällig am 06.11.2026');
    expect(card.querySelector('[data-testid="step-read"]')!.textContent).toContain('Unterlage lesen');
    expect(card.querySelector('[data-testid="step-quiz"]')!.textContent).toContain('2 Fragen, mindestens 2 richtig');
    expect(card.querySelector<HTMLButtonElement>('[data-action="start"]')!.disabled).toBe(true);
    expect(card.textContent).toContain('Bitte zuerst die Unterlage lesen');
  });

  it('opens the PDF in a new tab', async () => {
    URL.createObjectURL = vi.fn().mockReturnValue('blob:pdf');
    URL.revokeObjectURL = vi.fn();
    const open = vi.spyOn(window, 'open').mockReturnValue(null);
    await create();

    await click(q('[data-action="open-document"]'));

    expect(api.document).toHaveBeenCalledWith('c1');
    expect(open).toHaveBeenCalledWith('blob:pdf', '_blank', 'noopener');
    open.mockRestore();
  });

  it('asks for a drawn signature before the reading is confirmed and sends it with the confirmation', async () => {
    api.mine.mockResolvedValueOnce([training({ requiresSignature: true })]).mockResolvedValue([training({ requiresSignature: true, needsReading: false, readAt: '2026-10-23T12:00:00Z', step: 'quiz' })]);
    await create();

    expect(q('[data-testid="signature-block"]')!.textContent).toContain('Unterschrift');
    const button = q<HTMLButtonElement>('[data-action="mark-read"]')!;
    expect(button.textContent).toContain('Unterschreiben und bestätigen');
    expect(button.disabled).toBe(true);

    const pad = fixture.debugElement.query(By.directive(WghnSignaturePad)).componentInstance as WghnSignaturePad;
    pad.signed.emit('data:image/png;base64,AAAA');
    await settle(fixture);
    expect(q<HTMLButtonElement>('[data-action="mark-read"]')!.disabled).toBe(false);

    pad.signed.emit(null); // cleared again
    await settle(fixture);
    expect(q<HTMLButtonElement>('[data-action="mark-read"]')!.disabled).toBe(true);

    pad.signed.emit('data:image/png;base64,AAAA');
    await settle(fixture);
    await click(q('[data-action="mark-read"]'));

    expect(api.markRead).toHaveBeenCalledWith('a1', 'data:image/png;base64,AAAA');
    expect(q('[data-testid="signature-block"]')).toBeNull();
  });

  it('shows no signature field for a training that does not ask for one', async () => {
    await create();

    expect(q('[data-testid="signature-block"]')).toBeNull();
    expect(q('[data-action="mark-read"]')!.textContent).toContain('Ich habe die Unterlage gelesen');
  });

  it('confirms the reading, then the quiz can be started', async () => {
    api.mine.mockResolvedValueOnce([training()]).mockResolvedValue([training({ needsReading: false, readAt: '2026-10-23T12:00:00Z', step: 'quiz' })]);
    await create();

    await click(q('[data-action="mark-read"]'));

    expect(api.markRead).toHaveBeenCalledWith('a1', null);
    expect(q('[data-testid="status"]')!.textContent).toContain('Quiz starten');
    expect(q('[data-testid="read-mark"]')!.textContent).toContain('gelesen am 23.10.2026');
    expect(q<HTMLButtonElement>('[data-action="start"]')!.disabled).toBe(false);
    expect(q('[data-action="mark-read"]')).toBeNull();
  });

  it('takes the quiz: single choice takes one, multiple choice several, and nothing shows the solution before the submission', async () => {
    api.mine.mockResolvedValue([training({ needsReading: false, step: 'quiz' })]);
    await create();

    await click(q('[data-action="start"]'));
    expect(api.startRun).toHaveBeenCalledWith('a1');
    expect(q('[data-testid="run-hint"]')!.textContent).toContain('Beantwortet: 0 von 2');
    expect(all('[data-testid="right-mark"]')).toHaveLength(0);
    const inputs = all('[data-testid="option"] input') as HTMLInputElement[];
    expect(inputs.slice(0, 2).every((i) => i.type === 'radio')).toBe(true);
    expect(inputs.slice(2).every((i) => i.type === 'checkbox')).toBe(true);

    await tick(inputs[0]);
    await tick(inputs[1]); // single choice: the second replaces the first
    await tick(inputs[2]);
    await tick(inputs[3]);
    expect(q('[data-testid="run-hint"]')!.textContent).toContain('Beantwortet: 2 von 2');

    await click(q('[data-action="submit"]'));

    expect(api.saveAnswers).toHaveBeenCalledWith('r1', [
      { questionId: 'q1', optionIds: ['o2'] },
      { questionId: 'q2', optionIds: ['o3', 'o4'] },
    ]);
    expect(api.submit).toHaveBeenCalledWith('r1');
    expect(q('[data-testid="result"]')!.textContent).toContain('Bestanden');
    expect(q('[data-testid="result"]')!.textContent).toContain('2 von 2 richtig');
  });

  it('shows the solution and the grade after the submission and offers to repeat a failed quiz', async () => {
    api.mine.mockResolvedValue([training({ needsReading: false, step: 'quiz' })]);
    const failed = run({
      submittedAt: '2026-10-23T12:10:00Z',
      correct: 1,
      passed: false,
      questions: run().questions.map((x, i) => ({ ...x, grade: i === 0 ? 'correct' : 'wrong', options: x.options.map((o) => ({ ...o, correct: o.id === 'o1' || o.id === 'o3' || o.id === 'o4', selected: o.id === 'o1' || o.id === 'o5' })) })),
    });
    api.submit.mockResolvedValue(failed);
    await create();
    await click(q('[data-action="start"]'));

    await click(q('[data-action="submit"]'));

    expect(q('[data-testid="result"]')!.getAttribute('data-passed')).toBe('false');
    expect(q('[data-testid="result"]')!.textContent).toContain('Nicht bestanden');
    expect(all('[data-testid="question"]').map((x) => x.getAttribute('data-grade'))).toEqual(['correct', 'wrong']);
    expect(all('[data-testid="right-mark"]')).toHaveLength(3);
    expect((all('[data-testid="option"] input') as HTMLInputElement[]).every((i) => i.disabled)).toBe(true); // nothing can be changed any more

    api.startRun.mockClear();
    await click(q('[data-action="again"]'));
    expect(api.startRun).toHaveBeenCalledWith('a1'); // a new draw
  });

  it('continues an open quiz with the answers that were saved', async () => {
    api.mine.mockResolvedValue([training({ needsReading: false, step: 'quiz', openRunId: 'r1' })]);
    api.startRun.mockResolvedValue(run({ questions: run().questions.map((x, i) => ({ ...x, options: x.options.map((o) => ({ ...o, selected: i === 0 && o.id === 'o1' })) })) }));
    await create();

    expect(q('[data-action="start"]')!.textContent).toContain('fortsetzen');
    await click(q('[data-action="start"]'));

    expect(q('[data-testid="run-hint"]')!.textContent).toContain('Beantwortet: 1 von 2');
    expect((all('[data-testid="option"] input') as HTMLInputElement[])[0].checked).toBe(true);
  });

  it('shows a training without a quiz as a confirmation only and lists what is done', async () => {
    api.mine.mockResolvedValue([
      training({ hasQuiz: false, questionsPerRun: 0, passThreshold: 0 }),
      training({ assignmentId: 'a2', name: 'Jugendschutz', state: 'done', needsReading: false, completedAt: '2026-09-01T10:00:00Z', lastCorrect: 3, lastAsked: 3, overdue: false }),
    ]);
    await create();

    const card = q('[data-testid="training"]')!;
    expect(card.querySelector('[data-testid="step-quiz"]')).toBeNull();
    expect(card.querySelector('[data-action="mark-read"]')).not.toBeNull();
    const done = q('[data-testid="training-done"]')!;
    expect(done.textContent).toContain('Jugendschutz');
    expect(done.textContent).toContain('Erledigt am 01.09.2026');
    expect(done.textContent).toContain('Ergebnis 3 von 3');
  });

  it('marks an overdue training and tells the last failed attempt', async () => {
    api.mine.mockResolvedValue([training({ overdue: true, needsReading: false, step: 'quiz', lastAsked: 2, lastCorrect: 1, lastPassed: false })]);
    await create();

    expect(q('[data-testid="due"]')!.textContent).toContain('Überfällig seit');
    expect(q('[data-testid="last-result"]')!.textContent).toContain('1 von 2 richtig, nicht bestanden');
  });

  it('says so when there is no training and when the service refuses', async () => {
    api.mine.mockResolvedValue([]);
    await create();
    expect(q('[data-testid="no-trainings"]')).not.toBeNull();

    api.mine.mockRejectedValue(new Error('down'));
    TestBed.resetTestingModule();
    await create();
    expect(q('[data-testid="error"]')).not.toBeNull();
  });
});

const course = (patch: Partial<Course> = {}): Course => ({
  id: 'c1',
  name: 'Gesundheitsbelehrung',
  description: 'Pflicht',
  ownerRole: 'Personalabteilung',
  isActive: true,
  questionsPerRun: 2,
  passThreshold: 2,
  refreshMonths: 12,
  dueDays: 14,
  assignOnHire: true,
  hasDocument: true,
  documentName: 'Belehrung.pdf',
  documentLength: 1000,
  activeQuestions: 3,
  totalQuestions: 4,
  bankIsSmall: true,
  hasContent: true,
  participants: { assigned: 5, open: 3, overdue: 1, done: 2 },
  requiresSignature: false,
  ...patch,
});

const question = (patch: Partial<Question> = {}): Question => ({
  id: 'qq1',
  text: 'Frage 1',
  kind: 'singlechoice',
  isActive: true,
  changedAt: '2026-10-23T12:00:00Z',
  options: [
    { id: 'x1', text: 'Richtig', correct: true },
    { id: 'x2', text: 'Falsch', correct: false },
  ],
  ...patch,
});

const participant = (patch: Partial<Participant> = {}): Participant => ({
  assignmentId: 'pa1',
  employeeId: 'e1',
  name: 'Erika Mustermann',
  personnelNumber: '10042',
  reason: 'manual',
  assignedAt: '2026-10-20T10:00:00Z',
  dueOn: '2026-11-03',
  state: 'open',
  readAt: null,
  completedAt: null,
  lastCorrect: null,
  lastAsked: null,
  signedAt: null,
  ...patch,
});

describe('TrainingsManagePage', () => {
  type Api = Record<
    'roles' | 'courses' | 'create' | 'update' | 'uploadDocument' | 'deleteDocument' | 'document' | 'questions' | 'saveQuestion' | 'setQuestionActive' | 'assign' | 'participants' | 'participantsCsv' | 'participantSignature' | 'people' | 'stores' | 'assignStore',
    ReturnType<typeof vi.fn>
  >;
  let api: Api;
  let fixture: ComponentFixture<TrainingsManagePage>;
  let root: HTMLElement;

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const all = (s: string) => [...root.querySelectorAll<HTMLElement>(s)];
  const click = async (e: HTMLElement | null) => {
    e!.click();
    await settle(fixture);
  };
  const type = async (s: string, value: string, event = 'input') => {
    const e = q<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>(s)!;
    e.value = value;
    e.dispatchEvent(new Event(event));
    await settle(fixture);
  };

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: TrainingsApi, useValue: api }] });
    fixture = TestBed.createComponent(TrainingsManagePage);
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  }

  beforeEach(() => {
    api = {
      roles: vi.fn().mockResolvedValue(['Personalabteilung', 'Revision']),
      courses: vi.fn().mockResolvedValue([course()]),
      create: vi.fn().mockResolvedValue(course({ id: 'new', name: 'Jugendschutz', hasDocument: false, hasContent: false })),
      update: vi.fn().mockResolvedValue(course()),
      uploadDocument: vi.fn().mockResolvedValue(undefined),
      deleteDocument: vi.fn().mockResolvedValue(undefined),
      document: vi.fn().mockResolvedValue(new Blob(['%PDF-'])),
      questions: vi.fn().mockResolvedValue([question(), question({ id: 'qq2', text: 'Frage 2', kind: 'multiplechoice', isActive: false })]),
      saveQuestion: vi.fn().mockResolvedValue(question()),
      setQuestionActive: vi.fn().mockResolvedValue(question()),
      assign: vi.fn().mockResolvedValue({ created: 2, skipped: 1 }),
      participants: vi.fn().mockResolvedValue([participant(), participant({ assignmentId: 'pa2', name: 'Ingo IT', state: 'overdue' })]),
      participantsCsv: vi.fn().mockResolvedValue(new Blob(['x'])),
      participantSignature: vi.fn().mockResolvedValue(new Blob(['png'], { type: 'image/png' })),
      people: vi.fn().mockResolvedValue([]),
      stores: vi.fn().mockResolvedValue([{ storeId: 'st1', storeNumber: '017', name: 'Store A', people: 4 }]),
      assignStore: vi.fn().mockResolvedValue({ created: 3, skipped: 1 }),
    };
  });

  it('lists the trainings with role, content, counts and hints', async () => {
    await create();

    const row = q('[data-testid="course"]')!;
    expect(row.textContent).toContain('Gesundheitsbelehrung');
    expect(row.textContent).toContain('Rolle „Personalabteilung“');
    expect(row.textContent).toContain('PDF: Belehrung.pdf');
    expect(row.textContent).toContain('2 Fragen, 2 richtig');
    expect(row.querySelector('[data-testid="course-counts"]')!.textContent).toContain('5 zugewiesen · 3 offen · 1 überfällig · 2 erledigt');
    expect(row.querySelector('[data-testid="small-bank"]')).not.toBeNull();
    expect(row.querySelector('[data-testid="no-content"]')).toBeNull();
  });

  it('warns about a training without content and says so when there is none', async () => {
    api.courses.mockResolvedValue([course({ hasContent: false, hasDocument: false, questionsPerRun: 0, passThreshold: 0, bankIsSmall: false })]);
    await create();
    expect(q('[data-testid="no-content"]')!.textContent).toContain('Noch ohne Inhalt');

    api.courses.mockResolvedValue([]);
    TestBed.resetTestingModule();
    await create();
    expect(q('[data-testid="no-courses"]')).not.toBeNull();
  });

  it('creates a training for one of the own roles and goes on to its document', async () => {
    await create();
    await click(q('[data-action="new-course"]'));
    expect(all('[data-testid="course-role"] option').map((o) => o.textContent!.trim())).toEqual(['Personalabteilung', 'Revision']);

    await click(q('[data-testid="course-save"]'));
    expect(api.create).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('Namen');

    await type('[data-testid="course-name"]', 'Jugendschutz');
    await type('[data-testid="course-role"]', 'Revision', 'change');
    await type('[data-testid="course-refresh"]', '12');
    await type('[data-testid="course-due"]', '30');
    await click(q('[data-testid="course-on-hire"]'));
    api.courses.mockResolvedValue([course(), course({ id: 'new', name: 'Jugendschutz', hasDocument: false, hasContent: false })]); // the list after saving
    await click(q('[data-testid="course-save"]'));

    expect(api.create).toHaveBeenCalledWith(expect.objectContaining({ name: 'Jugendschutz', ownerRole: 'Revision', refreshMonths: 12, dueDays: 30, assignOnHire: false, questionsPerRun: 0 }));
    expect(q('[data-testid="status"]')!.textContent).toContain('angelegt');
    expect(q('[data-testid="detail"]')).not.toBeNull();
    expect(q('[data-tab="document"]')!.getAttribute('aria-pressed')).toBe('true');
  });

  it('changes the settings of a training including the numbers of the quiz', async () => {
    await create();

    await click(q('[data-action="edit-course"]'));
    expect(q<HTMLInputElement>('[data-testid="course-name"]')!.value).toBe('Gesundheitsbelehrung');
    await type('[data-testid="course-n"]', '3');
    await type('[data-testid="course-k"]', '2');
    await type('[data-testid="course-refresh"]', '24');
    await click(q('[data-testid="course-save"]'));

    expect(api.update).toHaveBeenCalledWith('c1', expect.objectContaining({ questionsPerRun: 3, passThreshold: 2, refreshMonths: 24, ownerRole: 'Personalabteilung' }));
    expect(q('[data-testid="status"]')!.textContent).toContain('gespeichert');
  });

  it('uploads a PDF, looks at it and removes it after asking', async () => {
    URL.createObjectURL = vi.fn().mockReturnValue('blob:pdf');
    URL.revokeObjectURL = vi.fn();
    const open = vi.spyOn(window, 'open').mockReturnValue(null);
    await create();
    await click(q('[data-action="manage"]'));
    await click(q('[data-tab="document"]'));
    expect(q('[data-testid="document-info"]')!.textContent).toContain('Belehrung.pdf');

    await click(q('[data-action="view-document"]'));
    expect(api.document).toHaveBeenCalledWith('c1');
    expect(open).toHaveBeenCalled();

    const file = new File(['%PDF-1.4'], 'Neu.pdf', { type: 'application/pdf' });
    fixture.debugElement.query((d) => d.name === 'wghn-file-drop').triggerEventHandler('chosen', file);
    await settle(fixture);
    await click(q('[data-action="upload"]'));
    expect(api.uploadDocument).toHaveBeenCalledWith('c1', file);
    expect(q('[data-testid="status"]')!.textContent).toContain('neue Fassung');

    await click(q('[data-action="remove-document"]'));
    expect(api.deleteDocument).not.toHaveBeenCalled(); // the question first
    await click(q('[data-action="confirm-remove-document"]'));
    expect(api.deleteDocument).toHaveBeenCalledWith('c1');
    open.mockRestore();
  });

  it('lists the questions with the right answers marked, takes one out and brings it back', async () => {
    await create();
    await click(q('[data-action="manage"]'));

    const rows = all('[data-testid="question-row"]');
    expect(rows).toHaveLength(2);
    expect(rows[0].textContent).toContain('✓ Richtig');
    expect(rows[0].textContent).toContain('○ Falsch');
    expect(rows[1].textContent).toContain('herausgenommen');

    await click(rows[0].querySelector<HTMLElement>('[data-action="toggle-question"]'));
    expect(api.setQuestionActive).toHaveBeenCalledWith('c1', expect.objectContaining({ id: 'qq1' }), false);
    await click(all('[data-testid="question-row"]')[1].querySelector<HTMLElement>('[data-action="toggle-question"]'));
    expect(api.setQuestionActive).toHaveBeenLastCalledWith('c1', expect.objectContaining({ id: 'qq2' }), true);
  });

  it('writes a question with the same rules as the service and saves it', async () => {
    await create();
    await click(q('[data-action="manage"]'));
    await click(q('[data-action="new-question"]'));

    await click(q('[data-testid="question-save"]'));
    expect(api.saveQuestion).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('Frage');

    await type('[data-testid="question-text"]', 'Wann Hände waschen?');
    const texts = all('[data-testid="option-text"]') as HTMLInputElement[];
    texts[0].value = 'Vor dem Essen';
    texts[0].dispatchEvent(new Event('input'));
    texts[1].value = 'Nie';
    texts[1].dispatchEvent(new Event('input'));
    await settle(fixture);
    await click(q('[data-action="add-option"]'));
    expect(all('[data-testid="option-row"]')).toHaveLength(3);
    await type('[data-testid="question-kind"]', 'multiplechoice', 'change');
    const checks = all('[data-testid="option-correct"]') as HTMLInputElement[];
    expect(checks.every((c) => c.type === 'checkbox')).toBe(true);
    await tick(checks[1]);
    (all('[data-testid="option-text"]') as HTMLInputElement[])[2].value = 'Nach dem WC';
    (all('[data-testid="option-text"]')[2] as HTMLInputElement).dispatchEvent(new Event('input'));
    await settle(fixture);
    await click(q('[data-testid="question-save"]'));

    expect(api.saveQuestion).toHaveBeenCalledWith('c1', expect.objectContaining({ id: null, kind: 'multiplechoice', text: 'Wann Hände waschen?' }));
    const saved = api.saveQuestion.mock.calls[0][1];
    expect(saved.options.map((o: { text: string; correct: boolean }) => [o.text, o.correct])).toEqual([['Vor dem Essen', true], ['Nie', true], ['Nach dem WC', false]]);
    expect(q('[data-testid="question-form"]')).toBeNull();

    function tick(e: HTMLElement): Promise<void> {
      (e as HTMLInputElement).checked = true;
      e.dispatchEvent(new Event('change'));
      return settle(fixture);
    }
  });

  it('keeps one right answer when switching to single choice and never goes below two answers', async () => {
    await create();
    await click(q('[data-action="manage"]'));
    await click(all('[data-testid="question-row"]')[1].querySelector<HTMLElement>('[data-action="edit-question"]'));

    await type('[data-testid="question-kind"]', 'singlechoice', 'change');
    expect((all('[data-testid="option-correct"]') as HTMLInputElement[]).filter((c) => c.checked)).toHaveLength(1);
    await click(q('[data-action="remove-option"]'));
    expect(all('[data-testid="option-row"]')).toHaveLength(2);
    expect(q<HTMLButtonElement>('[data-action="remove-option"]')!.disabled).toBe(true);
  });

  it('assigns people by hand and tells how many were skipped', async () => {
    await create();
    await click(q('[data-action="manage"]'));
    await click(q('[data-tab="participants"]'));
    expect(q<HTMLButtonElement>('[data-action="assign"]')!.disabled).toBe(true); // nobody picked

    const picker = fixture.debugElement.query((d) => d.name === 'wghn-person-picker');
    picker.triggerEventHandler('picked', { employeeId: 'e9', name: 'Neu Person', personnelNumber: '10050' });
    picker.triggerEventHandler('picked', { employeeId: 'e9', name: 'Neu Person', personnelNumber: '10050' }); // twice: once
    await settle(fixture);
    expect(all('[data-testid="to-assign-person"]')).toHaveLength(1);

    await click(q('[data-action="assign"]'));

    expect(api.assign).toHaveBeenCalledWith('c1', ['e9']);
    expect(q('[data-testid="status"]')!.textContent).toContain('Zugewiesen an 2 Personen');
    expect(q('[data-testid="status"]')!.textContent).toContain('1 übersprungen');
    expect(all('[data-testid="to-assign-person"]')).toHaveLength(0);
  });

  it('assigns a whole store', async () => {
    await create();
    await click(q('[data-action="manage"]'));
    await click(q('[data-tab="participants"]'));

    const select = q<HTMLSelectElement>('[data-testid="store-select"]')!;
    select.value = 'st1';
    select.dispatchEvent(new Event('change'));
    await settle(fixture);
    await click(q('[data-action="assign-store"]'));

    expect(api.assignStore).toHaveBeenCalledWith('c1', 'st1');
    expect(q('[data-testid="status"]')!.textContent).toContain('Zugewiesen an 3 Personen, 1 übersprungen');
  });

  it('does not offer to assign a training without content', async () => {
    api.courses.mockResolvedValue([course({ hasContent: false, hasDocument: false, questionsPerRun: 0, passThreshold: 0 })]);
    await create();
    await click(q('[data-action="manage"]'));
    await click(q('[data-tab="participants"]'));

    expect(q<HTMLButtonElement>('[data-action="assign"]')!.disabled).toBe(true);
  });

  it('lists who did the training with the state and gives the proof as a file', async () => {
    URL.createObjectURL = vi.fn().mockReturnValue('blob:csv');
    URL.revokeObjectURL = vi.fn();
    await create();
    await click(q('[data-action="manage"]'));
    await click(q('[data-tab="participants"]'));

    const rows = all('[data-testid="participant"]');
    expect(rows.map((r) => r.querySelector('[data-testid="participant-state"]')!.textContent!.trim())).toEqual(['Offen', 'Überfällig']);
    expect(rows[0].textContent).toContain('Erika Mustermann');
    expect(rows[0].textContent).toContain('10042');

    await click(q('[data-action="csv"]'));
    expect(api.participantsCsv).toHaveBeenCalledWith('c1');
    expect(URL.createObjectURL).toHaveBeenCalled();
  });

  it('switches the signature on for a training and sends it with the settings', async () => {
    await create();
    await click(q('[data-action="edit-course"]'));
    expect(q<HTMLInputElement>('[data-testid="course-signature"]')!.checked).toBe(false);

    await click(q('[data-testid="course-signature"]'));
    await click(q('[data-testid="course-save"]'));

    expect(api.update).toHaveBeenCalledWith('c1', expect.objectContaining({ requiresSignature: true }));
  });

  it('switches the signature on from the document tab of a running training', async () => {
    api.courses.mockResolvedValueOnce([course()]).mockResolvedValue([course({ requiresSignature: true })]);
    await create();
    await click(q('[data-action="manage"]'));
    await click(q('[data-tab="document"]'));
    expect(q<HTMLInputElement>('[data-testid="document-signature"]')!.checked).toBe(false);

    await click(q('[data-testid="document-signature"]'));

    expect(api.update).toHaveBeenCalledWith('c1', { requiresSignature: true });
    expect(q('[data-testid="status"]')!.textContent).toContain('eingeschaltet');
    expect(q<HTMLInputElement>('[data-testid="document-signature"]')!.checked).toBe(true);
  });

  it('shows who signed and opens the signature of a participant in a new tab', async () => {
    URL.createObjectURL = vi.fn().mockReturnValue('blob:png');
    URL.revokeObjectURL = vi.fn();
    const open = vi.spyOn(window, 'open').mockReturnValue(null);
    api.participants.mockResolvedValue([participant({ signedAt: '2026-10-22T09:00:00Z' }), participant({ assignmentId: 'pa2', name: 'Ingo IT' })]);
    await create();
    await click(q('[data-action="manage"]'));
    await click(q('[data-tab="participants"]'));

    const rows = all('[data-testid="participant"]');
    expect(rows[0].textContent).toContain('unterschrieben 22.10.2026');
    expect(rows[1].querySelector('[data-action="view-signature"]')).toBeNull();

    await click(rows[0].querySelector<HTMLElement>('[data-action="view-signature"]'));
    expect(api.participantSignature).toHaveBeenCalledWith('c1', 'pa1');
    expect(open).toHaveBeenCalledWith('blob:png', '_blank', 'noopener');
    open.mockRestore();
  });

  it('shows what the service refuses', async () => {
    api.update.mockRejectedValue(new Error('down'));
    await create();
    await click(q('[data-action="edit-course"]'));
    await click(q('[data-testid="course-save"]'));

    expect(q('[data-testid="error"]')).not.toBeNull();
  });
});

