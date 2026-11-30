import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { todayIso } from '../../core/dates';
import { NotificationsService } from '../../core/notifications.service';
import { ProfileService } from '../../core/profile.service';
import { Absence } from '../absences/absence-models';
import { AbsencesApi } from '../absences/absences.api';
import { HOME_CARDS } from './home-cards';
import { buildTasks, nextAppointments, officeHourAppointments, upcomingAppointments } from './home-logic';
import { FaqContentView } from '../faq/faq-content-view';
import { ItCheckApi, MyItCheck } from '../it-check/it-check.api';
import { docToText } from '../faq/faq-models';
import { NewsApi, NewsPost, NewsScope, NewsUnreadService, formatDay, scopeLabel } from '../news/news.api';
import { OfficeHoursApi, Upcoming } from '../office-hours/office-hours.api';
import { HiddenAreas } from '../../core/nav/hidden-areas.service';
import { ChecklistApi } from '../checklists/checklist.api';
import { QuizApi } from '../quiz/quiz.api';
import { HomeApi } from './home.api';

/** Background of a tile by its tone: Material's card colour is set through its own variable. */
const TONE: Record<string, string> = {
  blue: '[--mat-card-elevated-container-color:var(--app-tile-blue-bg)]',
  green: '[--mat-card-elevated-container-color:var(--app-tile-green-bg)]',
  purple: '[--mat-card-elevated-container-color:var(--app-tile-purple-bg)]',
  orange: '[--mat-card-elevated-container-color:var(--app-tile-orange-bg)]',
};

/** The start page: greeting, the four areas, what needs attention, next appointments. Nothing here is invented: no data, no tile. */
@Component({
  selector: 'app-home',
  imports: [RouterLink, MatButtonModule, MatCardModule, MatIconModule, FaqContentView],
  templateUrl: './home.page.html',
})
export class HomePage {
  private readonly auth = inject(AuthService);
  private readonly absencesApi = inject(AbsencesApi);
  private readonly homeApi = inject(HomeApi);
  private readonly notifications = inject(NotificationsService);

  protected readonly firstName = inject(ProfileService).firstName;

  private readonly absences = signal<Absence[]>([]);
  private readonly officeHours = signal<Upcoming[]>([]);
  private readonly officeHoursApi = inject(OfficeHoursApi);
  private readonly newsApi = inject(NewsApi);
  private readonly itCheckApi = inject(ItCheckApi);
  private readonly itCheck = signal<MyItCheck | null>(null);
  private readonly newsUnread = inject(NewsUnreadService);
  /** The running posts of the courier (today, this week, this month); null until loaded. */
  private readonly newsPosts = signal<NewsPost[] | null>(null);
  protected readonly hasNews = computed(() => this.auth.privileges().has('news:read-own'));
  /** What the person sees first: important posts that are still unread, then the other important ones, then unread and read ordinary posts. */
  protected readonly news = computed(() => {
    const rank = (p: NewsPost): number => (p.important ? (p.read ? 1 : 0) : p.read ? 3 : 2);
    return this.newsPosts() === null ? null : [...this.newsPosts()!].sort((a, b) => rank(a) - rank(b) || (b.publishedAt ?? '').localeCompare(a.publishedAt ?? ''));
  });
  protected readonly newsBusy = signal<string | null>(null);

  /** Important posts go above the tiles, in full; ordinary ones into their own segments at the side (day, week, month). */
  protected readonly importantNews = computed(() => (this.news() ?? []).filter((p) => p.important));
  protected readonly segments = computed(() =>
    (['day', 'week', 'month'] as NewsScope[])
      .map((scope) => ({ scope, label: scopeLabel(scope), posts: (this.news() ?? []).filter((p) => !p.important && p.scope === scope) }))
      .filter((segment) => segment.posts.length > 0),
  );
  private readonly pendingApprovals = signal<number | null>(null);
  private readonly quiz = signal<{ open: number; overdue: number } | null>(null);
  private readonly quizApi = inject(QuizApi);
  private readonly checklistApi = inject(ChecklistApi);
  private readonly openTasks = signal<number | null>(null);
  private readonly hiddenAreas = inject(HiddenAreas);

  protected readonly tone = TONE;

  protected readonly cards = computed(() => {
    const privileges = this.auth.privileges();
    const hidden = this.hiddenAreas.hidden();
    return HOME_CARDS.map((card) => ({ ...card, chips: card.chips.filter((c) => privileges.hasAny(c.requires) && !hidden.has(c.path.replace(/^\//, ''))) })).filter((card) => !card.extra || card.chips.length > 0);
  });

  protected readonly tasks = computed(() =>
    buildTasks({
      pendingApprovals: this.pendingApprovals(),
      missingCertificates: this.absences().filter((a) => a.type === 'Sickness' && a.status === 'Reported' && a.certificateStatus === 'Missing').length,
      unread: this.notifications.unread(),
      openTasks: this.openTasks(),
      itCheck: this.itCheck() ? { status: this.itCheck()!.status, monthName: this.itCheck()!.monthName } : null,
      openQuiz: this.quiz()?.open ?? null,
      overdueQuiz: this.quiz()?.overdue ?? null,
    }),
  );

  /** Reminders (what is overdue or missing) go to the top with the important news; the other tasks stay in the list at the side. */
  protected readonly reminders = computed(() => this.tasks().filter((task) => task.tone === 'danger'));
  protected readonly otherTasks = computed(() => this.tasks().filter((task) => task.tone !== 'danger'));
  /** True if there is anything for the top: an important post or a reminder. */
  protected readonly hasTop = computed(() => this.importantNews().length > 0 || this.reminders().length > 0);

  /** Grid rows from 1280 px on: with the important block under the greeting the tiles are in row 3, without it in row 2 (no empty row, no extra gap). */
  protected readonly tilesRow = computed(() => (this.hasTop() ? 'xl:row-start-3' : 'xl:row-start-2'));
  protected readonly asideRows = computed(() => (this.hasTop() ? 'xl:row-span-3' : 'xl:row-span-2'));

  protected readonly appointments = computed(() => nextAppointments(upcomingAppointments(this.absences(), todayIso()), officeHourAppointments(this.officeHours(), new Date())));

  /** A short text of an ordinary post (the important ones are shown in full). */
  protected excerpt(post: NewsPost): string {
    const text = docToText(post.content).replace(/\s+/g, ' ').trim();
    return text.length > 180 ? text.slice(0, 177).trimEnd() + '…' : text;
  }

  protected newsDate(post: NewsPost): string {
    return formatDay(post.publishedAt ? todayIso(new Date(post.publishedAt)) : post.periodStart);
  }

  /** "Verstanden": the person has read an important post; it stays in the feed, but without the signal. */
  protected async acknowledge(post: NewsPost): Promise<void> {
    this.newsBusy.set(post.id);
    try {
      await this.newsApi.markRead([post.id]);
      this.newsPosts.update((list) => list?.map((p) => (p.id === post.id ? { ...p, read: true } : p)) ?? null);
      await this.newsUnread.refresh();
    } catch {
      // stays unread; the person can try again
    } finally {
      this.newsBusy.set(null);
    }
  }

  constructor() {
    const privileges = this.auth.privileges();
    if (privileges.has('absence:read-own')) {
      void this.absencesApi.list().then((list) => this.absences.set(list), () => undefined);
    }
    // Confirmed office hours: the ones asked for and the ones confirmed (needs no right: it only lists the own).
    if (privileges.has('itcheck:submit')) {
      void this.itCheckApi.mine().then((info) => this.itCheck.set(info), () => undefined);
    }
    if (privileges.has('news:read-own')) {
      const today = todayIso();
      void Promise.all([this.newsApi.period('day', today), this.newsApi.period('week', today), this.newsApi.period('month', today)]).then(
        ([day, week, month]) => this.newsPosts.set([...day.posts, ...week.posts, ...month.posts]),
        () => undefined,
      );
    }
    void this.officeHoursApi.upcoming().then((list) => this.officeHours.set(list), () => undefined);
    void this.checklistApi.myTasks().then((list) => this.openTasks.set(list.length), () => undefined);
    if (privileges.has('quiz:take-own')) {
      void this.quizApi.mine().then(
        (items) => this.quiz.set({ open: items.filter((a) => a.state === 'open').length, overdue: items.filter((a) => a.state === 'open' && a.overdue).length }),
        () => undefined,
      );
    }
    if (privileges.has('absence:approve')) {
      void this.homeApi.pendingApprovals().then((count) => this.pendingApprovals.set(count), () => undefined);
    }
  }
}
