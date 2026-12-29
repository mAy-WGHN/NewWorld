import { Component, computed, inject, signal } from '@angular/core';
import { AuthService } from '../../core/auth/auth.service';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { FilterOption, TABLE_UI, TableState } from '../../shared/wghn/table-state';
import { AssignableStore, WghnStoreAssign } from '../../shared/wghn/wghn-store-assign';
import type { WghnColumn } from '../../shared/wghn/wghn-table';
import { QuizApi } from './quiz.api';
import {
  QuizAppeal,
  QuizPerson,
  QuizQuestion,
  QuizQuestionDraft,
  QuizSegment,
  QuizSettings,
  QuizStatistics,
  appealLabel,
  countsText,
  formatDate,
  formatDateTime,
  outcomeLabel,
  questionProblem,
  settingsProblem,
  statusLabel,
} from './quiz-models';

type Tab = 'questions' | 'people' | 'settings';

const emptyDraft = (): QuizQuestionDraft => ({
  id: null,
  text: '',
  kind: 'singlechoice',
  options: [
    { text: '', correct: true },
    { text: '', correct: false },
  ],
});

/**
 * "Quiz verwalten": for the teams of the segments (their own questions, n and k, appeals, statistics), for those who see participants (status, points,
 * trigger the whole quiz, show failed segments to the store managers) and for the administration (segments, intervals, deadlines). The screen only guides what
 * is offered; the service decides and limits everything to what the person may.
 */
@Component({
  selector: 'app-quiz-manage',
  imports: [...PAGE_UI, ...TABLE_UI, WghnStoreAssign],
  templateUrl: './quiz-manage.page.html',
})
export class QuizManagePage {
  private readonly api = inject(QuizApi);
  private readonly auth = inject(AuthService);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;

  private readonly keys = computed(() => this.auth.privileges().grants.map((g) => g.key));
  protected readonly canTeam = computed(() => this.keys().some((k) => k.startsWith('quiz-') && k.endsWith(':manage')));
  protected readonly canPeople = computed(() => this.auth.privileges().hasAny(['quiz:read-status', 'quiz:read-scores', 'quiz:assign']));
  protected readonly canAdmin = computed(() => this.auth.privileges().has('quiz:manage-settings'));
  protected readonly canAssign = computed(() => this.auth.privileges().has('quiz:assign'));
  protected readonly canShare = computed(() => this.auth.privileges().has('quiz:share-failures'));
  protected readonly canScores = computed(() => this.auth.privileges().has('quiz:read-scores'));

  protected readonly tab = signal<Tab>('questions');
  protected readonly tabs = computed(() => [
    ...(this.canTeam() || this.canAdmin() ? [{ id: 'questions' as Tab, label: 'Fragen' }] : []),
    ...(this.canPeople() ? [{ id: 'people' as Tab, label: 'Teilnehmende' }] : []),
    ...(this.canAdmin() ? [{ id: 'settings' as Tab, label: 'Einstellungen' }] : []),
  ]);

  // ---------------------------------------------------------------- questions
  protected readonly segments = signal<QuizSegment[] | null>(null);
  protected readonly selectedKey = signal('');
  protected readonly selected = computed(() => this.segments()?.find((s) => s.key === this.selectedKey()) ?? null);
  protected readonly questions = signal<QuizQuestion[] | null>(null);
  protected readonly draft = signal<QuizQuestionDraft | null>(null);
  protected readonly perRun = signal(0);
  protected readonly threshold = signal(0);
  protected readonly appeals = signal<QuizAppeal[]>([]);
  protected readonly deciding = signal<{ id: string; reason: string } | null>(null);
  protected readonly statistics = signal<QuizStatistics | null>(null);
  protected readonly confirmTakeOut = signal<string | null>(null);

  // ---------------------------------------------------------------- people
  protected readonly people = signal<QuizPerson[] | null>(null);
  protected readonly stores = signal<AssignableStore[]>([]);
  protected readonly table = new TableState<QuizPerson>(() => this.people() ?? [], {
    columns: {
      name: (p) => p.name,
      status: (p) => p.status,
      due: (p) => p.dueOn ?? '',
      score: (p) => (p.score ? p.score.correct / Math.max(p.score.asked, 1) : -1),
    },
    sortKey: 'name',
    search: (p) => p.name,
    filters: { status: (p, value) => p.status === value },
  });
  protected readonly statusOptions: FilterOption[] = [
    { value: '', label: 'Alle' },
    { value: 'overdue', label: 'Überfällig' },
    { value: 'open', label: 'Offen' },
    { value: 'done', label: 'Erledigt' },
    { value: 'none', label: 'Nicht zugewiesen' },
  ];
  protected readonly columns = computed<WghnColumn[]>(() => [
    { key: 'name', header: 'Name', sortable: true, rowHeader: true },
    { key: 'status', header: 'Stand', sortable: true },
    { key: 'due', header: 'Fällig', sortable: true, nowrap: true },
    ...(this.canScores() ? [{ key: 'score', header: 'Punkte', sortable: true } as WghnColumn] : []),
    { key: 'shared', header: 'Gezeigt' },
    { key: 'actions', header: 'Aktionen', hideHeader: true },
  ]);
  protected readonly rowId = (p: QuizPerson): string => p.employeeId;

  // ---------------------------------------------------------------- settings
  protected readonly settings = signal<QuizSettings | null>(null);
  protected readonly newSegment = signal({ key: '', name: '' });

  protected readonly appealLabel = appealLabel;
  protected readonly countsText = countsText;
  protected readonly formatDate = formatDate;
  protected readonly formatDateTime = formatDateTime;
  protected readonly outcomeLabel = outcomeLabel;
  protected readonly statusLabel = statusLabel;

  constructor() {
    const first = this.tabs()[0];
    if (first) {
      this.tab.set(first.id);
      void this.open(first.id);
    }
  }

  protected async open(tab: Tab): Promise<void> {
    this.tab.set(tab);
    this.action.clear();
    if (tab === 'questions') {
      await this.loadSegments();
    } else if (tab === 'people') {
      await this.action.run(async () => {
        this.people.set(await this.api.people());
        this.stores.set(this.canAssign() ? await this.api.stores() : []);
      });
    } else {
      await this.action.run(async () => {
        this.settings.set(await this.api.settings());
        this.segments.set(await this.api.segments());
      });
    }
  }

  // ---------------------------------------------------------------- questions: segment, settings, list

  private async loadSegments(keep?: string): Promise<void> {
    await this.action.run(async () => {
      const list = await this.api.segments();
      this.segments.set(list);
      const key = list.some((s) => s.key === (keep ?? this.selectedKey())) ? (keep ?? this.selectedKey()) : (list[0]?.key ?? '');
      await this.select(key);
    });
  }

  protected async select(key: string): Promise<void> {
    this.selectedKey.set(key);
    this.draft.set(null);
    this.deciding.set(null);
    this.statistics.set(null);
    this.questions.set(null);
    const segment = this.selected();
    if (!segment) {
      return;
    }
    this.perRun.set(segment.questionsPerRun);
    this.threshold.set(segment.passThreshold);
    const [questions, appeals] = await Promise.all([this.api.questions(key), this.api.appeals(key)]);
    this.questions.set(questions);
    this.appeals.set(appeals);
  }

  protected onSegment(event: Event): void {
    void this.action.run(() => this.select((event.target as HTMLSelectElement).value));
  }

  protected setNumber(field: 'perRun' | 'threshold', event: Event): void {
    const value = Number((event.target as HTMLInputElement).value);
    (field === 'perRun' ? this.perRun : this.threshold).set(Number.isFinite(value) ? value : 0);
  }

  protected async saveSettings(): Promise<void> {
    const segment = this.selected();
    if (!segment) {
      return;
    }
    const problem = settingsProblem(this.perRun(), this.threshold(), segment.activeQuestions);
    if (problem) {
      this.action.error.set(problem);
      return;
    }
    await this.action.run(async () => {
      await this.api.saveSegmentSettings(segment.key, this.perRun(), this.threshold());
      await this.refreshSegment(segment.key);
    }, 'Die Einstellungen sind gespeichert.');
  }

  private async refreshSegment(key: string): Promise<void> {
    const list = await this.api.segments();
    this.segments.set(list);
    this.questions.set(await this.api.questions(key));
  }

  // ---------------------------------------------------------------- questions: form

  protected startCreate(): void {
    this.draft.set(emptyDraft());
  }

  protected startEdit(q: QuizQuestion): void {
    this.draft.set({ id: q.id, text: q.text, kind: q.kind, options: q.options.map((o) => ({ text: o.text, correct: o.correct })) });
  }

  protected setText(event: Event): void {
    const text = (event.target as HTMLTextAreaElement).value;
    this.draft.update((d) => (d ? { ...d, text } : d));
  }

  protected setKind(event: Event): void {
    const kind = (event.target as HTMLSelectElement).value === 'multiplechoice' ? 'multiplechoice' : 'singlechoice';
    this.draft.update((d) => {
      if (!d) {
        return d;
      }
      // single choice keeps only the first correct answer
      let seen = false;
      const options = kind === 'singlechoice' ? d.options.map((o) => (o.correct && !seen ? ((seen = true), o) : { ...o, correct: false })) : d.options;
      return { ...d, kind, options };
    });
  }

  protected setOptionText(index: number, event: Event): void {
    const text = (event.target as HTMLInputElement).value;
    this.draft.update((d) => (d ? { ...d, options: d.options.map((o, i) => (i === index ? { ...o, text } : o)) } : d));
  }

  protected setOptionCorrect(index: number, event: Event): void {
    const correct = (event.target as HTMLInputElement).checked;
    this.draft.update((d) => (d ? { ...d, options: d.options.map((o, i) => (d.kind === 'singlechoice' ? { ...o, correct: i === index } : i === index ? { ...o, correct } : o)) } : d));
  }

  protected addOption(): void {
    this.draft.update((d) => (d && d.options.length < 10 ? { ...d, options: [...d.options, { text: '', correct: false }] } : d));
  }

  protected removeOption(index: number): void {
    this.draft.update((d) => (d && d.options.length > 2 ? { ...d, options: d.options.filter((_, i) => i !== index) } : d));
  }

  protected async saveQuestion(): Promise<void> {
    const draft = this.draft();
    const segment = this.selected();
    if (!draft || !segment) {
      return;
    }
    const problem = questionProblem(draft);
    if (problem) {
      this.action.error.set(problem);
      return;
    }
    const done = await this.action.run(async () => {
      await this.api.saveQuestion(segment.key, draft, true);
      await this.refreshSegment(segment.key);
    }, draft.id ? 'Die Frage ist gespeichert.' : 'Die Frage ist angelegt.');
    if (done) {
      this.draft.set(null);
    }
  }

  /** "Löschen" takes the question out (it stays for the record); asks first. */
  protected async takeOut(q: QuizQuestion): Promise<void> {
    const segment = this.selected();
    if (!segment) {
      return;
    }
    if (this.confirmTakeOut() !== q.id) {
      this.confirmTakeOut.set(q.id);
      return;
    }
    this.confirmTakeOut.set(null);
    await this.action.run(async () => {
      await this.api.takeOutQuestion(segment.key, q.id);
      await this.refreshSegment(segment.key);
    }, 'Die Frage ist herausgenommen. Sie bleibt für bisherige Ergebnisse erhalten.');
  }

  protected async bringBack(q: QuizQuestion): Promise<void> {
    const segment = this.selected();
    if (!segment) {
      return;
    }
    await this.action.run(async () => {
      await this.api.saveQuestion(segment.key, { id: q.id, text: q.text, kind: q.kind, options: q.options.map((o) => ({ text: o.text, correct: o.correct })) }, true);
      await this.refreshSegment(segment.key);
    }, 'Die Frage ist wieder aktiv.');
  }

  // ---------------------------------------------------------------- questions: appeals and statistics

  protected startDecide(a: QuizAppeal): void {
    this.deciding.set({ id: a.id, reason: '' });
  }

  protected setDecisionReason(event: Event): void {
    const reason = (event.target as HTMLTextAreaElement).value;
    this.deciding.update((d) => (d ? { ...d, reason } : d));
  }

  protected async decide(a: QuizAppeal, accept: boolean): Promise<void> {
    const segment = this.selected();
    const form = this.deciding();
    if (!segment) {
      return;
    }
    const reason = form?.id === a.id ? form.reason.trim() : '';
    if (!accept && !reason) {
      this.action.error.set('Bitte die Ablehnung begründen.');
      return;
    }
    const done = await this.action.run(async () => {
      await this.api.decide(segment.key, a.id, accept, reason || null);
      this.appeals.set(await this.api.appeals(segment.key));
    }, accept ? 'Der Einspruch ist angenommen: die Frage zählt als richtig. Bitte die Frage überarbeiten.' : 'Der Einspruch ist abgelehnt.');
    if (done) {
      this.deciding.set(null);
    }
  }

  protected async showStatistics(): Promise<void> {
    const segment = this.selected();
    if (!segment) {
      return;
    }
    if (this.statistics()) {
      this.statistics.set(null);
      return;
    }
    await this.action.run(async () => this.statistics.set(await this.api.statistics(segment.key)));
  }

  // ---------------------------------------------------------------- people

  protected async assign(p: QuizPerson): Promise<void> {
    let created = false;
    const done = await this.action.run(async () => {
      created = (await this.api.assign([p.employeeId])).created.length > 0;
      this.people.set(await this.api.people());
    });
    if (done) {
      this.action.status.set(created ? `${p.name} bekommt das ganze Quiz.` : `${p.name} hat schon ein offenes Quiz.`);
    }
  }

  protected async assignStore(store: AssignableStore): Promise<void> {
    let created = 0;
    let skipped = 0;
    const done = await this.action.run(async () => {
      const result = await this.api.assignStore(store.storeId);
      created = result.created.length;
      skipped = result.skipped.length;
      this.people.set(await this.api.people());
    });
    if (done) {
      this.action.status.set(
        created > 0
          ? `${store.name}: ${created} ${created === 1 ? 'Person bekommt' : 'Personen bekommen'} das ganze Quiz${skipped > 0 ? `, ${skipped} übersprungen (hat schon ein offenes Quiz)` : ''}.`
          : `${store.name}: Alle haben schon ein offenes Quiz.`,
      );
    }
  }

  protected async share(p: QuizPerson): Promise<void> {
    await this.action.run(async () => {
      const result = await this.api.shareFailures(p.employeeId);
      this.people.set(await this.api.people());
      return result;
    }, `Die Filialleitung sieht jetzt, dass ${p.name} in deinen Segmenten nicht bestanden hat (nur die Segmente, keine Details).`);
  }

  // ---------------------------------------------------------------- settings

  protected setSetting(field: keyof QuizSettings, event: Event): void {
    const raw = (event.target as HTMLInputElement).value;
    this.settings.update((s) => (s ? { ...s, [field]: field === 'assignFrom' ? raw || null : Number(raw) } : s));
  }

  protected async saveAdminSettings(): Promise<void> {
    const settings = this.settings();
    if (!settings) {
      return;
    }
    await this.action.run(async () => this.settings.set(await this.api.saveSettings(settings)), 'Die Einstellungen sind gespeichert.');
  }

  protected setNewSegment(field: 'key' | 'name', event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.newSegment.update((s) => ({ ...s, [field]: value }));
  }

  protected async createSegment(): Promise<void> {
    const form = this.newSegment();
    const done = await this.action.run(async () => {
      await this.api.createSegment(form.key.trim(), form.name.trim());
      this.segments.set(await this.api.segments());
    }, 'Das Segment ist angelegt. Das Recht dafür steht danach in Access zur Verfügung.');
    if (done) {
      this.newSegment.set({ key: '', name: '' });
    }
  }

  protected async toggleSegment(s: QuizSegment): Promise<void> {
    await this.action.run(async () => {
      await this.api.updateSegment(s.key, s.name, !s.isActive);
      this.segments.set(await this.api.segments());
    });
  }

}
