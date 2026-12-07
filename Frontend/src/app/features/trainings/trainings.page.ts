import { Component, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { WghnSignaturePad } from '../../shared/wghn/wghn-signature-pad';
import { MyTraining, OpenTrainingsService, RunQuestion, TrainingRun, TrainingsApi, dueText, formatDate, openPdf } from './trainings.api';

/**
 * "Schulungen": the trainings of the person, each in two steps: read the document (PDF) and confirm it, then take the quiz. The quiz is shown one screen at a time;
 * the solutions come only after the submission. A training without a quiz is done with the confirmation, one without a document starts with the quiz. The
 * screen guides, the service decides (it will not start a quiz before the document is confirmed).
 */
@Component({
  selector: 'app-trainings',
  imports: [...PAGE_UI, WghnSignaturePad],
  templateUrl: './trainings.page.html',
})
export class TrainingsPage {
  private readonly api = inject(TrainingsApi);
  private readonly open = inject(OpenTrainingsService);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly items = signal<MyTraining[] | null>(null);
  protected readonly run = signal<TrainingRun | null>(null);
  /** The options the person ticked, by question. */
  protected readonly choices = signal<Record<string, string[]>>({});

  protected readonly openItems = computed(() => (this.items() ?? []).filter((t) => t.state === 'open'));
  protected readonly doneItems = computed(() => (this.items() ?? []).filter((t) => t.state === 'done'));
  protected readonly submitted = computed(() => this.run()?.submittedAt != null);
  protected readonly answered = computed(() => (this.run()?.questions ?? []).filter((q) => (this.choices()[q.id] ?? []).length > 0).length);

  protected readonly dueText = dueText;
  protected readonly formatDate = formatDate;

  constructor() {
    void this.reload();
  }

  private async reload(): Promise<void> {
    await this.action.run(async () => {
      this.items.set(await this.api.mine());
      await this.open.refresh();
    });
  }

  // ---------------------------------------------------------------- the document
  protected async openDocument(t: MyTraining): Promise<void> {
    await this.action.run(async () => openPdf(await this.api.document(t.courseId)));
  }

  /** The drawn signatures by assignment (only while the person is on the page; nothing is kept in the browser). */
  protected readonly signatures = signal<Record<string, string | null>>({});

  protected sign(t: MyTraining, png: string | null): void {
    this.signatures.update((s) => ({ ...s, [t.assignmentId]: png }));
  }

  protected signed(t: MyTraining): boolean {
    return !!this.signatures()[t.assignmentId];
  }

  protected async markRead(t: MyTraining): Promise<void> {
    if (t.requiresSignature && !this.signed(t)) {
      this.action.error.set('Bitte unterschreibe im Feld, bevor du bestätigst.');
      return;
    }
    await this.action.run(async () => {
      await this.api.markRead(t.assignmentId, t.requiresSignature ? this.signatures()[t.assignmentId] : null);
      this.signatures.update((s) => ({ ...s, [t.assignmentId]: null }));
      this.items.set(await this.api.mine());
      await this.open.refresh();
    }, t.hasQuiz ? 'Danke. Jetzt kannst du das Quiz starten.' : 'Danke, die Schulung ist erledigt.');
  }

  // ---------------------------------------------------------------- the quiz
  protected async start(t: MyTraining): Promise<void> {
    await this.action.run(async () => this.show(await this.api.startRun(t.assignmentId)));
  }

  private show(run: TrainingRun): void {
    this.run.set(run);
    const chosen: Record<string, string[]> = {};
    for (const q of run.questions) {
      chosen[q.id] = q.options.filter((o) => o.selected).map((o) => o.id);
    }
    this.choices.set(chosen);
  }

  protected isChosen(question: RunQuestion, optionId: string): boolean {
    return (this.choices()[question.id] ?? []).includes(optionId);
  }

  protected choose(question: RunQuestion, optionId: string, checked: boolean): void {
    this.choices.update((c) => {
      const now = c[question.id] ?? [];
      const next = question.kind === 'singlechoice' ? (checked ? [optionId] : []) : checked ? [...new Set([...now, optionId])] : now.filter((id) => id !== optionId);
      return { ...c, [question.id]: next };
    });
  }

  protected onChoose(question: RunQuestion, optionId: string, event: Event): void {
    this.choose(question, optionId, (event.target as HTMLInputElement).checked);
  }

  protected async submit(): Promise<void> {
    const run = this.run();
    if (!run) {
      return;
    }
    await this.action.run(async () => {
      await this.api.saveAnswers(
        run.id,
        run.questions.map((q) => ({ questionId: q.id, optionIds: this.choices()[q.id] ?? [] })),
      );
      this.run.set(await this.api.submit(run.id));
      this.items.set(await this.api.mine());
      await this.open.refresh();
    });
  }

  protected async again(): Promise<void> {
    const run = this.run();
    if (run) {
      this.run.set(null);
      const t = (this.items() ?? []).find((i) => i.assignmentId === run.assignmentId);
      if (t) {
        await this.start(t);
      }
    }
  }

  protected close(): void {
    this.run.set(null);
  }

  protected gradeOf(question: RunQuestion): 'correct' | 'wrong' | null {
    return question.grade === 'correct' ? 'correct' : question.grade === 'wrong' ? 'wrong' : null;
  }
}
