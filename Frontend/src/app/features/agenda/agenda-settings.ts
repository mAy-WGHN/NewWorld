import { Component, inject } from '@angular/core';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { AgendaKind, KIND_META } from './agenda-models';
import { AgendaPreferences, AgendaService } from './agenda.service';

/**
 * "Meine Termine" in the settings: which kinds of dates and deadlines show on the start page and in the overview. Every person can switch every kind they have off; leaders can switch
 * off what concerns the team (vacation of the colleagues), too. It only hides: the choice is kept in this browser and decides nothing about who may see what.
 */
@Component({
  selector: 'app-agenda-settings',
  imports: [MatCheckboxModule],
  template: `
    <section class="max-w-2xl" aria-labelledby="agenda-title">
      <h2 id="agenda-title" class="m-0 mb-1 text-lg font-medium">Meine Termine und Fristen</h2>
      <p class="m-0 mb-3 text-sm text-on-surface-variant">Was soll auf der Startseite und unter „Meine Termine“ stehen? Gilt nur für diesen Browser.</p>

      <ul class="m-0 flex list-none flex-col gap-1 p-0" data-testid="agenda-kinds">
        @for (group of groups(); track group.title) {
          @if (group.kinds.length > 0) {
            <li class="mt-2 text-xs font-semibold uppercase tracking-widest text-on-surface-variant">{{ group.title }}</li>
            @for (kind of group.kinds; track kind) {
              <li>
                <mat-checkbox [checked]="!preferences.isHidden(kind)" [attr.data-kind]="kind" (change)="preferences.toggle(kind)">
                  <strong>{{ meta[kind].label }}</strong>
                  <small class="block text-on-surface-variant">{{ meta[kind].description }}</small>
                </mat-checkbox>
              </li>
            }
          }
        }
      </ul>
    </section>
  `,
})
export class AgendaSettings {
  private readonly agenda = inject(AgendaService);
  protected readonly preferences = inject(AgendaPreferences);
  protected readonly meta = KIND_META;

  /** The kinds of the person, own ones first and what concerns the team (leaders) apart. */
  protected groups(): { title: string; kinds: AgendaKind[] }[] {
    const kinds = this.agenda.kinds();
    return [
      { title: 'Für mich', kinds: kinds.filter((k) => !KIND_META[k].team) },
      { title: 'Für mein Team', kinds: kinds.filter((k) => KIND_META[k].team) },
    ];
  }
}
