import { BreakpointObserver } from '@angular/cdk/layout';
import { Component, DestroyRef, computed, effect, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatBadgeModule } from '@angular/material/badge';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatListModule } from '@angular/material/list';
import { MatMenuModule } from '@angular/material/menu';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSidenavModule } from '@angular/material/sidenav';
import { MatSnackBar, MatSnackBarModule } from '@angular/material/snack-bar';
import { MatToolbarModule } from '@angular/material/toolbar';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter, map, startWith } from 'rxjs';
import { AuthService } from '../core/auth/auth.service';
import { grantsOfRole } from '../core/auth/privileges';
import { AdminAccessApi } from '../features/admin-access/admin-access.api';
import { Role } from '../features/admin-access/admin-access-models';
import { HiddenAreas } from '../core/nav/hidden-areas.service';
import { FavoritesService } from '../core/favorites.service';
import { GROUP_ICONS, NavGroup, areaIcon, visibleItems, visibleNav } from '../core/nav/nav-items';
import { HomeApi } from '../features/home/home.api';
import { ChecklistApi } from '../features/checklists/checklist.api';
import { NewsUnreadService } from '../features/news/news.api';
import { OpenTrainingsService } from '../features/trainings/trainings.api';
import { QuizApi } from '../features/quiz/quiz.api';
import { NavigationState, PageReloader } from '../core/navigation-state.service';
import { NotificationsService } from '../core/notifications.service';
import { notificationTarget } from '../features/notifications/notification-link';
import { NotificationItem } from '../features/notifications/notification-models';
import { ProfileService } from '../core/profile.service';
import { TimeClock } from '../features/time-clock/time-clock';
import { SearchBox } from './search-box';

/** How often the count is asked for; a new notification shows up in the snackbar within this time. */
const REFRESH_MS = 15_000;
/** How long the snackbar stays. */
const SNACKBAR_MS = 8_000;

const TOGGLED_KEY = 'nw.nav.groups';

function readToggled(): Record<string, boolean> {
  try {
    const value: unknown = JSON.parse(localStorage.getItem(TOGGLED_KEY) ?? '{}');
    return typeof value === 'object' && value !== null && !Array.isArray(value) ? (value as Record<string, boolean>) : {};
  } catch {
    return {};
  }
}

/** Below this width the side bar is a drawer that opens over the page. */
const SMALL_SCREEN = '(max-width: 1000px)';

/** The frame around every signed-in page: toolbar with search, bell and person; side bar with the areas; content. */
@Component({
  selector: 'app-shell',
  imports: [
    RouterOutlet,
    RouterLink,
    RouterLinkActive,
    MatBadgeModule,
    MatButtonModule,
    MatIconModule,
    MatListModule,
    MatMenuModule,
    MatProgressBarModule,
    MatSidenavModule,
    MatSnackBarModule,
    MatToolbarModule,
    SearchBox,
    TimeClock,
  ],
  templateUrl: './shell.html',
})
export class Shell {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly profile = inject(ProfileService);
  private readonly notifications = inject(NotificationsService);
  private readonly reloader = inject(PageReloader);
  private readonly snackBar = inject(MatSnackBar);
  protected readonly navigation = inject(NavigationState);
  private readonly accessApi = inject(AdminAccessApi);
  private readonly hiddenAreas = inject(HiddenAreas);

  /** The role whose view is previewed, or null. */
  protected readonly previewRole = this.auth.previewRole;
  /** The preview needs the real right to read roles and the catalogue (the preview itself changes nothing). */
  protected readonly canPreview = computed(() => this.auth.realPrivileges().has('access:role:read') && this.auth.realPrivileges().has('access:catalog:read'));
  protected readonly roles = signal<Role[]>([]);
  protected readonly previewError = signal<string | null>(null);
  private catalogKeys: string[] | null = null;

  /** Loads the roles when the menu opens, so the list is current. */
  protected async loadRoles(): Promise<void> {
    this.previewError.set(null);
    try {
      const [roles, catalog] = await Promise.all([this.accessApi.roles(), this.catalogKeys ? null : this.accessApi.catalog()]);
      this.roles.set([...roles].sort((a, b) => a.name.localeCompare(b.name, 'de')));
      this.catalogKeys ??= catalog?.map((c) => c.key) ?? [];
    } catch {
      this.previewError.set('Die Rollen konnten nicht geladen werden.');
    }
  }

  protected async previewAs(role: Role): Promise<void> {
    if (!this.catalogKeys) {
      await this.loadRoles();
    }
    if (this.catalogKeys) {
      this.auth.startPreview(role.name, grantsOfRole(role.privileges, this.catalogKeys));
      await this.router.navigateByUrl('/');
    }
  }

  protected endPreview(): void {
    this.auth.endPreview();
  }

  protected readonly small = toSignal(inject(BreakpointObserver).observe(SMALL_SCREEN).pipe(map((state) => state.matches)), { initialValue: false });
  protected readonly menuOpen = signal(false);
  protected readonly displayName = this.profile.displayName;
  protected readonly initials = this.profile.initials;
  protected readonly personnelNumber = this.profile.personnelNumber;
  protected readonly storeName = this.profile.storeName;
  protected readonly unread = this.notifications.unread;
  /** The number at the bell; big numbers are cut off. */
  protected readonly badge = computed(() => ((this.unread() ?? 0) > 99 ? '99+' : String(this.unread() ?? 0)));

  /** The clock stays in the toolbar on every page. Not in the role preview: stamping would go out under the person's own name. */
  protected readonly canStamp = computed(() => this.auth.privileges().has('time:stamp-own') && !this.previewRole());

  protected readonly canSeeNotifications = computed(() => this.auth.privileges().has('notification:read-own'));

  /** The areas of the person, grouped (the side bar lists them so that every one is one click away). */
  protected readonly areas = computed(() => visibleNav(this.auth.privileges(), this.hiddenAreas.hidden()));

  private readonly favorites = inject(FavoritesService);
  private readonly homeApi = inject(HomeApi);
  private readonly quizApi = inject(QuizApi);
  private readonly checklistApi = inject(ChecklistApi);
  private readonly newsUnread = inject(NewsUnreadService);
  private readonly openTrainings = inject(OpenTrainingsService);

  /** The areas the person pinned, above the groups. */
  protected readonly favoriteItems = computed(() => {
    const allowed = visibleItems(this.auth.privileges(), this.hiddenAreas.hidden());
    return this.favorites.paths().flatMap((path) => allowed.filter((i) => i.path === path));
  });

  private readonly url = toSignal(
    this.router.events.pipe(
      filter((e) => e instanceof NavigationEnd),
      map(() => this.router.url),
      startWith(this.router.url),
    ),
    { initialValue: this.router.url },
  );

  /** What the person closed or opened by hand; a group they did not touch is open when the page they are on belongs to it. */
  private readonly toggled = signal<Record<string, boolean>>(readToggled());

  /** Numbers at the areas that wait for something: decisions and a quiz (unread messages come from the bell). */
  private readonly pendingApprovals = signal(0);
  private readonly openQuiz = signal(0);
  private readonly openTasks = signal(0);

  private readonly activeGroup = computed(() => {
    const url = this.url();
    return this.areas().find((g) => g.items.some((i) => url === '/' + i.path || url.startsWith('/' + i.path + '/')))?.title ?? null;
  });

  protected readonly icon = areaIcon;
  protected readonly groupIcon = (title: string): string => GROUP_ICONS[title] ?? 'folder';

  protected isOpen(group: NavGroup): boolean {
    const explicit = this.toggled()[group.title];
    if (explicit !== undefined) {
      return explicit;
    }
    // untouched: the group of the page the person is on; on a page of no group (start page) the first group, so the bar is never all closed
    const active = this.activeGroup();
    return active ? active === group.title : this.areas()[0]?.title === group.title;
  }

  protected toggleGroup(group: NavGroup): void {
    const next = { ...this.toggled(), [group.title]: !this.isOpen(group) };
    this.toggled.set(next);
    try {
      localStorage.setItem(TOGGLED_KEY, JSON.stringify(next));
    } catch {
      // storage blocked: the choice lasts until the page is closed
    }
  }

  protected badgeOf(path: string): number {
    if (path === 'notifications') {
      return this.unread() ?? 0;
    }
    if (path === 'news') {
      return this.newsUnread.counts().total;
    }
    if (path === 'trainings') {
      return this.openTrainings.open();
    }
    return path === 'approvals' ? this.pendingApprovals() : path === 'quiz' ? this.openQuiz() : path === 'tasks' ? this.openTasks() : 0;
  }

  protected groupBadge(group: NavGroup): number {
    return group.items.reduce((sum, i) => sum + this.badgeOf(i.path), 0);
  }

  private refreshBadges(): void {
    const privileges = this.auth.privileges();
    if (privileges.hasAny(['absence:approve', 'absence:approve-final'])) {
      void this.homeApi.pendingApprovals().then((n) => this.pendingApprovals.set(n), () => undefined);
    }
    void this.checklistApi.myTasks().then((tasks) => this.openTasks.set(tasks.length), () => undefined);
    if (privileges.has('news:read-own')) {
      void this.newsUnread.refresh();
    }
    if (privileges.has('training:take-own')) {
      void this.openTrainings.refresh();
    }
    if (privileges.has('quiz:take-own')) {
      void this.quizApi.mine().then((items) => this.openQuiz.set(items.filter((a) => a.state === 'open').length), () => undefined);
    }
  }

  constructor() {
    effect(() => {
      const arrival = this.notifications.arrived();
      if (arrival) {
        this.announce(arrival.items);
      }
    });
    void this.profile.load();
    void this.hiddenAreas.load();
    void this.notifications.refresh();
    this.homeApi.forgetApprovals();
    this.refreshBadges();
    const timer = setInterval(() => {
      void this.notifications.refresh();
      this.refreshBadges();
    }, REFRESH_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  /** Highlights new notifications in a snackbar; one is shown with its title and text, several as a count. */
  private announce(items: readonly NotificationItem[]): void {
    const first = items[0];
    const message = items.length === 1 ? `${first.title}: ${first.body}` : `${items.length} neue Mitteilungen`;
    const ref = this.snackBar.open(message, 'Ansehen', { duration: SNACKBAR_MS, horizontalPosition: 'end', verticalPosition: 'bottom', panelClass: 'notification-snackbar' });
    ref.onAction().subscribe(() => void this.router.navigateByUrl(items.length === 1 ? notificationTarget(first, this.auth.privileges()) : '/notifications'));
  }

  protected toggleMenu(): void {
    this.menuOpen.update((open) => !open);
  }

  protected closeMenu(): void {
    this.menuOpen.set(false);
  }

  protected reload(): void {
    this.reloader.reloadNow();
  }

  protected async logout(): Promise<void> {
    await this.auth.logout();
    this.profile.clear();
    this.notifications.clear();
    await this.router.navigate(['/login']);
  }
}
