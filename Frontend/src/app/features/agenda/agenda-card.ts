import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PAGE_UI } from '../../shared/wghn/material';
import { AGENDA_KINDS, AgendaEntry, KIND_META, isRunning, limitGroups, tileOf } from './agenda-models';
import { AgendaService } from './agenda.service';
import { todayIso } from '../../core/dates';

/** How many entries the card on the start page shows; the overview page shows all. */
export const CARD_LIMIT = 6;

/**
 * "Meine Termine und Fristen" on the start page: what is next, grouped by time (today, this week, later); every entry leads into its area and has the colour and the symbol
 * of its kind. The overview page ("Meine Termine") has all of it with a month view.
 */
@Component({
  selector: 'app-agenda-card',
  imports: [...PAGE_UI, RouterLink],
  template: `
    <mat-card appearance="outlined" data-testid="agenda-card">
      <mat-card-content class="!p-5">
        <div class="flex items-center justify-between gap-3">
          <h2 class="m-0 text-lg font-medium">Meine Termine und Fristen</h2>
          <a class="inline-flex shrink-0 items-center text-sm whitespace-nowrap" routerLink="/appointments" data-testid="agenda-all">Alle anzeigen <mat-icon class="!size-4 !text-base">chevron_right</mat-icon></a>
        </div>
        @for (group of groups(); track group.key) {
          <h3 class="m-0 mt-3 text-xs font-semibold uppercase tracking-widest text-on-surface-variant" [attr.data-testid]="'group-' + group.key">{{ group.label }}</h3>
          <ul class="m-0 mt-1 flex list-none flex-col p-0">
            @for (a of group.entries; track a.id) {
              <li class="border-t border-outline-variant first:border-t-0" data-testid="appointment" [attr.data-kind]="a.kind">
                <a class="flex gap-3.5 py-3 text-on-surface no-underline" [routerLink]="a.link">
                  <span class="flex h-14 w-13 shrink-0 flex-col items-center justify-center rounded-xl" [class]="tileClass(a)">
                    <small class="text-[11px] font-bold">{{ tile(a).month }}</small>
                    <strong class="text-xl leading-none">{{ tile(a).day }}</strong>
                  </span>
                  <div class="flex min-w-0 flex-col text-sm">
                    <strong class="flex items-center gap-1.5 text-base"><mat-icon class="!size-4 !text-base" aria-hidden="true">{{ meta[a.kind].icon }}</mat-icon>{{ a.title }}</strong>
                    <span class="text-on-surface-variant">{{ a.detail }}@if (running(a)) { <span class="font-medium"> · läuft gerade</span> }</span>
                    @if (a.note) {
                      <small class="text-on-surface-variant">{{ a.note }}</small>
                    }
                  </div>
                </a>
              </li>
            }
          </ul>
        } @empty {
          <p class="mt-3 mb-0 text-sm text-on-surface-variant" data-testid="agenda-empty">Keine anstehenden Termine und Fristen.</p>
        }
      </mat-card-content>
    </mat-card>
  `,
})
export class AgendaCard {
  private readonly agenda = inject(AgendaService);

  protected readonly meta = KIND_META;
  protected readonly kinds = AGENDA_KINDS;
  private readonly today = todayIso();
  protected readonly groups = computed(() => limitGroups(this.agenda.groups(), CARD_LIMIT));

  constructor() {
    void this.agenda.load();
  }

  protected tile(entry: AgendaEntry): { month: string; day: number } {
    return tileOf(isRunning(entry, this.today) ? this.today : entry.date);
  }

  protected running(entry: AgendaEntry): boolean {
    return isRunning(entry, this.today);
  }

  /** The colour of the tile follows the area the entry belongs to (the cards of the start page use the same ones). */
  protected tileClass(entry: AgendaEntry): string {
    return { blue: 'bg-tile-blue', orange: 'bg-tile-orange', purple: 'bg-tile-purple', green: 'bg-tile-green' }[KIND_META[entry.kind].tone];
  }
}
