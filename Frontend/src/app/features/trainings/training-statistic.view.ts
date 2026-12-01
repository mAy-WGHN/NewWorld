import { Component, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { saveBlob } from '../it-check/it-check.api';
import { Course, TrainingsApi } from './trainings.api';

/** The share of the assigned people who are done, in percent (0 when nobody is assigned). */
export function doneRate(done: number, assigned: number): number {
  return assigned === 0 ? 0 : Math.round((done / assigned) * 100);
}

/**
 * "Schulungen" in the statistics: for every training of the own roles (all for the administration) how many people were assigned, are done, open and overdue, with the
 * proof of a training as a file. The service decides which trainings appear (privilege <code>training:read-results</code>).
 */
@Component({
  selector: 'app-training-statistic',
  imports: [...PAGE_UI],
  template: `
    <h2 class="m-0 mb-1 text-xl font-medium">Schulungen</h2>
    <p class="m-0 mb-4 text-on-surface-variant">Wer hat die Schulungen erledigt? Je Schulung die Zahlen und der Nachweis als Datei.</p>

    <wghn-action-messages [state]="action" />

    @if (courses(); as list) {
      @if (list.length === 0) {
        <p class="m-0 text-on-surface-variant" data-testid="no-courses">Es gibt keine Schulungen für deine Rollen.</p>
      } @else {
        <div class="mb-5 grid gap-3 sm:grid-cols-2 lg:grid-cols-4" data-testid="summary">
          <wghn-stat-card label="Zugewiesen" [value]="totals().assigned" valueTestId="assigned" />
          <wghn-stat-card label="Erledigt" [value]="totals().done" tone="ok" valueTestId="done" />
          <wghn-stat-card label="Offen" [value]="totals().open" valueTestId="open" />
          <wghn-stat-card label="Überfällig" [value]="totals().overdue" tone="attention" valueTestId="overdue" />
        </div>
        <div class="overflow-x-auto rounded-2xl border border-outline-variant">
          <table class="w-full border-collapse text-sm" data-testid="training-table">
            <thead class="bg-surface-container text-left">
              <tr>
                <th class="px-3 py-2">Schulung</th>
                <th class="px-3 py-2">Verantwortliche Rolle</th>
                <th class="px-3 py-2 text-right">Zugewiesen</th>
                <th class="px-3 py-2 text-right">Erledigt</th>
                <th class="px-3 py-2 text-right">Offen</th>
                <th class="px-3 py-2 text-right">Überfällig</th>
                <th class="px-3 py-2 text-right">Erledigt in %</th>
                <th class="px-3 py-2"><span class="sr-only">Nachweis</span></th>
              </tr>
            </thead>
            <tbody>
              @for (c of list; track c.id) {
                <tr class="border-t border-outline-variant" [class.opacity-60]="!c.isActive" data-testid="training-row">
                  <td class="px-3 py-2 font-medium">{{ c.name }}@if (!c.isActive) { <small class="ml-1 font-normal text-on-surface-variant">(inaktiv)</small> }</td>
                  <td class="px-3 py-2">{{ c.ownerRole }}</td>
                  <td class="px-3 py-2 text-right" data-testid="row-assigned">{{ c.participants.assigned }}</td>
                  <td class="px-3 py-2 text-right" data-testid="row-done">{{ c.participants.done }}</td>
                  <td class="px-3 py-2 text-right">{{ c.participants.open }}</td>
                  <td class="px-3 py-2 text-right" [class.text-error]="c.participants.overdue > 0" [class.font-bold]="c.participants.overdue > 0">{{ c.participants.overdue }}</td>
                  <td class="px-3 py-2 text-right" data-testid="row-rate">{{ rate(c) }} %</td>
                  <td class="px-3 py-2 text-right">
                    <button mat-stroked-button type="button" data-action="proof" [disabled]="busy()" (click)="proof(c)">Nachweis (CSV)</button>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
    }
  `,
})
export class TrainingStatisticView {
  private readonly api = inject(TrainingsApi);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly courses = signal<Course[] | null>(null);
  protected readonly totals = computed(() => {
    const t = { assigned: 0, done: 0, open: 0, overdue: 0 };
    for (const c of this.courses() ?? []) {
      t.assigned += c.participants.assigned;
      t.done += c.participants.done;
      t.open += c.participants.open;
      t.overdue += c.participants.overdue;
    }
    return t;
  });

  constructor() {
    void this.action.run(async () => this.courses.set(await this.api.results()));
  }

  protected rate(course: Course): number {
    return doneRate(course.participants.done, course.participants.assigned);
  }

  protected async proof(course: Course): Promise<void> {
    await this.action.run(async () => saveBlob(await this.api.participantsCsv(course.id), `${course.name.replace(/[^\p{L}\p{N}]+/gu, '-')}-nachweis.csv`));
  }
}
