import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { todayIso } from '../../core/dates';
import { PAGE_UI } from '../../shared/wghn/material';
import { MonthGrid } from '../office-hours/month-grid';
import { formatDate } from '../absences/absence-models';
import { AGENDA_KINDS, AgendaEntry, KIND_META, buildIcs, isRunning, monthMarks, tileOf } from './agenda-models';
import { AgendaPreferences, AgendaService } from './agenda.service';

/**
 * "Meine Termine" (Mein Bereich): all dates and deadlines that concern the person as a list by time and as a month view, with a calendar file for all of it. A day of the
 * month view can be picked to see what is on it. What is shown follows the choice in the settings (kinds can be switched off, leaders can switch off the team).
 */
@Component({
  selector: 'app-appointments',
  imports: [...PAGE_UI, RouterLink, MonthGrid],
  template: `
    <p class="m-0 mb-1 text-xs font-semibold uppercase tracking-widest text-on-surface-variant">Mein Bereich</p>
    <wghn-page-head title="Meine Termine">
      <button mat-stroked-button type="button" data-testid="download-ics" [disabled]="entries().length === 0" (click)="download()">Als Kalenderdatei (.ics)</button>
    </wghn-page-head>
    <p class="m-0 mb-4 text-on-surface-variant">Urlaub, Sprechstunden und Fristen an einem Ort. Der Rest steht in den jeweiligen Bereichen.</p>

    @if (hiddenLabels().length > 0) {
      <p class="m-0 mb-4 rounded-xl bg-surface-container px-3 py-2 text-sm" data-testid="hidden-note">
        Ausgeblendet: {{ hiddenLabels().join(', ') }}. <a routerLink="/settings">In den Einstellungen ändern</a>
      </p>
    }

    <div class="grid gap-6 lg:grid-cols-[minmax(0,1fr)_minmax(0,1.2fr)]">
      <section aria-labelledby="list-title">
        <h2 id="list-title" class="m-0 mb-2 text-lg font-medium">{{ picked() ? 'Am ' + formatDate(picked()!) : 'Als Liste' }}</h2>
        @if (picked()) {
          <button mat-button type="button" class="mb-2" data-action="clear-day" (click)="picked.set(null)">Alle anzeigen</button>
        }
        @for (group of shownGroups(); track group.key) {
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
                    <span class="text-on-surface-variant">{{ a.detail }}</span>
                    @if (a.note) {
                      <small class="text-on-surface-variant">{{ a.note }}</small>
                    }
                  </div>
                </a>
              </li>
            }
          </ul>
        } @empty {
          <p class="m-0 text-on-surface-variant" data-testid="empty">{{ picked() ? 'An diesem Tag steht nichts an.' : 'Keine anstehenden Termine und Fristen.' }}</p>
        }
      </section>

      <section aria-labelledby="month-title">
        <h2 id="month-title" class="m-0 mb-2 text-lg font-medium">Im Monat</h2>
        <app-month-grid [month]="month()" [marks]="marks()" [selected]="picked()" [today]="today" (pick)="picked.set($event)" (monthChange)="month.set($event)" />
        <p class="m-0 mt-2 text-xs text-on-surface-variant">Fristen sind rot hinterlegt, Termine und Urlaub grau.</p>
      </section>
    </div>
  `,
})
export class AppointmentsPage {
  private readonly agenda = inject(AgendaService);
  private readonly preferences = inject(AgendaPreferences);

  protected readonly meta = KIND_META;
  protected readonly today = todayIso();
  protected readonly month = signal(this.today.slice(0, 8) + '01');
  protected readonly picked = signal<string | null>(null);
  protected readonly formatDate = formatDate;

  protected readonly entries = this.agenda.entries;
  protected readonly marks = computed(() => monthMarks(this.entries()));
  protected readonly hiddenLabels = computed(() => AGENDA_KINDS.filter((k) => this.preferences.isHidden(k) && this.agenda.kinds().includes(k)).map((k) => KIND_META[k].label));

  /** The list: everything by time, or what is on the picked day (also what runs over it). */
  protected readonly shownGroups = computed(() => {
    const day = this.picked();
    if (!day) {
      return this.agenda.groups();
    }
    const onDay = this.entries().filter((e) => e.date <= day && (e.endDate ?? e.date) >= day);
    const sorted = [...onDay].sort((a, b) => (a.time ?? '').localeCompare(b.time ?? '') || a.id.localeCompare(b.id));
    return sorted.length === 0 ? [] : [{ key: 'today' as const, label: 'An diesem Tag', entries: sorted }];
  });

  constructor() {
    void this.agenda.load();
  }

  protected tile(entry: AgendaEntry): { month: string; day: number } {
    return tileOf(isRunning(entry, this.today) ? this.today : entry.date);
  }

  protected tileClass(entry: AgendaEntry): string {
    return { blue: 'bg-tile-blue', orange: 'bg-tile-orange', purple: 'bg-tile-purple', green: 'bg-tile-green' }[KIND_META[entry.kind].tone];
  }

  protected download(): void {
    const blob = new Blob([buildIcs(this.entries(), new Date())], { type: 'text/calendar;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = 'meine-termine.ics';
    link.click();
    URL.revokeObjectURL(url);
  }
}

