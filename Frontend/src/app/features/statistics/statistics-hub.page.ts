import { Component, computed, inject } from '@angular/core';
import { MatTabsModule } from '@angular/material/tabs';
import { AuthService } from '../../core/auth/auth.service';
import { PAGE_UI } from '../../shared/wghn/material';
import { StoreCheckStatisticView } from '../store-check/store-check-statistic.view';
import { ClosingStatisticView } from '../closing/closing-statistic.view';
import { ChangeCountHistoryPage } from '../change-counts/change-count-history.page';
import { LotteryStockHistoryPage } from '../lottery-stocks/lottery-stock-history.page';
import { MoneyCountHistoryPage } from '../money-counts/money-count-history.page';
import { LogbookEvaluationView } from '../logbook/logbook-evaluation';
import { CashRegisterStatisticView } from '../cash-registers/cash-register-statistic.view';
import { ExpenseStatisticView } from '../expenses/expense-statistic.view';
import { ItCheckStatisticView } from '../it-check/it-check-statistic.view';
import { NewsStatisticView } from '../news/news-statistic.view';
import { QuizStatisticView } from '../quiz/quiz-statistic.view';
import { TrainingStatisticView } from '../trainings/training-statistic.view';
import { StatisticsPage } from './statistics.page';

/** One statistic of the hub and the privilege that shows it (and that the service checks for its data). */
export interface StatisticTab {
  id: string;
  label: string;
  /** At least one of these privileges shows the tab (most have exactly one, the quiz has two levels). */
  requires: string[];
}

/** All statistics of the portal in one place; every one has its own privilege, so roles decide which of them a person sees. */
export const STATISTIC_TABS: StatisticTab[] = [
  { id: 'reports', label: 'Meldungen', requires: ['statistic:read'] },
  { id: 'logbook', label: 'Berichtsheft', requires: ['logbook:read-evaluation'] },
  { id: 'cash-registers', label: 'Kassenregister', requires: ['cashregister:read-statistics'] },
  { id: 'closing', label: 'Ladenschluss', requires: ['closing:read-statistics'] },
  { id: 'store-check', label: 'Filialcheck', requires: ['storecheck:read-statistics'] },
  { id: 'change-counts', label: 'Wechselgeld', requires: ['changecount:read'] },
  { id: 'lottery-stocks', label: 'Losbestand', requires: ['lotterystock:read'] },
  { id: 'money-counts', label: 'Geldzählung', requires: ['moneycount:read'] },
  { id: 'quiz', label: 'Quiz', requires: ['quiz:read-status', 'quiz:read-scores'] },
  { id: 'trainings', label: 'Schulungen', requires: ['training:read-results'] },
  { id: 'it-check', label: 'Sicherheitscheck', requires: ['itcheck:read-report'] },
  { id: 'news', label: 'Kurier', requires: ['news:read-statistics'] },
  { id: 'expenses', label: 'Spesen', requires: ['expense:read-statistics'] },
];

/**
 * "Statistik": all evaluations of the portal under one menu item, one sub-page (tab) per topic. A tab only shows with its own privilege, and each tab loads when it is
 * opened. The screen only guides; the services decide again with the same privilege. The pages to administer things (settings, questions, entries) stay where they are.
 */
@Component({
  selector: 'app-statistics-hub',
  imports: [...PAGE_UI, MatTabsModule, StatisticsPage, LogbookEvaluationView, ChangeCountHistoryPage, LotteryStockHistoryPage, MoneyCountHistoryPage, QuizStatisticView, TrainingStatisticView, ItCheckStatisticView, CashRegisterStatisticView, NewsStatisticView, ClosingStatisticView, ExpenseStatisticView, StoreCheckStatisticView],
  template: `
    <p class="m-0 mb-1 text-xs font-semibold uppercase tracking-widest text-on-surface-variant">Filialbetrieb</p>
    <wghn-page-head title="Statistik" />
    @if (tabs().length === 0) {
      <p class="m-0 text-on-surface-variant" data-testid="no-statistics">Für dich ist keine Statistik freigegeben.</p>
    } @else {
      <mat-tab-group animationDuration="0ms" [mat-stretch-tabs]="false" data-testid="statistic-tabs">
        @for (tab of tabs(); track tab.id) {
          <mat-tab [label]="tab.label">
            <ng-template matTabContent>
              <div class="pt-4" [attr.data-testid]="'statistic-' + tab.id">
                @switch (tab.id) {
                  @case ('reports') {
                    <app-statistics />
                  }
                  @case ('logbook') {
                    <app-logbook-evaluation />
                  }
                  @case ('closing') {
                    <app-closing-statistic />
                  }
                  @case ('store-check') {
                    <app-store-check-statistic />
                  }
                  @case ('change-counts') {
                    <app-change-count-history />
                  }
                  @case ('lottery-stocks') {
                    <app-lottery-stock-history />
                  }
                  @case ('money-counts') {
                    <app-money-count-history />
                  }
                  @case ('cash-registers') {
                    <app-cash-register-statistic />
                  }
                  @case ('quiz') {
                    <app-quiz-statistic />
                  }
                  @case ('trainings') {
                    <app-training-statistic />
                  }
                  @case ('news') {
                    <app-news-statistic />
                  }
                  @case ('expenses') {
                    <app-expense-statistic />
                  }
                  @case ('it-check') {
                    <app-it-check-statistic />
                  }
                }
              </div>
            </ng-template>
          </mat-tab>
        }
      </mat-tab-group>
    }
  `,
})
export class StatisticsHubPage {
  private readonly auth = inject(AuthService);

  protected readonly tabs = computed(() => STATISTIC_TABS.filter((t) => this.auth.privileges().hasAny(t.requires)));
}
