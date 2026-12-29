import { Component, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { ChecklistApi, MyTask, formatDate, kindLabel } from './checklist.api';

/**
 * "On-/Offboarding-Aufgaben": the points of the on- and offboarding lists that this person is responsible for (as a member of a group or as store manager of the store of the
 * new colleague). A point is ticked off with an optional note. The service decides who may; the page only shows what the service sends.
 */
@Component({
  selector: 'app-tasks',
  imports: [...PAGE_UI],
  template: `
    <p class="m-0 mb-1 text-xs font-semibold uppercase tracking-widest text-on-surface-variant">Erledigen</p>
    <wghn-page-head title="On-/Offboarding-Aufgaben" />
    <p class="m-0 mb-5 text-on-surface-variant">Aufgaben zu Eintritt und Austritt von Kolleginnen und Kollegen, für die du zuständig bist.</p>
    <wghn-action-messages [state]="action" />

    @if (tasks(); as list) {
      @if (list.length === 0) {
        <p class="m-0 text-on-surface-variant" data-testid="empty">Im Moment gibt es keine offenen Aufgaben für dich.</p>
      }
      <div class="flex flex-col gap-2.5" role="list">
        @for (t of list; track t.itemId) {
          <wghn-row-card [attention]="t.overdue" data-testid="task">
            <div class="flex flex-wrap items-start justify-between gap-3">
              <div class="min-w-0">
                <strong>{{ t.title }}</strong>
                <small class="block text-on-surface-variant">
                  {{ kindLabel(t.kind) }}: {{ t.personName }} · fällig am {{ formatDate(t.dueOn) }}
                  @if (t.overdue) {
                    · <span class="font-semibold text-error" data-testid="overdue">überfällig</span>
                  }
                </small>
                @if (t.description) {
                  <small class="mt-1 block">{{ t.description }}</small>
                }
              </div>
              <div class="flex flex-wrap items-center gap-2">
                @if (open() === t.itemId) {
                  <input class="rounded-xl border border-outline-variant bg-surface px-3 py-2" maxlength="500" placeholder="Notiz (freiwillig)" aria-label="Notiz" data-testid="note" [value]="note()" (input)="setNote($event)" />
                  <button mat-flat-button type="button" data-action="confirm" [disabled]="busy()" (click)="complete(t)">Erledigt</button>
                  <button mat-button type="button" (click)="open.set(null)">Abbrechen</button>
                } @else {
                  <button mat-stroked-button type="button" data-action="complete" [disabled]="busy()" (click)="start(t)">Erledigt…</button>
                }
              </div>
            </div>
          </wghn-row-card>
        }
      </div>
    } @else {
      <wghn-loading />
    }
  `,
})
export class TasksPage {
  private readonly api = inject(ChecklistApi);

  protected readonly tasks = signal<MyTask[] | null>(null);
  protected readonly open = signal<string | null>(null);
  protected readonly note = signal('');
  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;

  protected readonly formatDate = formatDate;
  protected readonly kindLabel = kindLabel;

  constructor() {
    void this.action.run(async () => this.tasks.set(await this.api.myTasks()));
  }

  protected start(task: MyTask): void {
    this.note.set('');
    this.open.set(task.itemId);
  }

  protected setNote(event: Event): void {
    this.note.set((event.target as HTMLInputElement).value);
  }

  protected async complete(task: MyTask): Promise<void> {
    await this.action.run(async () => {
      await this.api.complete(task.itemId, this.note());
      this.open.set(null);
      this.tasks.set(await this.api.myTasks());
    }, `„${task.title}“ ist erledigt.`);
  }
}
