import { Component, computed, inject, signal } from '@angular/core';
import { AuthService } from '../../core/auth/auth.service';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { QuizApi } from './quiz.api';
import { QuizPerson, QuizPersonStatus } from './quiz-models';

export const QUIZ_STATUS_LABELS: Record<QuizPersonStatus, string> = { none: 'Nicht zugewiesen', open: 'Offen', overdue: 'Überfällig', done: 'Erledigt' };

/** The share of correct answers of the people with points, in percent; `null` when nobody has points. */
export function averageCorrect(people: QuizPerson[]): number | null {
  const scored = people.filter((p) => p.score && p.score.asked > 0);
  if (scored.length === 0) {
    return null;
  }
  const correct = scored.reduce((sum, p) => sum + p.score!.correct, 0);
  const asked = scored.reduce((sum, p) => sum + p.score!.asked, 0);
  return Math.round((correct / asked) * 100);
}

/**
 * "Quiz" in the statistics: how many people are done, open or overdue and, for those who may see points, the share of correct answers, with the list of people in reach.
 * Without any action (assigning stays with the administration of the quiz). The service decides who appears and whether points are included
 * (privileges <code>quiz:read-status</code> and <code>quiz:read-scores</code>).
 */
@Component({
  selector: 'app-quiz-statistic',
  imports: [...PAGE_UI],
  template: `
    <h2 class="m-0 mb-1 text-xl font-medium">Quiz</h2>
    <p class="m-0 mb-4 text-on-surface-variant">{{ canScores() ? 'Stand und Punkte der Personen in deiner Reichweite.' : 'Nur der Stand (offen, überfällig, erledigt), keine Punkte.' }}</p>

    <wghn-action-messages [state]="action" />

    @if (people(); as all) {
      <div class="mb-5 grid gap-3 sm:grid-cols-2 lg:grid-cols-5" data-testid="summary">
        <wghn-stat-card label="Personen" [value]="all.length" valueTestId="total" />
        <wghn-stat-card label="Erledigt" [value]="count('done')" tone="ok" valueTestId="done" />
        <wghn-stat-card label="Offen" [value]="count('open')" valueTestId="open" />
        <wghn-stat-card label="Überfällig" [value]="count('overdue')" tone="attention" valueTestId="overdue" />
        @if (average() !== null) {
          <wghn-stat-card label="Richtig im Durchschnitt" [value]="average()! + ' %'" valueTestId="average" />
        }
      </div>

      <div class="mb-4 flex flex-wrap items-end gap-3">
        <mat-form-field class="min-w-48">
          <mat-label>Stand</mat-label>
          <select matNativeControl data-testid="filter-status" [value]="status()" (change)="setStatus($event)">
            <option value="">Alle</option>
            @for (s of statuses; track s) {
              <option [value]="s">{{ labels[s] }}</option>
            }
          </select>
        </mat-form-field>
        <mat-form-field class="min-w-64">
          <mat-label>Person suchen</mat-label>
          <input matInput type="search" data-testid="filter-text" [value]="text()" (input)="setText($event)" />
        </mat-form-field>
      </div>

      @if (shown().length === 0) {
        <p class="m-0 text-on-surface-variant" data-testid="no-people">Keine Personen.</p>
      } @else {
        <div class="overflow-x-auto rounded-2xl border border-outline-variant">
          <table class="w-full border-collapse text-sm" data-testid="people-table">
            <thead class="bg-surface-container text-left">
              <tr>
                <th class="px-3 py-2">Name</th>
                <th class="px-3 py-2">Stand</th>
                <th class="px-3 py-2">Fällig</th>
                <th class="px-3 py-2">Zuletzt erledigt</th>
                @if (canScores()) {
                  <th class="px-3 py-2">Punkte</th>
                }
              </tr>
            </thead>
            <tbody>
              @for (p of shown(); track p.employeeId) {
                <tr class="border-t border-outline-variant" data-testid="person-row">
                  <td class="px-3 py-2">{{ p.name }}</td>
                  <td class="px-3 py-2" data-testid="person-status">{{ labels[p.status] }}</td>
                  <td class="px-3 py-2">{{ day(p.dueOn) }}</td>
                  <td class="px-3 py-2">{{ day(p.lastCompletedAt) }}</td>
                  @if (canScores()) {
                    <td class="px-3 py-2" data-testid="person-score">{{ p.score ? p.score.correct + '/' + p.score.asked : '' }}</td>
                  }
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
    }
  `,
})
export class QuizStatisticView {
  private readonly api = inject(QuizApi);
  private readonly auth = inject(AuthService);

  protected readonly action = new ActionState();
  protected readonly people = signal<QuizPerson[] | null>(null);
  protected readonly status = signal<'' | QuizPersonStatus>('');
  protected readonly text = signal('');
  protected readonly statuses: QuizPersonStatus[] = ['overdue', 'open', 'done', 'none'];
  protected readonly labels = QUIZ_STATUS_LABELS;
  protected readonly canScores = computed(() => this.auth.privileges().has('quiz:read-scores'));
  protected readonly average = computed(() => (this.canScores() ? averageCorrect(this.people() ?? []) : null));
  protected readonly shown = computed(() => {
    const text = this.text().trim().toLocaleLowerCase('de-DE');
    return (this.people() ?? []).filter((p) => (!this.status() || p.status === this.status()) && (!text || p.name.toLocaleLowerCase('de-DE').includes(text)));
  });

  constructor() {
    void this.action.run(async () => this.people.set(await this.api.people()));
  }

  protected count(status: QuizPersonStatus): number {
    return (this.people() ?? []).filter((p) => p.status === status).length;
  }

  protected day(iso: string | null): string {
    const m = iso ? /^(\d{4})-(\d{2})-(\d{2})/.exec(iso) : null;
    return m ? `${m[3]}.${m[2]}.${m[1]}` : '';
  }

  protected setStatus(event: Event): void {
    this.status.set((event.target as HTMLSelectElement).value as '' | QuizPersonStatus);
  }

  protected setText(event: Event): void {
    this.text.set((event.target as HTMLInputElement).value);
  }
}
