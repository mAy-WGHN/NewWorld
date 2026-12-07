import { Component, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { NewsAcknowledgements, NewsApi, NewsStatisticItem, formatDay, periodLabel, scopeLabel } from './news.api';

/**
 * "Kurier" in the statistics: the released important posts with "X von Y haben bestätigt". Who is behind the numbers is loaded on demand per post ("Wer fehlt noch?"),
 * with the open people first and a filter for the confirmed ones. The service decides what is shown (privilege <code>news:read-statistics</code>).
 */
@Component({
  selector: 'app-news-statistic',
  imports: [...PAGE_UI],
  template: `
    <wghn-action-messages [state]="action" />

    @if (items(); as list) {
      <section data-testid="news-statistic">
        <h2 class="m-0 mb-1 text-xl font-medium">Kurier: wichtige Beiträge</h2>
        <p class="m-0 mb-4 text-on-surface-variant">Wer hat „Verstanden“ gedrückt und wer noch nicht? Erwartet wird, wer nicht ausgeschieden ist, außer der Person, die den Beitrag freigegeben hat.</p>

        @if (list.length === 0) {
          <p class="m-0 text-on-surface-variant" data-testid="no-posts">Es gibt noch keine freigegebenen wichtigen Beiträge.</p>
        }
        <div class="flex flex-col gap-2.5">
          @for (p of list; track p.id) {
            <article class="rounded-2xl border border-outline-variant bg-surface-container-low px-4 py-3" data-testid="statistic-post" [attr.data-id]="p.id">
              <div class="flex flex-wrap items-start justify-between gap-3">
                <div class="min-w-0">
                  <strong>{{ p.title }}</strong>
                  <small class="block text-on-surface-variant">
                    {{ scopeLabel(p.scope) }} · {{ periodOf(p) }}{{ p.publishedAt ? ' · freigegeben ' + day(p.publishedAt) : '' }}{{ p.authorName ? ' · von ' + p.authorName : '' }}
                  </small>
                  <p class="m-0 mt-1 font-medium" data-testid="post-summary" [class.text-error]="p.acknowledged < p.total">{{ p.acknowledged }} von {{ p.total }} haben bestätigt</p>
                </div>
                <div class="flex flex-wrap gap-2">
                  <button mat-flat-button type="button" data-action="missing" [disabled]="busy()" [attr.aria-pressed]="open()?.postId === p.id" (click)="toggle(p, 'open')">
                    Wer fehlt noch? ({{ p.total - p.acknowledged }})
                  </button>
                  <button mat-stroked-button type="button" data-action="all" [disabled]="busy()" (click)="toggle(p, 'all')">Alle anzeigen</button>
                </div>
              </div>

              @if (open(); as r) {
                @if (r.postId === p.id) {
                  <section class="mt-3 rounded-xl border border-outline-variant bg-surface px-4 py-3" data-testid="detail">
                    <div class="mb-2 flex flex-wrap gap-2">
                      <button mat-stroked-button type="button" data-filter="open" [attr.aria-pressed]="filter() === 'open'" (click)="filter.set('open')">Noch offen ({{ r.total - r.acknowledged }})</button>
                      <button mat-stroked-button type="button" data-filter="done" [attr.aria-pressed]="filter() === 'done'" (click)="filter.set('done')">Bestätigt ({{ r.acknowledged }})</button>
                      <button mat-stroked-button type="button" data-filter="all" [attr.aria-pressed]="filter() === 'all'" (click)="filter.set('all')">Alle ({{ r.total }})</button>
                    </div>
                    @if (rows().length === 0) {
                      <p class="m-0 text-sm text-on-surface-variant" data-testid="detail-empty">Niemand in dieser Auswahl.</p>
                    } @else {
                      <div class="max-h-96 overflow-auto">
                        <table class="w-full border-collapse text-sm" data-testid="detail-table">
                          <thead class="text-left">
                            <tr>
                              <th class="px-2 py-1">Name</th>
                              <th class="px-2 py-1">Personalnr.</th>
                              <th class="px-2 py-1">Filiale</th>
                              <th class="px-2 py-1">Stand</th>
                            </tr>
                          </thead>
                          <tbody>
                            @for (person of rows(); track person.employeeId) {
                              <tr class="border-t border-outline-variant" data-testid="detail-row" [attr.data-acknowledged]="person.acknowledgedAt !== null">
                                <td class="px-2 py-1">{{ person.name }}</td>
                                <td class="px-2 py-1">{{ person.personnelNumber }}</td>
                                <td class="px-2 py-1">{{ person.store ?? '–' }}</td>
                                <td class="px-2 py-1">
                                  @if (person.acknowledgedAt) {
                                    Verstanden am {{ moment(person.acknowledgedAt) }}
                                  } @else if (person.readAt) {
                                    <span class="text-error">nur gesehen ({{ moment(person.readAt) }}), nicht bestätigt</span>
                                  } @else {
                                    <span class="text-error">noch nicht gesehen</span>
                                  }
                                </td>
                              </tr>
                            }
                          </tbody>
                        </table>
                      </div>
                    }
                  </section>
                }
              }
            </article>
          }
        </div>
      </section>
    }
  `,
})
export class NewsStatisticView {
  private readonly api = inject(NewsApi);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly items = signal<NewsStatisticItem[] | null>(null);
  /** The detail that is open (one post at a time) and which part of it is shown. */
  protected readonly open = signal<NewsAcknowledgements | null>(null);
  protected readonly filter = signal<'open' | 'done' | 'all'>('open');
  protected readonly rows = computed(() => {
    const f = this.filter();
    return (this.open()?.people ?? []).filter((p) => f === 'all' || (f === 'done') === (p.acknowledgedAt !== null));
  });

  protected readonly scopeLabel = scopeLabel;
  protected readonly periodOf = (p: NewsStatisticItem): string => periodLabel(p.scope, p.periodStart, p.periodEnd);
  protected readonly day = (iso: string): string => formatDay(iso.slice(0, 10));
  protected readonly moment = (iso: string): string => {
    const d = new Date(iso);
    return Number.isNaN(d.getTime()) ? iso : d.toLocaleString('de-DE', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' });
  };

  constructor() {
    void this.action.run(async () => this.items.set(await this.api.statistics()));
  }

  /** Loads who is behind the numbers (only now, not with the list) and shows the part asked for; the same button again closes it. */
  protected async toggle(post: NewsStatisticItem, filter: 'open' | 'all'): Promise<void> {
    if (this.open()?.postId === post.id && this.filter() === filter) {
      this.open.set(null);
      return;
    }
    if (this.open()?.postId !== post.id) {
      const done = await this.action.run(async () => this.open.set(await this.api.acknowledgements(post.id)));
      if (!done) {
        return;
      }
    }
    this.filter.set(filter);
  }
}
