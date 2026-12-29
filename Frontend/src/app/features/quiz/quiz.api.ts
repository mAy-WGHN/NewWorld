import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom, map } from 'rxjs';
import { ConfigService } from '../../core/config';
import type { AssignableStore } from '../../shared/wghn/wghn-store-assign';
import {
  QuizAppeal,
  QuizMyAssignment,
  QuizPerson,
  QuizQuestion,
  QuizQuestionDraft,
  QuizResult,
  QuizResultAppeal,
  QuizRun,
  QuizSegment,
  QuizSettings,
  QuizStatistics,
} from './quiz-models';

interface Envelope<T> {
  success: boolean;
  data: T;
}

/** The quiz of the portal service (`/api/quiz`); answers come wrapped as `{success, data}`. Errors are left to the caller. */
@Injectable({ providedIn: 'root' })
export class QuizApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  private url(path: string): string {
    return this.config.url('portal', `/api/quiz${path}`);
  }

  private get<T>(path: string, params?: HttpParams): Promise<T> {
    return firstValueFrom(this.http.get<Envelope<T>>(this.url(path), { params }).pipe(map((a) => a.data)));
  }

  private post<T>(path: string, body: unknown = {}): Promise<T> {
    return firstValueFrom(this.http.post<Envelope<T>>(this.url(path), body).pipe(map((a) => a.data)));
  }

  private put<T>(path: string, body: unknown): Promise<T> {
    return firstValueFrom(this.http.put<Envelope<T>>(this.url(path), body).pipe(map((a) => a.data)));
  }

  // ---------------------------------------------------------------- my quiz

  /** My obligations (open ones and finished ones) with their runs. */
  mine(): Promise<QuizMyAssignment[]> {
    return this.get<{ items: QuizMyAssignment[] }>('/me').then((d) => d.items);
  }

  /** Starts the next run of an obligation, or continues the unfinished one. */
  startRun(assignmentId: string): Promise<QuizRun> {
    return this.post<QuizRun>('/runs', { assignmentId });
  }

  run(id: string): Promise<QuizRun> {
    return this.get<QuizRun>(`/runs/${id}`);
  }

  saveAnswers(runId: string, answers: { questionId: string; optionIds: string[] }[]): Promise<QuizRun> {
    return this.put<QuizRun>(`/runs/${runId}`, { answers });
  }

  /** Hands in the run: graded in the service, the answer is the result with the solution. */
  submit(runId: string): Promise<QuizResult> {
    return this.post<QuizResult>(`/runs/${runId}/submit`);
  }

  result(runId: string): Promise<QuizResult> {
    return this.get<QuizResult>(`/runs/${runId}/result`);
  }

  /** An appeal against a question that was answered wrong; the question then counts as "zu prüfen". */
  appeal(runId: string, questionId: string, reason: string): Promise<QuizResultAppeal> {
    return this.post<QuizResultAppeal>(`/runs/${runId}/questions/${questionId}/appeal`, { reason });
  }

  // ---------------------------------------------------------------- teams

  /** The segments the person maintains (all for the administration). */
  segments(): Promise<QuizSegment[]> {
    return this.get<QuizSegment[]>('/segments');
  }

  createSegment(key: string, name: string): Promise<QuizSegment> {
    return this.post<QuizSegment>('/segments', { key, name });
  }

  updateSegment(key: string, name: string, isActive: boolean): Promise<QuizSegment> {
    return this.put<QuizSegment>(`/segments/${key}`, { name, isActive });
  }

  saveSegmentSettings(key: string, questionsPerRun: number, passThreshold: number): Promise<QuizSegment> {
    return this.put<QuizSegment>(`/segments/${key}/settings`, { questionsPerRun, passThreshold });
  }

  questions(key: string): Promise<QuizQuestion[]> {
    return this.get<QuizQuestion[]>(`/segments/${key}/questions`);
  }

  saveQuestion(key: string, draft: QuizQuestionDraft, isActive?: boolean): Promise<QuizQuestion> {
    const body = { text: draft.text.trim(), kind: draft.kind, isActive, options: draft.options.map((o) => ({ text: o.text.trim(), correct: o.correct })) };
    return draft.id ? this.put<QuizQuestion>(`/segments/${key}/questions/${draft.id}`, body) : this.post<QuizQuestion>(`/segments/${key}/questions`, body);
  }

  /** "Löschen" takes the question out; it stays for the record. */
  takeOutQuestion(key: string, id: string): Promise<unknown> {
    return firstValueFrom(this.http.delete(this.url(`/segments/${key}/questions/${id}`)));
  }

  appeals(key: string, all = false): Promise<QuizAppeal[]> {
    return this.get<QuizAppeal[]>(`/segments/${key}/appeals`, all ? new HttpParams().set('state', 'all') : undefined);
  }

  decide(key: string, appealId: string, accept: boolean, reason: string | null): Promise<QuizAppeal> {
    return this.post<QuizAppeal>(`/segments/${key}/appeals/${appealId}/decide`, { accept, reason });
  }

  statistics(key: string): Promise<QuizStatistics> {
    return this.get<QuizStatistics>(`/segments/${key}/statistics`);
  }

  // ---------------------------------------------------------------- participants and administration

  people(query = ''): Promise<QuizPerson[]> {
    return this.get<QuizPerson[]>('/people', query ? new HttpParams().set('query', query) : undefined);
  }

  /** The whole quiz for the people (the manual trigger): the ones with an open obligation are skipped. */
  assign(employeeIds: string[]): Promise<{ created: { id: string; employeeId: string; dueOn: string }[]; skipped: string[] }> {
    return this.post('/assignments', { employeeIds });
  }

  /** The stores in reach that can be assigned as a whole. */
  stores(): Promise<AssignableStore[]> {
    return this.get<AssignableStore[]>('/stores');
  }

  /** The whole quiz for everybody whose main store this is; the ones with an open obligation are skipped. */
  assignStore(storeId: string): Promise<{ created: { id: string; employeeId: string; dueOn: string }[]; skipped: string[] }> {
    return this.post('/assignments', { storeIds: [storeId] });
  }

  /** Shows the store managers the failed segments of one's own (only the segments, no details). */
  shareFailures(employeeId: string): Promise<{ shared: string[] }> {
    return this.post(`/people/${employeeId}/share-failures`);
  }

  settings(): Promise<QuizSettings> {
    return this.get<QuizSettings>('/settings');
  }

  saveSettings(settings: QuizSettings): Promise<QuizSettings> {
    return this.put<QuizSettings>('/settings', settings);
  }
}
