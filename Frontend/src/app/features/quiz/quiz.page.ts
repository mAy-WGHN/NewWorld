import { Component, computed, inject, signal } from '@angular/core';
import { PAGE_UI } from '../../shared/wghn/material';
import { ActionState } from '../../shared/wghn/action-state';
import { QuizApi } from './quiz.api';
import {
  QuizMyAssignment,
  QuizResult,
  QuizResultQuestion,
  QuizRun,
  appealLabel,
  countsText,
  decisionText,
  formatDate,
  formatDateTime,
  gradeLabel,
  outcomeLabel,
  quizError,
  reasonLabel,
} from './quiz-models';

/**
 * "Quiz" (my quiz): the obligations of the person, taking a run (answers without the solution, saved on the way), the result with the points per segment
 * (each can be opened to see the own choice and the right answer) and the appeal against a question that was answered wrong. The screen only guides; the
 * service draws, grades and decides.
 */
@Component({
  selector: 'app-quiz',
  imports: [...PAGE_UI],
  templateUrl: './quiz.page.html',
})
export class QuizPage {
  private readonly api = inject(QuizApi);

  protected readonly items = signal<QuizMyAssignment[] | null>(null);
  protected readonly loading = signal(false);
  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;

  /** The run that is being taken, or the result that is being looked at. */
  protected readonly run = signal<QuizRun | null>(null);
  protected readonly result = signal<QuizResult | null>(null);
  protected readonly confirmSubmit = signal(false);

  protected readonly expanded = signal<ReadonlySet<string>>(new Set());
  protected readonly appealing = signal<{ questionId: string; reason: string } | null>(null);

  protected readonly open = computed(() => (this.items() ?? []).filter((a) => a.state === 'open'));
  protected readonly finished = computed(() => (this.items() ?? []).filter((a) => a.state === 'passed'));

  /** How many questions of the run are answered. */
  protected readonly answered = computed(() => this.run()?.questions.filter((q) => q.options.some((o) => o.selected)).length ?? 0);

  protected readonly reasonLabel = reasonLabel;
  protected readonly formatDate = formatDate;
  protected readonly formatDateTime = formatDateTime;
  protected readonly gradeLabel = gradeLabel;
  protected readonly outcomeLabel = outcomeLabel;
  protected readonly appealLabel = appealLabel;
  protected readonly countsText = countsText;
  protected readonly decisionText = decisionText;

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.loading.set(true);
    try {
      this.items.set(await this.api.mine());
      this.action.clear();
    } catch (error) {
      this.action.error.set(quizError(error));
    } finally {
      this.loading.set(false);
    }
  }

  protected segmentText(a: QuizMyAssignment): string {
    return a.segments.length === 0 ? 'Das ganze Quiz' : `Wiederholung: ${a.segments.map((s) => s.name).join(', ')}`;
  }

  // ---------------------------------------------------------------- taking

  protected async start(a: QuizMyAssignment): Promise<void> {
    await this.action.run(async () => {
      this.result.set(null);
      this.run.set(await this.api.startRun(a.id));
      this.confirmSubmit.set(false);
    });
  }

  protected select(question: QuizRun['questions'][number], optionId: string, checked: boolean): void {
    const run = this.run();
    if (!run) {
      return;
    }
    const selected = question.options.filter((o) => o.selected).map((o) => o.id);
    const next = question.kind === 'singlechoice' ? [optionId] : checked ? [...selected, optionId] : selected.filter((id) => id !== optionId);
    // shown at once, saved on the way: a run that is closed in the middle can be continued
    this.run.set({ ...run, questions: run.questions.map((q) => (q.id === question.id ? { ...q, options: q.options.map((o) => ({ ...o, selected: next.includes(o.id) })) } : q)) });
    void this.action.run(() => this.api.saveAnswers(run.id, [{ questionId: question.id, optionIds: next }]));
  }

  protected leave(): void {
    this.run.set(null);
    this.result.set(null);
    this.expanded.set(new Set());
    this.appealing.set(null);
    this.action.clear();
    void this.load();
  }

  protected askSubmit(): void {
    this.confirmSubmit.set(true);
  }

  protected async submit(): Promise<void> {
    const run = this.run();
    if (!run) {
      return;
    }
    const done = await this.action.run(async () => {
      this.result.set(await this.api.submit(run.id));
      this.run.set(null);
    });
    this.confirmSubmit.set(false);
    if (done) {
      void this.load();
    }
  }

  // ---------------------------------------------------------------- result

  protected async showResult(runId: string): Promise<void> {
    await this.action.run(async () => {
      this.run.set(null);
      this.result.set(await this.api.result(runId));
    });
  }

  protected toggle(segmentId: string): void {
    this.expanded.update((set) => {
      const next = new Set(set);
      if (!next.delete(segmentId)) {
        next.add(segmentId);
      }
      return next;
    });
  }

  protected questionsOf(segmentId: string): QuizResultQuestion[] {
    return (this.result()?.questions ?? []).filter((q) => q.segmentId === segmentId);
  }

  protected startAppeal(question: QuizResultQuestion): void {
    this.appealing.set({ questionId: question.id, reason: '' });
  }

  protected setReason(event: Event): void {
    const text = (event.target as HTMLTextAreaElement).value;
    this.appealing.update((a) => (a ? { ...a, reason: text } : a));
  }

  protected async sendAppeal(): Promise<void> {
    const form = this.appealing();
    const result = this.result();
    if (!form || !result) {
      return;
    }
    if (!form.reason.trim()) {
      this.action.error.set('Bitte kurz begründen, warum die Frage falsch bewertet wurde.');
      return;
    }
    const done = await this.action.run(async () => {
      await this.api.appeal(result.runId, form.questionId, form.reason.trim());
      this.result.set(await this.api.result(result.runId)); // the question is now "zu prüfen" and the points are recalculated
    }, 'Der Einspruch ist eingegangen. Die Frage zählt bis zur Entscheidung weder als richtig noch als falsch.');
    if (done) {
      this.appealing.set(null);
    }
  }
}
