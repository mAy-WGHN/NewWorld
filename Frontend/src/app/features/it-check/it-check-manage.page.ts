import { Component, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { EditEntry, ItCheckApi, Overview, REVIEW_OPTIONS, Row, SCAN_OPTIONS, STATE_LABELS, Settings, UPDATE_OPTIONS, editProblem, currentMonth, formatDate, monthName, openImage, saveBlob, scanLabel, shiftMonth, updateLabel } from './it-check.api';

/**
 * "Sicherheitscheck verwalten" (the IT): who confirmed the monthly security check, who did not, and what needs attention. A row opens with the note and the two screenshots;
 * what was reported can be marked as done with a note. The IT sets the reminders (switched off until set) and exports the monthly report for the whole Head Office team as a PDF.
 */
@Component({
  selector: 'app-it-check-manage',
  imports: [...PAGE_UI],
  templateUrl: './it-check-manage.page.html',
})
export class ItCheckManagePage {
  private readonly api = inject(ItCheckApi);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly thisMonth = currentMonth();
  protected readonly month = signal(this.thisMonth);
  protected readonly overview = signal<Overview | null>(null);
  protected readonly selectedId = signal<string | null>(null);
  protected readonly reviewNote = signal('');
  protected readonly flagNote = signal('');
  /** The entry the IT edits (by person) and the form. */
  protected readonly editing = signal<string | null>(null);
  protected readonly draft = signal<EditEntry | null>(null);
  protected readonly scanOptions = SCAN_OPTIONS;
  protected readonly updateOptions = UPDATE_OPTIONS;
  protected readonly reviewOptions = REVIEW_OPTIONS;
  protected readonly filter = signal<'all' | 'attention' | 'open'>('all');

  protected readonly settings = signal<Settings | null>(null);
  protected readonly showSettings = signal(false);

  protected readonly title = computed(() => monthName(this.month()));
  protected readonly isCurrent = computed(() => this.month() >= this.thisMonth);
  protected readonly selected = computed(() => this.overview()?.rows.find((r) => r.employeeId === this.selectedId()) ?? null);
  protected readonly rows = computed(() => {
    const all = this.overview()?.rows ?? [];
    const f = this.filter();
    return f === 'attention' ? all.filter((r) => r.state === 'attention') : f === 'open' ? all.filter((r) => r.state === 'open' || r.state === 'overdue') : all;
  });

  protected readonly stateLabels = STATE_LABELS;
  protected readonly scanLabel = scanLabel;
  protected readonly updateLabel = updateLabel;
  protected readonly formatDate = formatDate;

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    await this.action.run(async () => {
      this.overview.set(await this.api.overview(this.month()));
      this.settings.set(await this.api.settings());
    });
  }

  protected async go(delta: number): Promise<void> {
    this.month.set(shiftMonth(this.month(), delta));
    this.selectedId.set(null);
    await this.load();
  }

  protected select(row: Row): void {
    this.selectedId.set(this.selectedId() === row.employeeId ? null : row.employeeId);
    this.reviewNote.set('');
    this.flagNote.set('');
    this.cancelEdit();
  }

  protected setNote(event: Event): void {
    this.reviewNote.set((event.target as HTMLTextAreaElement).value);
  }

  protected async openScreenshot(id: string): Promise<void> {
    await this.action.run(async () => openImage(await this.api.image(id)));
  }

  protected async resolve(row: Row): Promise<void> {
    if (!row.checkId) {
      return;
    }
    await this.action.run(async () => {
      await this.api.review(row.checkId!, this.reviewNote());
      this.overview.set(await this.api.overview(this.month()));
    }, `Als erledigt markiert: ${row.name}.`);
  }

  // ---------------------------------------------------------------- editing an entry (any direction)
  protected startEdit(row: Row): void {
    this.action.clear();
    this.editing.set(row.employeeId);
    this.draft.set({ scan: row.scan ?? 'clean', updates: row.updates ?? 'uptodate', note: row.note ?? '', review: row.review, reviewNote: row.reviewNote ?? '' });
  }

  protected cancelEdit(): void {
    this.editing.set(null);
    this.draft.set(null);
  }

  protected setDraft<K extends keyof EditEntry>(field: K, value: EditEntry[K]): void {
    this.draft.update((d) => (d ? { ...d, [field]: value } : d));
  }

  protected setDraftText(field: 'note' | 'reviewNote', event: Event): void {
    this.setDraft(field, (event.target as HTMLTextAreaElement).value);
  }

  protected async saveEdit(row: Row): Promise<void> {
    const d = this.draft();
    if (!d || !row.checkId) {
      return;
    }
    const problem = editProblem(d);
    if (problem) {
      this.action.error.set(problem);
      return;
    }
    const done = await this.action.run(async () => {
      await this.api.edit(row.checkId!, d);
      this.overview.set(await this.api.overview(this.month()));
    }, `Gespeichert: der Eintrag von ${row.name} ist geändert.`);
    if (done) {
      this.cancelEdit();
    }
  }

  protected setFlagNote(event: Event): void {
    this.flagNote.set((event.target as HTMLTextAreaElement).value);
  }

  /** Something showed on the screenshots although the person said all was fine (or a handled entry has to be looked at again): the IT flags the entry with a note. */
  protected async flag(row: Row): Promise<void> {
    if (!row.checkId) {
      return;
    }
    if (!this.flagNote().trim()) {
      this.action.error.set('Bitte kurz beschreiben, was auf den Screenshots aufgefallen ist.');
      return;
    }
    const done = await this.action.run(async () => {
      await this.api.flag(row.checkId!, this.flagNote());
      this.overview.set(await this.api.overview(this.month()));
    }, `Markiert: ${row.name} braucht Aufmerksamkeit.`);
    if (done) {
      this.flagNote.set('');
    }
  }

  protected async downloadReport(): Promise<void> {
    await this.action.run(async () => saveBlob(await this.api.report(this.month()), `it-sicherheit-${this.month()}.pdf`));
  }

  // ---------------------------------------------------------------- the settings
  protected edit(field: 'reminderDay' | 'dueDay', event: Event): void {
    const value = Number((event.target as HTMLInputElement).value);
    this.settings.update((s) => (s ? { ...s, [field]: Number.isFinite(value) ? value : 0 } : s));
  }

  protected toggleEnabled(event: Event): void {
    const enabled = (event.target as HTMLInputElement).checked;
    this.settings.update((s) => (s ? { ...s, enabled } : s));
  }

  protected async saveSettings(): Promise<void> {
    const s = this.settings();
    if (!s) {
      return;
    }
    await this.action.run(async () => {
      this.settings.set(await this.api.saveSettings(s));
      this.overview.set(await this.api.overview(this.month()));
    }, s.enabled ? 'Gespeichert. Die Erinnerungen laufen.' : 'Gespeichert. Die Erinnerungen sind ausgeschaltet.');
  }
}
