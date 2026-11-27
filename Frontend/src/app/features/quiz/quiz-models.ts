/** What the quiz service (`/api/quiz`) sends and what the screens need around it. Everything about results is class 2: it stays on the screens of those who may see it. */

export type QuizQuestionKind = 'singlechoice' | 'multiplechoice';

// ---------------------------------------------------------------- my quiz

export interface QuizMySegment {
  id: string;
  name: string;
}

export interface QuizMyRun {
  id: string;
  startedAt: string;
  submittedAt: string | null;
}

export type QuizAssignmentState = 'open' | 'passed';

/** `segments` empty: the whole quiz, otherwise only these segments (a repetition). */
export interface QuizMyAssignment {
  id: string;
  reason: 'initial' | 'refresh' | 'manual';
  dueOn: string;
  state: QuizAssignmentState;
  overdue: boolean;
  createdAt: string;
  completedAt: string | null;
  segments: QuizMySegment[];
  openRunId: string | null;
  runs: QuizMyRun[];
}

/** An answer while taking the quiz: no solution. */
export interface QuizRunOption {
  id: string;
  text: string;
  selected: boolean;
}

export interface QuizRunQuestion {
  id: string;
  segmentId: string;
  position: number;
  text: string;
  kind: QuizQuestionKind;
  options: QuizRunOption[];
}

export interface QuizRun {
  id: string;
  assignmentId: string;
  startedAt: string;
  submittedAt: string | null;
  segments: { segmentId: string; name: string; asked: number }[];
  questions: QuizRunQuestion[];
}

export type QuizGrade = 'pending' | 'correct' | 'wrong' | 'underreview';
export type QuizOutcome = 'open' | 'passed' | 'failed';
export type QuizDecision = 'undecided' | 'passed' | 'repeatsegments' | 'repeatall';

export interface QuizResultAppeal {
  id: string;
  state: 'open' | 'accepted' | 'rejected';
  reason: string;
  decisionReason: string | null;
}

export interface QuizResultQuestion {
  id: string;
  segmentId: string;
  position: number;
  text: string;
  kind: QuizQuestionKind;
  grade: QuizGrade;
  options: { id: string; text: string; correct: boolean; selected: boolean }[];
  appeal: QuizResultAppeal | null;
}

export interface QuizResultSegment {
  segmentId: string;
  name: string;
  asked: number;
  correct: number;
  wrong: number;
  underReview: number;
  threshold: number;
  outcome: QuizOutcome;
}

export interface QuizResult {
  runId: string;
  submittedAt: string;
  score: { correct: number; asked: number };
  segments: QuizResultSegment[];
  questions: QuizResultQuestion[];
  decision: QuizDecision;
  repeatSegmentIds: string[];
  nextDueOn: string | null;
}

// ---------------------------------------------------------------- teams

export interface QuizSegment {
  id: string;
  key: string;
  name: string;
  isActive: boolean;
  questionsPerRun: number;
  passThreshold: number;
  activeQuestions: number;
  totalQuestions: number;
  notSetUp: boolean;
  bankIsSmall: boolean;
}

export interface QuizOption {
  id: string;
  text: string;
  correct: boolean;
}

export interface QuizQuestion {
  id: string;
  text: string;
  kind: QuizQuestionKind;
  isActive: boolean;
  changedAt: string;
  options: QuizOption[];
}

/** What the form of a question holds. */
export interface QuizQuestionDraft {
  id: string | null;
  text: string;
  kind: QuizQuestionKind;
  options: { text: string; correct: boolean }[];
}

export interface QuizAppeal {
  id: string;
  state: 'open' | 'accepted' | 'rejected';
  questionText: string;
  kind: QuizQuestionKind;
  reason: string;
  personName: string;
  createdAt: string;
  decidedAt: string | null;
  decisionReason: string | null;
  options: { text: string; correct: boolean; selected: boolean }[];
}

export interface QuizQuestionStatistic {
  questionId: string;
  text: string;
  isActive: boolean;
  asked: number;
  correct: number;
  wrong: number;
  underReview: number;
  wrongRate: number;
  openAppeals: number;
  acceptedAppeals: number;
  rejectedAppeals: number;
}

export interface QuizStatistics {
  runs: number;
  questions: QuizQuestionStatistic[];
}

// ---------------------------------------------------------------- participants and settings

export type QuizPersonStatus = 'none' | 'open' | 'overdue' | 'done';

export interface QuizPerson {
  employeeId: string;
  name: string;
  homeStoreId: string | null;
  status: QuizPersonStatus;
  dueOn: string | null;
  lastCompletedAt: string | null;
  /** Only for those who may see the points. */
  score: { submittedAt: string; correct: number; asked: number; segments: { name: string; asked: number; correct: number; wrong: number; underReview: number; outcome: QuizOutcome }[] } | null;
  sharedFailedSegments: string[];
}

export interface QuizSettings {
  assignFrom: string | null;
  refreshMonths: number;
  newHireDays: number;
  retryDays: number;
  appealDays: number;
  overdueDays: number;
}

// ---------------------------------------------------------------- texts and rules of the screens

const REASONS: Record<string, string> = { initial: 'Neu im Unternehmen', refresh: 'Auffrischung', manual: 'Angestoßen' };

export function reasonLabel(reason: string): string {
  return REASONS[reason] ?? reason;
}

const STATUS: Record<QuizPersonStatus, string> = { none: 'Nicht zugewiesen', open: 'Offen', overdue: 'Überfällig', done: 'Erledigt' };

export function statusLabel(status: string): string {
  return STATUS[status as QuizPersonStatus] ?? status;
}

const OUTCOMES: Record<QuizOutcome, string> = { open: 'Offen', passed: 'Bestanden', failed: 'Nicht bestanden' };

export function outcomeLabel(outcome: string): string {
  return OUTCOMES[outcome as QuizOutcome] ?? outcome;
}

const GRADES: Record<QuizGrade, string> = { pending: 'Noch nicht bewertet', correct: 'Richtig', wrong: 'Falsch', underreview: 'Zu prüfen' };

export function gradeLabel(grade: string): string {
  return GRADES[grade as QuizGrade] ?? grade;
}

const APPEALS: Record<string, string> = { open: 'Einspruch wird geprüft', accepted: 'Einspruch angenommen', rejected: 'Einspruch abgelehnt' };

export function appealLabel(state: string): string {
  return APPEALS[state] ?? state;
}

/** "87 richtig, 12 falsch, 1 zu prüfen": the "zu prüfen" part only when there is one. */
export function countsText(correct: number, wrong: number, underReview: number): string {
  return `${correct} richtig, ${wrong} falsch${underReview > 0 ? `, ${underReview} zu prüfen` : ''}`;
}

/** What the result means for the person. */
export function decisionText(result: Pick<QuizResult, 'decision' | 'segments' | 'repeatSegmentIds' | 'nextDueOn'>): string {
  switch (result.decision) {
    case 'passed':
      return 'Bestanden. Das Quiz ist abgeschlossen.';
    case 'repeatsegments': {
      const names = result.segments.filter((s) => result.repeatSegmentIds.includes(s.segmentId)).map((s) => s.name).join(', ');
      return `Nicht bestanden: bitte ${names} wiederholen${result.nextDueOn ? ` bis ${formatDate(result.nextDueOn)}` : ''}.`;
    }
    case 'repeatall':
      return `Nicht bestanden: bitte das ganze Quiz wiederholen${result.nextDueOn ? ` bis ${formatDate(result.nextDueOn)}` : ''}.`;
    default:
      return 'Das Ergebnis steht noch nicht fest: es hängt an offenen Einsprüchen.';
  }
}

/** "27.11.2026" from `2026-11-27` (a date without a time); a broken value stays as it is. */
export function formatDate(iso: string): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(iso);
  return match ? `${match[3]}.${match[2]}.${match[1]}` : iso;
}

export function formatDateTime(iso: string): string {
  const date = new Date(iso);
  return Number.isNaN(date.getTime()) ? iso : date.toLocaleString('de-DE', { day: '2-digit', month: '2-digit', year: '2-digit', hour: '2-digit', minute: '2-digit' });
}

export const QUIZ_LIMITS = { text: 1000, option: 500, minOptions: 2, maxOptions: 10 } as const;

/** The rules of a question as the form tells them before the service does (the service decides): the first problem, or `null`. */
export function questionProblem(draft: Pick<QuizQuestionDraft, 'text' | 'kind' | 'options'>): string | null {
  if (!draft.text.trim()) {
    return 'Bitte die Frage eintragen.';
  }
  if (draft.text.trim().length > QUIZ_LIMITS.text) {
    return `Die Frage ist zu lang (höchstens ${QUIZ_LIMITS.text} Zeichen).`;
  }
  const options = draft.options;
  if (options.length < QUIZ_LIMITS.minOptions || options.length > QUIZ_LIMITS.maxOptions) {
    return `Eine Frage braucht ${QUIZ_LIMITS.minOptions} bis ${QUIZ_LIMITS.maxOptions} Antworten.`;
  }
  if (options.some((o) => !o.text.trim())) {
    return 'Jede Antwort braucht einen Text.';
  }
  if (new Set(options.map((o) => o.text.trim().toLowerCase())).size !== options.length) {
    return 'Zwei Antworten haben denselben Text.';
  }
  const correct = options.filter((o) => o.correct).length;
  if (draft.kind === 'singlechoice' && correct !== 1) {
    return 'Bei Einzelauswahl muss genau eine Antwort richtig sein.';
  }
  if (draft.kind === 'multiplechoice' && correct < 1) {
    return 'Bei Mehrfachauswahl muss mindestens eine Antwort richtig sein.';
  }
  return null;
}

/** n and k against the active questions, as the service checks them. */
export function settingsProblem(perRun: number, threshold: number, activeQuestions: number): string | null {
  if (perRun === 0 && threshold === 0) {
    return null;
  }
  if (!Number.isInteger(perRun) || perRun < 1) {
    return 'Die Zahl der Fragen muss mindestens 1 sein.';
  }
  if (perRun > activeQuestions) {
    return `Das Segment hat nur ${activeQuestions} aktive Fragen, es können nicht mehr gestellt werden.`;
  }
  if (!Number.isInteger(threshold) || threshold < 1 || threshold > perRun) {
    return `Richtig sein müssen mindestens 1 und höchstens ${perRun} Fragen.`;
  }
  return null;
}

/** The German text of a failed call (the one function of the library). */
export { envelopeProblem as quizError } from '../../shared/wghn/problem';
