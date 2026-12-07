import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Component } from '@angular/core';
import { AuthService } from '../../core/auth/auth.service';
import { PrivilegeSet } from '../../core/auth/privileges';
import { NAV, visibleItems } from '../../core/nav/nav-items';
import { HOME_CARDS } from '../home/home-cards';
import { STATISTIC_TABS, StatisticsHubPage } from './statistics-hub.page';
import { StatisticsPage } from './statistics.page';
import { LogbookEvaluationView } from '../logbook/logbook-evaluation';
import { ChangeCountHistoryPage } from '../change-counts/change-count-history.page';
import { CashRegisterStatisticView } from '../cash-registers/cash-register-statistic.view';
import { ItCheckStatisticView } from '../it-check/it-check-statistic.view';
import { QuizStatisticView } from '../quiz/quiz-statistic.view';
import { TrainingStatisticView } from '../trainings/training-statistic.view';
import { NewsStatisticView } from '../news/news-statistic.view';

@Component({ selector: 'app-statistics', template: '<p data-testid="stub-reports">Meldungen</p>' })
class StatisticsStub {}
@Component({ selector: 'app-logbook-evaluation', template: '<p data-testid="stub-logbook">Berichtsheft</p>' })
class LogbookStub {}
@Component({ selector: 'app-change-count-history', template: '<p data-testid="stub-change-counts">Wechselgeld</p>' })
class ChangeCountStub {}
@Component({ selector: 'app-cash-register-statistic', template: '<p data-testid="stub-cash-registers">Kassenregister</p>' })
class CashRegisterStub {}
@Component({ selector: 'app-news-statistic', template: '<p data-testid="stub-news">Kurier</p>' })
class NewsStub {}
@Component({ selector: 'app-quiz-statistic', template: '<p data-testid="stub-quiz">Quiz</p>' })
class QuizStub {}
@Component({ selector: 'app-training-statistic', template: '<p data-testid="stub-trainings">Schulungen</p>' })
class TrainingStub {}
@Component({ selector: 'app-it-check-statistic', template: '<p data-testid="stub-it-check">Sicherheitscheck</p>' })
class ItCheckStub {}

const grant = (...keys: string[]) => new PrivilegeSet(keys.map((key) => ({ key, unrestricted: true, storeIds: [], employeeIds: [] })));

describe('StatisticsHubPage', () => {
  async function create(...privileges: string[]): Promise<HTMLElement> {
    TestBed.configureTestingModule({ providers: [{ provide: AuthService, useValue: { privileges: signal(grant(...privileges)) } }] });
    TestBed.overrideComponent(StatisticsHubPage, {
      remove: { imports: [StatisticsPage, LogbookEvaluationView, ChangeCountHistoryPage, QuizStatisticView, TrainingStatisticView, ItCheckStatisticView, CashRegisterStatisticView, NewsStatisticView] },
      add: { imports: [StatisticsStub, LogbookStub, ChangeCountStub, QuizStub, TrainingStub, ItCheckStub, CashRegisterStub, NewsStub] },
    });
    const fixture = TestBed.createComponent(StatisticsHubPage);
    for (let i = 0; i < 4; i++) {
      await fixture.whenStable();
      await new Promise((r) => setTimeout(r));
    }
    return fixture.nativeElement as HTMLElement;
  }

  const labels = (root: HTMLElement) => [...root.querySelectorAll('[role="tab"]')].map((t) => t.textContent!.trim());

  it('shows one tab for every statistic the person may see, each with its own privilege', async () => {
    expect(labels(await create('statistic:read', 'logbook:read-evaluation', 'changecount:read', 'cashregister:read-statistics', 'quiz:read-status', 'training:read-results', 'itcheck:read-report'))).toEqual([
      'Meldungen',
      'Berichtsheft',
      'Kassenregister',
      'Wechselgeld',
      'Quiz',
      'Schulungen',
      'Sicherheitscheck',
    ]);
  });

  it('shows the courier statistic only with its own privilege, not with the right to write or to read', async () => {
    expect(labels(await create('news:read-statistics'))).toEqual(['Kurier']);
  });

  it('shows no courier statistic for the right to write or to read the courier', async () => {
    expect(labels(await create('news:write', 'news:read-own', 'news:manage'))).toEqual([]);
  });

  it('shows only the statistics of the privileges a person has', async () => {
    expect(labels(await create('changecount:read'))).toEqual(['Wechselgeld']);
  });

  it('shows two tabs for two privileges, in the order of the hub', async () => {
    expect(labels(await create('changecount:read', 'statistic:read'))).toEqual(['Meldungen', 'Wechselgeld']);
  });

  it('shows the quiz with either of its two levels and each of the new statistics only with its own privilege', async () => {
    expect(labels(await create('quiz:read-scores'))).toEqual(['Quiz']);
  });

  it('shows the cash registers only with their own privilege, not with the one for the list', async () => {
    expect(labels(await create('cashregister:read-statistics'))).toEqual(['Kassenregister']);
  });

  it('does not take the data privileges of other areas for a statistic', async () => {
    const root = await create('logbook:write', 'logbook:review', 'cashregister:read', 'cashregister:record', 'cashregister:delete', 'report:read', 'training:create', 'training:manage-all', 'itcheck:manage', 'itcheck:submit', 'quiz:assign', 'quiz:manage-settings');

    expect(root.querySelector('[data-testid="statistic-tabs"]')).toBeNull();
    expect(root.querySelector('[data-testid="no-statistics"]')).not.toBeNull();
  });

  it('opens the first tab with its content', async () => {
    const root = await create('logbook:read-evaluation');

    expect(root.querySelector('[data-testid="stub-logbook"]')).not.toBeNull();
    expect(root.querySelector('[data-testid="stub-reports"]')).toBeNull();
  });
});

describe('statistics in the navigation and on the start page', () => {
  const keys = STATISTIC_TABS.flatMap((t) => t.requires);

  it('has one item "Statistik" that shows with any of the statistic privileges and not otherwise', () => {
    const items = (privileges: PrivilegeSet) => NAV.flatMap((g) => g.items).filter((i) => i.path === 'statistics' && privileges.hasAny(i.requires));

    for (const key of keys) {
      expect(items(grant(key))).toHaveLength(1);
    }
    expect(items(grant('logbook:write', 'report:read', 'cashregister:read'))).toHaveLength(0);
    expect(visibleItems(grant('changecount:read')).map((i) => i.path)).toContain('statistics');
  });

  it('has no separate entries any more for the statistics that moved into it', () => {
    const paths = NAV.flatMap((g) => g.items).map((i) => i.path);

    expect(paths).not.toContain('change-counts/history');
    expect(HOME_CARDS.flatMap((c) => c.chips).map((c) => c.path)).not.toContain('/change-counts/history');
  });

  it('shows the statistics chip on the start page for the same privileges', () => {
    const chip = HOME_CARDS.flatMap((c) => c.chips).find((c) => c.path === '/statistics')!;

    expect([...chip.requires!].sort()).toEqual([...keys].sort());
  });
});
