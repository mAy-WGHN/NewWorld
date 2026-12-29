import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom, map } from 'rxjs';
import { ConfigService } from '../../core/config';
import type { AssignableStore } from '../../shared/wghn/wghn-store-assign';

interface Envelope<T> {
  success: boolean;
  data: T;
}

export type TrainingStep = 'read' | 'quiz' | 'done';

/** A training of the person: `step` says what is next (read the document, take the quiz, done). */
export interface MyTraining {
  assignmentId: string;
  courseId: string;
  name: string;
  description: string;
  dueOn: string;
  state: 'open' | 'done';
  overdue: boolean;
  reason: string;
  hasDocument: boolean;
  documentName: string | null;
  needsReading: boolean;
  readAt: string | null;
  hasQuiz: boolean;
  questionsPerRun: number;
  passThreshold: number;
  step: TrainingStep;
  completedAt: string | null;
  openRunId: string | null;
  lastCorrect: number | null;
  lastAsked: number | null;
  lastPassed: boolean | null;
  /** Confirming the reading needs a drawn signature. */
  requiresSignature: boolean;
}

export interface RunOption {
  id: string;
  text: string;
  selected: boolean;
  /** Only after the submission. */
  correct: boolean | null;
}

export interface RunQuestion {
  id: string;
  text: string;
  kind: 'singlechoice' | 'multiplechoice';
  /** Only after the submission: `correct` or `wrong`. */
  grade: string | null;
  options: RunOption[];
}

export interface TrainingRun {
  id: string;
  assignmentId: string;
  courseName: string;
  asked: number;
  threshold: number;
  startedAt: string;
  submittedAt: string | null;
  correct: number | null;
  passed: boolean | null;
  questions: RunQuestion[];
}

export interface Participants {
  assigned: number;
  open: number;
  overdue: number;
  done: number;
}

export interface Course {
  id: string;
  name: string;
  description: string;
  ownerRole: string;
  isActive: boolean;
  questionsPerRun: number;
  passThreshold: number;
  refreshMonths: number;
  dueDays: number;
  assignOnHire: boolean;
  hasDocument: boolean;
  documentName: string | null;
  documentLength: number | null;
  activeQuestions: number;
  totalQuestions: number;
  bankIsSmall: boolean;
  hasContent: boolean;
  participants: Participants;
  requiresSignature: boolean;
}

export interface CourseDraft {
  name: string;
  description: string;
  ownerRole: string;
  isActive: boolean;
  questionsPerRun: number;
  passThreshold: number;
  refreshMonths: number;
  dueDays: number;
  assignOnHire: boolean;
  requiresSignature: boolean;
}

export interface QuestionOption {
  id?: string;
  text: string;
  correct: boolean;
}

export interface Question {
  id: string;
  text: string;
  kind: 'singlechoice' | 'multiplechoice';
  isActive: boolean;
  changedAt: string;
  options: QuestionOption[];
}

export interface QuestionDraft {
  id: string | null;
  text: string;
  kind: 'singlechoice' | 'multiplechoice';
  options: QuestionOption[];
}

export interface Participant {
  assignmentId: string;
  employeeId: string;
  name: string;
  personnelNumber: string;
  reason: string;
  assignedAt: string;
  dueOn: string;
  state: 'open' | 'read' | 'overdue' | 'done';
  readAt: string | null;
  completedAt: string | null;
  lastCorrect: number | null;
  lastAsked: number | null;
  /** When the person signed (the picture itself only the team opens). */
  signedAt: string | null;
}

export interface TrainingPerson {
  employeeId: string;
  name: string;
  personnelNumber: string;
}

@Injectable({ providedIn: 'root' })
export class TrainingsApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  private url(path: string): string {
    return this.config.url('portal', `/api/trainings${path}`);
  }

  private get<T>(path: string): Promise<T> {
    return firstValueFrom(this.http.get<Envelope<T>>(this.url(path)).pipe(map((a) => a.data)));
  }

  private post<T>(path: string, body: unknown = {}): Promise<T> {
    return firstValueFrom(this.http.post<Envelope<T>>(this.url(path), body).pipe(map((a) => a.data)));
  }

  private put<T>(path: string, body: unknown): Promise<T> {
    return firstValueFrom(this.http.put<Envelope<T>>(this.url(path), body).pipe(map((a) => a.data)));
  }

  // ---------------------------------------------------------------- taking
  mine(): Promise<MyTraining[]> {
    return this.get<MyTraining[]>('/me');
  }

  /** The PDF (the request carries the sign-in, so it is loaded here and handed to the browser). */
  document(courseId: string): Promise<Blob> {
    return firstValueFrom(this.http.get(this.url(`/${courseId}/document`), { responseType: 'blob' }));
  }

  /** Confirms the reading; `signature` is the drawn signature as a PNG data URL (only for trainings that ask for it). */
  markRead(assignmentId: string, signature?: string | null): Promise<unknown> {
    return firstValueFrom(this.http.post(this.url(`/assignments/${assignmentId}/read`), signature ? { signature } : {}));
  }

  /** The drawn signature of a participant (only the team that maintains the training). */
  participantSignature(courseId: string, assignmentId: string): Promise<Blob> {
    return firstValueFrom(this.http.get(this.url(`/${courseId}/participants/${assignmentId}/signature`), { responseType: 'blob' }));
  }

  startRun(assignmentId: string): Promise<TrainingRun> {
    return this.post<TrainingRun>(`/assignments/${assignmentId}/runs`);
  }

  run(runId: string): Promise<TrainingRun> {
    return this.get<TrainingRun>(`/runs/${runId}`);
  }

  saveAnswers(runId: string, answers: { questionId: string; optionIds: string[] }[]): Promise<TrainingRun> {
    return this.put<TrainingRun>(`/runs/${runId}`, { answers });
  }

  submit(runId: string): Promise<TrainingRun> {
    return this.post<TrainingRun>(`/runs/${runId}/submit`);
  }

  // ---------------------------------------------------------------- maintaining
  roles(): Promise<string[]> {
    return this.get<string[]>('/roles');
  }

  courses(): Promise<Course[]> {
    return this.get<Course[]>('/manage');
  }

  create(draft: CourseDraft): Promise<Course> {
    return this.post<Course>('', draft);
  }

  update(id: string, draft: Partial<CourseDraft>): Promise<Course> {
    return this.put<Course>(`/${id}`, draft);
  }

  uploadDocument(id: string, file: File): Promise<unknown> {
    const form = new FormData();
    form.append('file', file, file.name);
    return firstValueFrom(this.http.post(this.url(`/${id}/document`), form));
  }

  deleteDocument(id: string): Promise<unknown> {
    return firstValueFrom(this.http.delete(this.url(`/${id}/document`)));
  }

  questions(id: string): Promise<Question[]> {
    return this.get<Question[]>(`/${id}/questions`);
  }

  saveQuestion(id: string, draft: QuestionDraft): Promise<Question> {
    const body = { text: draft.text.trim(), kind: draft.kind, options: draft.options.map((o) => ({ text: o.text.trim(), correct: o.correct })) };
    return draft.id ? this.put<Question>(`/${id}/questions/${draft.id}`, body) : this.post<Question>(`/${id}/questions`, body);
  }

  setQuestionActive(id: string, question: Question, isActive: boolean): Promise<Question> {
    return this.put<Question>(`/${id}/questions/${question.id}`, { text: question.text, kind: question.kind, isActive, options: question.options.map((o) => ({ text: o.text, correct: o.correct })) });
  }

  removeQuestion(id: string, questionId: string): Promise<unknown> {
    return firstValueFrom(this.http.delete(this.url(`/${id}/questions/${questionId}`)));
  }

  assign(id: string, employeeIds: string[]): Promise<{ created: number; skipped: number }> {
    return this.post<{ created: number; skipped: number }>(`/${id}/assign`, { employeeIds });
  }

  /** The stores that can be assigned as a whole. */
  stores(): Promise<AssignableStore[]> {
    return this.get<AssignableStore[]>('/stores');
  }

  /** Assigns the training to everybody whose main store this is. */
  assignStore(id: string, storeId: string): Promise<{ created: number; skipped: number }> {
    return this.post<{ created: number; skipped: number }>(`/${id}/assign`, { storeIds: [storeId] });
  }

  /** The statistic: the trainings of the own roles (all for the administration) with the counts of the participants. */
  results(): Promise<Course[]> {
    return this.get<Course[]>('/results');
  }

  participants(id: string): Promise<Participant[]> {
    return this.get<Participant[]>(`/${id}/participants`);
  }

  participantsCsv(id: string): Promise<Blob> {
    return firstValueFrom(this.http.get(this.url(`/${id}/participants.csv`), { responseType: 'blob' }));
  }

  people(query: string): Promise<TrainingPerson[]> {
    return firstValueFrom(this.http.get<Envelope<TrainingPerson[]>>(this.url(`/people?query=${encodeURIComponent(query)}`)).pipe(map((a) => a.data)));
  }
}

/** How many trainings of the person are still open (for the mark in the navigation and the start page). */
@Injectable({ providedIn: 'root' })
export class OpenTrainingsService {
  private readonly api = inject(TrainingsApi);
  readonly open = signal(0);

  async refresh(): Promise<void> {
    try {
      this.open.set((await this.api.mine()).filter((t) => t.state === 'open').length);
    } catch {
      this.open.set(0);
    }
  }
}

// ---------------------------------------------------------------- texts and checks for the screens

export const STATE_LABELS: Record<Participant['state'], string> = { open: 'Offen', read: 'Gelesen, Quiz offen', overdue: 'Überfällig', done: 'Erledigt' };

export const REASON_LABELS: Record<string, string> = { initial: 'Neu im Unternehmen', refresh: 'Wiederholung', manual: 'Zugewiesen' };

export function formatDate(iso: string | null): string {
  if (!iso) {
    return '';
  }
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(iso);
  return m ? `${m[3]}.${m[2]}.${m[1]}` : iso;
}

/** "Fällig am 06.11.2026", "überfällig seit 06.11.2026" and "erledigt am …" for a training. */
export function dueText(t: Pick<MyTraining, 'state' | 'overdue' | 'dueOn' | 'completedAt'>): string {
  if (t.state === 'done') {
    return `Erledigt am ${formatDate(t.completedAt)}`;
  }
  return t.overdue ? `Überfällig seit ${formatDate(t.dueOn)}` : `Fällig am ${formatDate(t.dueOn)}`;
}

export const emptyQuestion = (): QuestionDraft => ({
  id: null,
  text: '',
  kind: 'singlechoice',
  options: [
    { text: '', correct: true },
    { text: '', correct: false },
  ],
});

/** What is wrong with a question before the service says it (the same rules), or null. */
export function questionProblem(q: QuestionDraft): string | null {
  if (!q.text.trim()) {
    return 'Bitte die Frage eintragen.';
  }
  if (q.options.length < 2 || q.options.length > 10) {
    return 'Eine Frage braucht 2 bis 10 Antworten.';
  }
  if (q.options.some((o) => !o.text.trim())) {
    return 'Jede Antwort braucht einen Text.';
  }
  const texts = q.options.map((o) => o.text.trim().toLowerCase());
  if (new Set(texts).size !== texts.length) {
    return 'Zwei Antworten haben denselben Text.';
  }
  const correct = q.options.filter((o) => o.correct).length;
  if (q.kind === 'singlechoice' && correct !== 1) {
    return 'Bei Einzelauswahl muss genau eine Antwort richtig sein.';
  }
  if (q.kind === 'multiplechoice' && correct < 1) {
    return 'Bei Mehrfachauswahl muss mindestens eine Antwort richtig sein.';
  }
  return null;
}

/** Hands a file the person asked for (a blob) to the browser as a download. */
export function saveBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  link.click();
  URL.revokeObjectURL(url);
}

/** Opens a picture in a new tab (like the PDF, loaded with the sign-in first). */
export function openPng(blob: Blob): void {
  const url = URL.createObjectURL(new Blob([blob], { type: 'image/png' }));
  window.open(url, '_blank', 'noopener');
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}

/** Opens a PDF in a new tab (the object URL lives for a minute, long enough for the tab to load it). */
export function openPdf(blob: Blob): void {
  const url = URL.createObjectURL(new Blob([blob], { type: 'application/pdf' }));
  window.open(url, '_blank', 'noopener');
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}
