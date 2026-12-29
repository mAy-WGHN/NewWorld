import { Component, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { PersonSource, WghnPerson, WghnPersonPicker } from '../../shared/wghn/wghn-person-picker';
import { WghnFileDrop } from '../../shared/wghn/wghn-file-drop';
import { AssignableStore, WghnStoreAssign } from '../../shared/wghn/wghn-store-assign';
import {
  Course,
  CourseDraft,
  Participant,
  Question,
  QuestionDraft,
  REASON_LABELS,
  STATE_LABELS,
  TrainingsApi,
  emptyQuestion,
  formatDate,
  openPdf,
  openPng,
  questionProblem,
  saveBlob,
} from './trainings.api';

type Tab = 'document' | 'questions' | 'participants';

const blankCourse = (role: string): CourseDraft => ({ name: '', description: '', ownerRole: role, isActive: true, questionsPerRun: 0, passThreshold: 0, refreshMonths: 0, dueDays: 14, assignOnHire: true, requiresSignature: false });

const draftOf = (c: Course): CourseDraft => ({
  name: c.name,
  description: c.description,
  ownerRole: c.ownerRole,
  isActive: c.isActive,
  questionsPerRun: c.questionsPerRun,
  passThreshold: c.passThreshold,
  refreshMonths: c.refreshMonths,
  dueDays: c.dueDays,
  assignOnHire: c.assignOnHire,
  requiresSignature: c.requiresSignature,
});

/**
 * "Schulungen verwalten": the trainings of the role of the person (the administration: all). A training has a name, a PDF (the document that is read first), questions
 * (single or multiple choice) with n asked per run and k needed, a rhythm like the quiz (new people at entry, repetition after some months, by hand) and a list of who did
 * it. The role that creates a training maintains it. The screen guides, the service decides.
 */
@Component({
  selector: 'app-trainings-manage',
  imports: [...PAGE_UI, WghnPersonPicker, WghnFileDrop, WghnStoreAssign],
  templateUrl: './trainings-manage.page.html',
})
export class TrainingsManagePage {
  private readonly api = inject(TrainingsApi);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly courses = signal<Course[] | null>(null);
  protected readonly roles = signal<string[]>([]);

  /** The form of a training: new (no id) or the settings of an existing one. */
  protected readonly form = signal<{ id: string | null; draft: CourseDraft } | null>(null);
  protected readonly selectedId = signal<string | null>(null);
  protected readonly tab = signal<Tab>('questions');
  protected readonly selected = computed(() => (this.courses() ?? []).find((c) => c.id === this.selectedId()) ?? null);

  // the document
  protected readonly file = signal<File | null>(null);
  protected readonly confirmRemoveDocument = signal(false);

  // the questions
  protected readonly questions = signal<Question[]>([]);
  protected readonly questionDraft = signal<QuestionDraft | null>(null);

  // the people
  protected readonly participants = signal<Participant[]>([]);
  protected readonly toAssign = signal<WghnPerson[]>([]);
  protected readonly stores = signal<AssignableStore[]>([]);

  protected readonly stateLabels = STATE_LABELS;
  protected readonly reasonLabels = REASON_LABELS;
  protected readonly formatDate = formatDate;

  /** The people the picker offers (name search in the copy of the employees of the portal). */
  protected readonly people: PersonSource = {
    search: async (query) => (await this.api.people(query)).map<WghnPerson>((p) => ({ employeeId: p.employeeId, name: p.name, personnelNumber: p.personnelNumber })),
    byIds: async () => [],
  };

  constructor() {
    void this.start();
  }

  private async start(): Promise<void> {
    await this.action.run(async () => {
      this.roles.set(await this.api.roles());
      this.courses.set(await this.api.courses());
    });
  }

  private async reloadCourses(): Promise<void> {
    this.courses.set(await this.api.courses());
  }

  // ---------------------------------------------------------------- the training itself
  protected newCourse(): void {
    this.action.clear();
    this.form.set({ id: null, draft: blankCourse(this.roles()[0] ?? '') });
  }

  protected edit(course: Course): void {
    this.action.clear();
    this.form.set({ id: course.id, draft: draftOf(course) });
  }

  protected setText(field: 'name' | 'description' | 'ownerRole', event: Event): void {
    const value = (event.target as HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement).value;
    this.form.update((f) => (f ? { ...f, draft: { ...f.draft, [field]: value } } : f));
  }

  protected setNumber(field: 'questionsPerRun' | 'passThreshold' | 'refreshMonths' | 'dueDays', event: Event): void {
    const value = Number((event.target as HTMLInputElement).value);
    this.form.update((f) => (f ? { ...f, draft: { ...f.draft, [field]: Number.isFinite(value) ? value : 0 } } : f));
  }

  protected setFlag(field: 'isActive' | 'assignOnHire' | 'requiresSignature', event: Event): void {
    const value = (event.target as HTMLInputElement).checked;
    this.form.update((f) => (f ? { ...f, draft: { ...f.draft, [field]: value } } : f));
  }

  /** Switches the signature on or off for the open training at once (also later, for a training that is already running). */
  protected async toggleSignature(event: Event): Promise<void> {
    const id = this.selectedId();
    const value = (event.target as HTMLInputElement).checked;
    if (!id) {
      return;
    }
    const done = await this.action.run(async () => {
      await this.api.update(id, { requiresSignature: value });
      await this.reloadCourses();
    }, value ? 'Die Unterschrift ist eingeschaltet. Wer noch nicht fertig ist, bestätigt erneut mit Unterschrift.' : 'Die Unterschrift ist ausgeschaltet.');
    if (!done) {
      (event.target as HTMLInputElement).checked = !value;
    }
  }

  protected async viewSignature(p: Participant): Promise<void> {
    const id = this.selectedId();
    if (id) {
      await this.action.run(async () => openPng(await this.api.participantSignature(id, p.assignmentId)));
    }
  }

  protected async saveCourse(): Promise<void> {
    const f = this.form();
    if (!f) {
      return;
    }
    if (!f.draft.name.trim()) {
      this.action.error.set('Bitte einen Namen eintragen.');
      return;
    }
    if (!f.draft.ownerRole) {
      this.action.error.set('Bitte die Rolle wählen, die die Schulung pflegt.');
      return;
    }
    let savedId = f.id;
    const message = f.id ? 'Die Schulung ist gespeichert.' : 'Die Schulung ist angelegt. Jetzt Unterlage und Fragen hinzufügen.';
    const done = await this.action.run(async () => {
      const saved = f.id ? await this.api.update(f.id, f.draft) : await this.api.create(f.draft);
      savedId = saved.id;
      await this.reloadCourses();
    }, message);
    if (done && savedId) {
      this.form.set(null);
      await this.manage(savedId, f.id ? this.tab() : 'document');
      this.action.status.set(message); // opening the detail asked the service again, which cleared the message
    }
  }

  // ---------------------------------------------------------------- the detail of one training
  protected async manage(id: string, tab: Tab = 'questions'): Promise<void> {
    this.selectedId.set(id);
    this.questionDraft.set(null);
    this.file.set(null);
    this.confirmRemoveDocument.set(false);
    this.toAssign.set([]);
    await this.openTab(tab);
  }

  protected async openTab(tab: Tab): Promise<void> {
    this.tab.set(tab);
    const id = this.selectedId();
    if (!id) {
      return;
    }
    if (tab === 'questions') {
      await this.action.run(async () => this.questions.set(await this.api.questions(id)));
    } else if (tab === 'participants') {
      await this.action.run(async () => {
        this.participants.set(await this.api.participants(id));
        this.stores.set(await this.api.stores());
      });
    }
  }

  protected closeDetail(): void {
    this.selectedId.set(null);
  }

  // ---------------------------------------------------------------- the PDF
  protected async viewDocument(): Promise<void> {
    const id = this.selectedId();
    if (id) {
      await this.action.run(async () => openPdf(await this.api.document(id)));
    }
  }

  protected async upload(): Promise<void> {
    const id = this.selectedId();
    const file = this.file();
    if (!id || !file) {
      return;
    }
    const done = await this.action.run(async () => {
      await this.api.uploadDocument(id, file);
      await this.reloadCourses();
    }, 'Die Unterlage ist hochgeladen. Wer die Schulung noch nicht abgeschlossen hat, liest die neue Fassung.');
    if (done) {
      this.file.set(null);
    }
  }

  protected async removeDocument(): Promise<void> {
    const id = this.selectedId();
    if (!id) {
      return;
    }
    const done = await this.action.run(async () => {
      await this.api.deleteDocument(id);
      await this.reloadCourses();
    }, 'Die Unterlage ist entfernt.');
    if (done) {
      this.confirmRemoveDocument.set(false);
    }
  }

  // ---------------------------------------------------------------- the questions
  protected newQuestion(): void {
    this.action.clear();
    this.questionDraft.set(emptyQuestion());
  }

  protected editQuestion(q: Question): void {
    this.action.clear();
    this.questionDraft.set({ id: q.id, text: q.text, kind: q.kind, options: q.options.map((o) => ({ text: o.text, correct: o.correct })) });
  }

  protected setQuestionText(event: Event): void {
    const text = (event.target as HTMLTextAreaElement).value;
    this.questionDraft.update((d) => (d ? { ...d, text } : d));
  }

  protected setKind(event: Event): void {
    const kind = (event.target as HTMLSelectElement).value as QuestionDraft['kind'];
    this.questionDraft.update((d) => {
      if (!d) {
        return d;
      }
      // single choice has exactly one right answer: keep the first one
      const first = d.options.findIndex((o) => o.correct);
      return { ...d, kind, options: kind === 'singlechoice' ? d.options.map((o, i) => ({ ...o, correct: i === Math.max(first, 0) })) : d.options };
    });
  }

  protected setOptionText(index: number, event: Event): void {
    const text = (event.target as HTMLInputElement).value;
    this.questionDraft.update((d) => (d ? { ...d, options: d.options.map((o, i) => (i === index ? { ...o, text } : o)) } : d));
  }

  protected setCorrect(index: number, event: Event): void {
    const checked = (event.target as HTMLInputElement).checked;
    this.questionDraft.update((d) => {
      if (!d) {
        return d;
      }
      return { ...d, options: d.options.map((o, i) => (d.kind === 'singlechoice' ? { ...o, correct: i === index } : i === index ? { ...o, correct: checked } : o)) };
    });
  }

  protected addOption(): void {
    this.questionDraft.update((d) => (d && d.options.length < 10 ? { ...d, options: [...d.options, { text: '', correct: false }] } : d));
  }

  protected removeOption(index: number): void {
    this.questionDraft.update((d) => (d && d.options.length > 2 ? { ...d, options: d.options.filter((_, i) => i !== index) } : d));
  }

  protected async saveQuestion(): Promise<void> {
    const id = this.selectedId();
    const d = this.questionDraft();
    if (!id || !d) {
      return;
    }
    const problem = questionProblem(d);
    if (problem) {
      this.action.error.set(problem);
      return;
    }
    const done = await this.action.run(async () => {
      await this.api.saveQuestion(id, d);
      this.questions.set(await this.api.questions(id));
      await this.reloadCourses();
    }, 'Die Frage ist gespeichert.');
    if (done) {
      this.questionDraft.set(null);
    }
  }

  protected async toggleQuestion(q: Question): Promise<void> {
    const id = this.selectedId();
    if (!id) {
      return;
    }
    await this.action.run(async () => {
      await this.api.setQuestionActive(id, q, !q.isActive);
      this.questions.set(await this.api.questions(id));
      await this.reloadCourses();
    }, q.isActive ? 'Die Frage ist herausgenommen (sie bleibt gespeichert).' : 'Die Frage ist wieder dabei.');
  }

  // ---------------------------------------------------------------- the people
  protected pick(person: WghnPerson | null): void {
    if (person) {
      this.toAssign.update((list) => (list.some((p) => p.employeeId === person.employeeId) ? list : [...list, person]));
    }
  }

  protected unpick(id: string): void {
    this.toAssign.update((list) => list.filter((p) => p.employeeId !== id));
  }

  protected async assign(): Promise<void> {
    const id = this.selectedId();
    if (!id || this.toAssign().length === 0) {
      return;
    }
    let result = { created: 0, skipped: 0 };
    const done = await this.action.run(async () => {
      result = await this.api.assign(id, this.toAssign().map((p) => p.employeeId));
      this.participants.set(await this.api.participants(id));
      await this.reloadCourses();
    });
    if (done) {
      this.toAssign.set([]);
      this.report(result);
    }
  }

  protected async assignStore(store: AssignableStore): Promise<void> {
    const id = this.selectedId();
    if (!id) {
      return;
    }
    let result = { created: 0, skipped: 0 };
    const done = await this.action.run(async () => {
      result = await this.api.assignStore(id, store.storeId);
      this.participants.set(await this.api.participants(id));
      await this.reloadCourses();
    });
    if (done) {
      this.report(result);
    }
  }

  private report(result: { created: number; skipped: number }): void {
    this.action.status.set(
      result.created > 0
        ? `Zugewiesen an ${result.created} ${result.created === 1 ? 'Person' : 'Personen'}${result.skipped > 0 ? `, ${result.skipped} übersprungen (hat die Schulung schon offen oder ist nicht mehr dabei)` : ''}. Sie werden benachrichtigt.`
        : 'Niemand neu zugewiesen: Die Personen haben die Schulung schon offen oder sind nicht mehr dabei.',
    );
  }

  protected async downloadCsv(): Promise<void> {
    const course = this.selected();
    if (!course) {
      return;
    }
    await this.action.run(async () => saveBlob(await this.api.participantsCsv(course.id), `${course.name.replace(/[^\p{L}\p{N}]+/gu, '-')}-nachweis.csv`));
  }
}
