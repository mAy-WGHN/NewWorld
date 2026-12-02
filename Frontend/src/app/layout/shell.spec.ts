import { BreakpointObserver } from '@angular/cdk/layout';
import { OverlayContainer } from '@angular/cdk/overlay';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { AuthService } from '../core/auth/auth.service';
import { PrivilegeSet } from '../core/auth/privileges';
import { NavigationState, PageReloader } from '../core/navigation-state.service';
import { Arrival, NotificationsService } from '../core/notifications.service';
import { ProfileService } from '../core/profile.service';
import { AdminAccessApi } from '../features/admin-access/admin-access.api';
import { Shell } from './shell';

const grant = (...keys: string[]) => new PrivilegeSet(keys.map((key) => ({ key, unrestricted: true, storeIds: [], employeeIds: [] })));

describe('Shell', () => {
  let fixture: ComponentFixture<Shell>;
  let root: HTMLElement;
  const privileges = signal(grant('notification:read-own'));
  const displayName = signal<string | null>('Mehmet Demir');
  const initials = signal('MD');
  const personnelNumber = signal<string | null>('15302');
  const unread = signal<number | null>(3);
  const previewRole = signal<string | null>(null);
  let auth: { privileges: typeof privileges; realPrivileges: typeof privileges; previewRole: typeof previewRole; startPreview: ReturnType<typeof vi.fn>; endPreview: ReturnType<typeof vi.fn>; logout: ReturnType<typeof vi.fn> };
  let accessApi: { roles: ReturnType<typeof vi.fn>; catalog: ReturnType<typeof vi.fn> };
  let profile: { load: ReturnType<typeof vi.fn>; clear: ReturnType<typeof vi.fn>; displayName: typeof displayName; initials: typeof initials; personnelNumber: typeof personnelNumber; firstName: ReturnType<typeof signal<string | null>>; storeName: ReturnType<typeof signal<string | null>> };
  const arrived = signal<Arrival | null>(null);
  let notifications: { refresh: ReturnType<typeof vi.fn>; clear: ReturnType<typeof vi.fn>; unread: typeof unread; arrived: typeof arrived };
  let navigate: ReturnType<typeof vi.spyOn>;

  async function create(): Promise<void> {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), { provide: AuthService, useValue: auth }, { provide: AdminAccessApi, useValue: accessApi }, { provide: ProfileService, useValue: profile }, { provide: NotificationsService, useValue: notifications }],
    });
    navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    fixture = TestBed.createComponent(Shell);
    root = fixture.nativeElement as HTMLElement;
    await fixture.whenStable();
  }

  beforeEach(() => {
    localStorage.removeItem('nw.nav.groups');
    localStorage.removeItem('nw.favorites');
    privileges.set(grant('notification:read-own'));
    displayName.set('Mehmet Demir');
    initials.set('MD');
    personnelNumber.set('15302');
    unread.set(3);
    arrived.set(null);
    previewRole.set(null);
    auth = { privileges, realPrivileges: privileges, previewRole, startPreview: vi.fn(), endPreview: vi.fn(), logout: vi.fn().mockResolvedValue(undefined) };
    accessApi = {
      roles: vi.fn().mockResolvedValue([{ id: 'r2', name: 'Revisor', privileges: ['report:*'], builtIn: false }, { id: 'r1', name: 'HR', privileges: ['*'], builtIn: false }]),
      catalog: vi.fn().mockResolvedValue([{ key: 'report:read', owner: 'portal', scopable: true, description: '' }, { key: 'faq:read', owner: 'portal', scopable: false, description: '' }]),
    };
    profile = { load: vi.fn().mockResolvedValue(undefined), clear: vi.fn(), displayName, initials, personnelNumber, firstName: signal(null), storeName: signal<string | null>(null) };
    notifications = { refresh: vi.fn().mockResolvedValue(undefined), clear: vi.fn(), unread, arrived };
  });

  it('shows who is signed in', async () => {
    await create();

    expect(root.querySelector('.who')!.textContent).toContain('Mehmet Demir');
    expect(root.querySelector('.who')!.textContent).toContain('Personalnummer 15302');
    expect(root.querySelector('.avatar')!.textContent).toContain('MD');
  });

  it('shows the main store under the name when it is known, and nothing when it is not', async () => {
    profile.storeName.set('Augsburg Mitte (101)');
    await create();
    expect(root.querySelector('[data-testid="user-store"]')!.textContent).toContain('Augsburg Mitte (101)');

    profile.storeName.set(null);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(root.querySelector('[data-testid="user-store"]')).toBeNull();
  });

  it('shows the name always, on a phone too, but the personnel number only on wide screens', async () => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: auth }, { provide: AdminAccessApi, useValue: accessApi },
        { provide: ProfileService, useValue: profile },
        { provide: NotificationsService, useValue: notifications },
        { provide: BreakpointObserver, useValue: { observe: () => of({ matches: true, breakpoints: {} }) } },
      ],
    });
    fixture = TestBed.createComponent(Shell);
    root = fixture.nativeElement as HTMLElement;
    await fixture.whenStable();

    expect(root.querySelector('[data-testid="user-name"]')!.textContent).toContain('Mehmet Demir');
    expect(root.querySelector('.who')!.textContent).not.toContain('Personalnummer');
  });

  it('says only "Angemeldet" if no name is known', async () => {
    displayName.set(null);
    personnelNumber.set(null);
    initials.set('?');
    await create();

    expect(root.querySelector('.who')!.textContent).toContain('Angemeldet');
  });

  it('loads the profile and the unread count when it opens', async () => {
    await create();

    expect(profile.load).toHaveBeenCalledTimes(1);
    expect(notifications.refresh).toHaveBeenCalledTimes(1);
  });

  const badge = () => root.querySelector('.bell .mat-badge-content')?.textContent?.trim();

  it('shows the unread count at the bell', async () => {
    await create();

    expect(badge()).toBe('3');
    expect(root.querySelector('.bell .mat-badge-hidden')).toBeNull();
  });

  it('shows no badge when everything is read and caps big numbers', async () => {
    unread.set(0);
    await create();
    expect(root.querySelector('.bell .mat-badge-hidden')).not.toBeNull();

    unread.set(250);
    fixture.detectChanges();
    expect(badge()).toBe('99+');
  });

  it('highlights an incoming notification in a snackbar and opens its link on "Ansehen"', async () => {
    privileges.set(grant('notification:read-own', 'absence:approve'));
    await create();
    const router = TestBed.inject(Router);
    const navigate = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);

    arrived.set({ id: 1, items: [{ id: 'n1', templateKey: 'workforce.vacation-request.supervisor', title: 'Urlaubsantrag', body: 'Erika hat Urlaub beantragt.', deepLink: '/absences/1', createdAt: '2026-11-05T10:00:00Z', readAt: null }] });
    fixture.detectChanges();
    await fixture.whenStable();

    const bar = TestBed.inject(OverlayContainer).getContainerElement();
    expect(bar.textContent).toContain('Urlaubsantrag: Erika hat Urlaub beantragt.');
    (bar.querySelector('button') as HTMLButtonElement).click();
    expect(navigate).toHaveBeenCalledWith('/approvals');
  });

  it('sums up several incoming notifications and opens the list', async () => {
    await create();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    const one = (id: string) => ({ id, templateKey: 'k', title: 't', body: 'b', deepLink: '/x', createdAt: '2026-11-05T10:00:00Z', readAt: null });

    arrived.set({ id: 2, items: [one('a'), one('b')] });
    fixture.detectChanges();
    await fixture.whenStable();

    const bar = TestBed.inject(OverlayContainer).getContainerElement();
    expect(bar.textContent).toContain('2 neue Mitteilungen');
    (bar.querySelector('button') as HTMLButtonElement).click();
    expect(navigate).toHaveBeenCalledWith('/notifications');
  });

  it('has no bell and no messages link without the privilege', async () => {
    privileges.set(grant());
    await create();

    expect(root.querySelector('.bell')).toBeNull();
    expect(root.textContent).not.toContain('Mitteilungen');
  });

  it('has the fixed entries of the side bar', async () => {
    await create();

    for (const label of ['Startseite', 'Alle Bereiche', 'Favoriten']) {
      expect(root.querySelector('.side')!.textContent).toContain(label);
    }
    expect(root.querySelector('.side')!.textContent).not.toContain('Hilfe');
    expect(root.querySelector('.side a[href="/help"]')).toBeNull();
  });

  const sideLinks = () => [...root.querySelectorAll('.side a')].map((a) => ({ text: (a.querySelector('.mdc-list-item__primary-text') ?? a).textContent?.trim() ?? '', href: a.getAttribute('href') }));
  const groupTitles = () => [...root.querySelectorAll('.side [data-testid="group-toggle"] span.flex-1')].map((t) => t.textContent?.trim());
  /** The groups are folded; the tests that look at the links open them all first. */
  const openAll = async () => {
    for (const toggle of root.querySelectorAll<HTMLButtonElement>('.side [data-testid="group-toggle"][aria-expanded="false"]')) {
      toggle.click();
    }
    await fixture.whenStable();
    fixture.detectChanges();
  };

  it('lists the areas of the person directly in the side bar, so they are one click away', async () => {
    privileges.set(grant('absence:read-own', 'absence:create-own', 'workingtime:read-own', 'notification:read-own'));
    await create();
    await openAll();

    const links = sideLinks();
    expect(links).toContainEqual({ text: 'Meine Krankmeldungen', href: '/my-sick-notes' });
    expect(links).toContainEqual({ text: 'Mein Urlaub', href: '/my-vacation' });
    expect(links).toContainEqual({ text: 'Meine Abwesenheiten', href: '/absences' });
    expect(links).toContainEqual({ text: 'Arbeitszeitkonto', href: '/working-time' });
    expect(links).toContainEqual({ text: 'Mitteilungen', href: '/notifications' });
  });

  it('groups the areas and names a group only if the person has something in it', async () => {
    privileges.set(grant('absence:read-own', 'absence:create-own'));
    await create();

    expect(groupTitles()).toEqual(['Mein Bereich', 'Erledigen', 'Finden und Lernen']);
  });

  it('shows the areas without privilege (report a problem, FAQ) to everybody, but no others', async () => {
    privileges.set(grant());
    await create();
    await openAll();

    const texts = sideLinks().map((l) => l.text);
    expect(texts).toContain('Störung melden');
    expect(texts).toContain('FAQ');
    expect(texts).not.toContain('Meine Krankmeldungen');
    expect(texts).not.toContain('Verwalten');
  });

  it('shows the administration group to the people who may administer', async () => {
    privileges.set(grant('access:role:read', 'template:manage'));
    await create();

    await openAll();
    expect(groupTitles()).toContain('Verwaltung');
    expect(sideLinks().map((l) => l.text)).toContain('Verwalten'); // one entry for everything somebody sets up for others
    expect(sideLinks().map((l) => l.text)).not.toContain('Rollen und Rechte');
  });

  it('names the messages once in the side bar', async () => {
    privileges.set(grant('notification:read-own'));
    await create();
    await openAll();

    expect(sideLinks().filter((l) => l.href === '/notifications')).toHaveLength(1);
  });

  it('opens the first group when nothing else is open and folds and unfolds a group, remembering the choice', async () => {
    privileges.set(grant('absence:read-own', 'absence:create-own', 'workingtime:read-own'));
    await create();
    const toggles = () => [...root.querySelectorAll<HTMLButtonElement>('.side [data-testid="group-toggle"]')];

    expect(toggles().map((t) => t.getAttribute('aria-expanded'))).toEqual(['true', 'false', 'false']); // only "Mein Bereich"
    expect(root.querySelector('.side [data-area="absences"]')).not.toBeNull();
    expect(root.querySelector('.side [data-area="quiz"]')).toBeNull();

    toggles()[0].click();
    toggles()[1].click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(root.querySelector('.side [data-area="absences"]')).toBeNull();
    expect(root.querySelector('.side [data-area="report-issue"]')).not.toBeNull();
    expect(JSON.parse(localStorage.getItem('nw.nav.groups')!)).toEqual({ 'Mein Bereich': false, Erledigen: true });
  });

  it('shows the icons of the areas and the pinned favorites above the groups', async () => {
    localStorage.setItem('nw.favorites', JSON.stringify(['working-time']));
    privileges.set(grant('workingtime:read-own'));
    await create();

    expect(root.querySelector('.side [data-testid="favorites-title"]')!.textContent).toContain('Favoriten');
    expect(root.querySelector('.side [data-testid="favorite-link"]')!.textContent).toContain('Arbeitszeitkonto');
    expect(root.querySelector('.side [data-area="working-time"] mat-icon')!.textContent?.trim()).toBe('schedule');
  });

  it('has the own settings in the account menu and no longer in the side bar', async () => {
    await create();
    expect(root.querySelector('.side')!.textContent).not.toContain('Einstellungen');

    root.querySelector<HTMLButtonElement>('[aria-label="Benutzermenü"]')!.click();
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r, 20));

    const item = TestBed.inject(OverlayContainer).getContainerElement().querySelector<HTMLAnchorElement>('[data-action="settings"]')!;
    expect(item.textContent).toContain('Einstellungen');
    expect(item.getAttribute('href')).toBe('/settings');
  });

  it('signs out, forgets the person and goes to the login page', async () => {
    await create();

    root.querySelector<HTMLButtonElement>('[aria-label="Benutzermenü"]')!.click();
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r, 20));
    TestBed.inject(OverlayContainer).getContainerElement().querySelector<HTMLButtonElement>('[data-action="logout"]')!.click();
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r, 20));

    expect(auth.logout).toHaveBeenCalled();
    expect(profile.clear).toHaveBeenCalled();
    expect(notifications.clear).toHaveBeenCalled();
    expect(navigate).toHaveBeenCalledWith(['/login']);
  });

  describe('when a page is slow or cannot be loaded', () => {
    const loading = signal(false);
    const error = signal<string | null>(null);
    const errorDetail = signal<string | null>(null);
    let reloadNow: ReturnType<typeof vi.fn>;

    async function createWithNavigation(): Promise<void> {
      TestBed.configureTestingModule({
        providers: [
          provideRouter([]),
          { provide: AuthService, useValue: auth }, { provide: AdminAccessApi, useValue: accessApi },
          { provide: ProfileService, useValue: profile },
          { provide: NotificationsService, useValue: notifications },
          { provide: NavigationState, useValue: { loading, error, errorDetail } },
          { provide: PageReloader, useValue: { reloadNow, reloadOnce: vi.fn() } },
        ],
      });
      fixture = TestBed.createComponent(Shell);
      root = fixture.nativeElement as HTMLElement;
      await fixture.whenStable();
    }

    beforeEach(() => {
      loading.set(false);
      error.set(null);
      errorDetail.set(null);
      reloadNow = vi.fn();
    });

    it('shows a loading bar while a page takes long', async () => {
      await createWithNavigation();
      expect(root.querySelector('[role="progressbar"]')).toBeNull();

      loading.set(true);
      fixture.detectChanges();

      expect(root.querySelector('[role="progressbar"]')).not.toBeNull();
    });

    it('says so when a page cannot be loaded, with the reason and a button to load again', async () => {
      await createWithNavigation();
      error.set('Diese Seite konnte nicht geladen werden.');
      errorDetail.set('Failed to fetch dynamically imported module');
      fixture.detectChanges();

      const banner = root.querySelector('[data-testid="nav-error"]')!;
      expect(banner.textContent).toContain('Diese Seite konnte nicht geladen werden.');
      expect(banner.textContent).toContain('Failed to fetch dynamically imported module');

      banner.querySelector<HTMLButtonElement>('button')!.click();
      expect(reloadNow).toHaveBeenCalled();
    });

    it('shows nothing when all is well', async () => {
      await createWithNavigation();

      expect(root.querySelector('[data-testid="nav-error"]')).toBeNull();
    });
  });

  it('opens and closes the side bar as a drawer on small screens', async () => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: auth }, { provide: AdminAccessApi, useValue: accessApi },
        { provide: ProfileService, useValue: profile },
        { provide: NotificationsService, useValue: notifications },
        { provide: BreakpointObserver, useValue: { observe: () => of({ matches: true, breakpoints: {} }) } },
      ],
    });
    fixture = TestBed.createComponent(Shell);
    root = fixture.nativeElement as HTMLElement;
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r, 20));
    const drawer = root.querySelector('.side')!;
    expect(drawer.classList.contains('mat-drawer-opened')).toBe(false);

    root.querySelector<HTMLButtonElement>('.menu-toggle')!.click();
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r, 20));
    expect(drawer.classList.contains('mat-drawer-opened')).toBe(true);

    root.querySelector<HTMLButtonElement>('.menu-toggle')!.click();
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r, 20));
    expect(drawer.classList.contains('mat-drawer-opened')).toBe(false);
  });

  it('has no menu button on a wide screen', async () => {
    await create();

    expect(root.querySelector('.menu-toggle')).toBeNull();
  });

  describe('role preview', () => {
    const overlayText = () => TestBed.inject(OverlayContainer).getContainerElement();
    const settle = async () => { for (let i = 0; i < 4; i++) { await fixture.whenStable(); await new Promise((r) => setTimeout(r)); } };

    it('offers "Ansicht als Rolle" only with the right to read roles and the catalogue', async () => {
      await create();
      root.querySelector<HTMLElement>('[aria-label="Benutzermenü"]')!.click();
      await settle();

      expect(overlayText().querySelector('[data-action="preview"]')).toBeNull();
    });

    it('lists the roles sorted and starts the preview with the privileges of the chosen role', async () => {
      privileges.set(grant('notification:read-own', 'access:role:read', 'access:catalog:read'));
      await create();
      root.querySelector<HTMLElement>('[aria-label="Benutzermenü"]')!.click();
      await settle();
      overlayText().querySelector<HTMLElement>('[data-action="preview"]')!.click();
      await settle();

      const names = [...overlayText().querySelectorAll('[data-testid="preview-role"]')].map((e) => e.textContent!.trim());
      expect(names).toEqual(['HR', 'Revisor']);

      [...overlayText().querySelectorAll<HTMLElement>('[data-testid="preview-role"]')].find((e) => e.textContent!.includes('Revisor'))!.click();
      await settle();

      expect(auth.startPreview).toHaveBeenCalledWith('Revisor', [{ key: 'report:read', unrestricted: true, storeIds: [], employeeIds: [] }]);
      expect(navigate).toBeDefined();
    });

    it('shows a banner with the role while previewing and ends it with the button', async () => {
      previewRole.set('Revisor');
      await create();

      expect(root.querySelector('[data-testid="preview-banner"]')!.textContent).toContain('Revisor');
      root.querySelector<HTMLElement>('[data-testid="preview-end"]')!.click();

      expect(auth.endPreview).toHaveBeenCalled();
    });

    it('shows no banner without a preview', async () => {
      await create();

      expect(root.querySelector('[data-testid="preview-banner"]')).toBeNull();
    });
  });
});
