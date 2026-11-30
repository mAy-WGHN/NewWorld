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
import { NewsApi, NewsPost } from '../news/news.api';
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
  imports: [RouterLink, MatButtonModule, MatCardModule, MatIconModule],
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
  /** The posts of today and of this week from the courier: important first, at most four. */
  protected readonly news = signal<NewsPost[] | null>(null);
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
      openQuiz: this.quiz()?.open ?? null,
      overdueQuiz: this.quiz()?.overdue ?? null,
    }),
  );

  protected readonly appointments = computed(() => nextAppointments(upcomingAppointments(this.absences(), todayIso()), officeHourAppointments(this.officeHours(), new Date())));

  constructor() {
    const privileges = this.auth.privileges();
    if (privileges.has('absence:read-own')) {
      void this.absencesApi.list().then((list) => this.absences.set(list), () => undefined);
    }
    // Confirmed office hours: the ones asked for and the ones confirmed (needs no right: it only lists the own).
    if (privileges.has('news:read-own')) {
      const today = todayIso();
      void Promise.all([this.newsApi.period('day', today), this.newsApi.period('week', today)]).then(
        ([day, week]) => this.news.set([...day.posts, ...week.posts].sort((a, b) => Number(b.important) - Number(a.important) || Number(a.read) - Number(b.read)).slice(0, 4)),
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
