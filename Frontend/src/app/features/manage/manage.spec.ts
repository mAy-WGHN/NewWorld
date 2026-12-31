import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { PrivilegeSet } from '../../core/auth/privileges';
import { ALL_ITEMS, MANAGE_ITEMS, MANAGE_REQUIRES, NAV, visibleItems, visibleNav } from '../../core/nav/nav-items';
import { routes } from '../../app.routes';
import { HOME_CARDS } from '../home/home-cards';
import { ManageLandingPage } from './manage-landing.page';
import { ManageShellPage, visibleManageItems } from './manage-shell.page';

const grant = (...keys: string[]) => new PrivilegeSet(keys.map((key) => ({ key, unrestricted: true, storeIds: [], employeeIds: [] })));

/** What was a menu entry of its own before "Verwalten" (decision 60), and the area it is now. */
const MOVED: Record<string, string> = {
  'admin/access': 'manage/access',
  'admin/hr': 'manage/hr',
  checklists: 'manage/onboarding',
  'closing-manage': 'manage/closing',
  'store-registers': 'manage/stores',
  'roster-manage': 'manage/roster',
  'news-write': 'manage/news',
  'quiz-manage': 'manage/quiz',
  'trainings-manage': 'manage/trainings',
  'it-check/manage': 'manage/it-check',
  'admin/logbook': 'manage/logbook',
  'admin/office-hours': 'manage/office-hours',
  'admin/templates': 'manage/templates',
  'expense-lists': 'manage/expenses',
  'store-check-manage': 'manage/store-check',
};

describe('the areas inside "Verwalten"', () => {
  it('are exactly the former areas to set up things for others, each with the path it had', () => {
    expect(Object.fromEntries(MANAGE_ITEMS.map((i) => [i.legacy, i.path]))).toEqual(MOVED);
  });

  it('are no menu entries of their own: one entry "Verwalten" takes their place, and the audit log and the hiding of areas stay', () => {
    const menu = ALL_ITEMS.map((i) => i.path);

    for (const legacy of Object.keys(MOVED)) {
      expect(menu).not.toContain(legacy);
    }
    expect(menu).toContain('manage');
    expect(menu).toContain('admin/audit');
    expect(menu).toContain('admin/navigation');
    expect(NAV.find((g) => g.title === 'Verwaltung')!.items.map((i) => i.path)).toEqual(['manage', 'admin/navigation', 'admin/audit']);
  });

  it('keep their own privileges, and the entry "Verwalten" shows with any of them and not without', () => {
    const entry = (privileges: PrivilegeSet) => visibleNav(privileges).flatMap((g) => g.items).some((i) => i.path === 'manage');

    for (const item of MANAGE_ITEMS) {
      expect(item.requires?.length).toBeGreaterThan(0);
      for (const key of item.requires!.filter((k) => !k.includes('*'))) {
        expect(entry(grant(key))).toBe(true);
        expect(MANAGE_REQUIRES).toContain(key);
      }
    }
    expect(entry(grant('absence:read-own', 'report:read', 'statistic:read'))).toBe(false);
  });

  it('can be found by name in the search, but only by those who may open them', () => {
    expect(visibleItems(grant('quiz:manage-settings')).map((i) => i.path)).toContain('manage/quiz');
    expect(visibleItems(grant('quiz:manage-settings')).map((i) => i.path)).not.toContain('manage/trainings');
    expect(visibleItems(grant('absence:read-own')).map((i) => i.path)).not.toContain('manage/quiz');
  });

  it('have their old addresses redirect to the new ones and their own guarded routes under "manage"', () => {
    const manage = routes.flatMap((r) => r.children ?? []).find((r) => r.path === 'manage')!;
    const children = manage.children!.map((c) => c.path);
    const all = routes.flatMap((r) => r.children ?? []);

    for (const [legacy, now] of Object.entries(MOVED)) {
      expect(all.find((r) => r.path === legacy)!.redirectTo).toBe('/' + now);
      expect(children).toContain(now.slice('manage/'.length));
    }
    expect(children).toContain('');
    for (const child of manage.children!.filter((c) => c.path)) {
      expect(child.canActivate?.length).toBeGreaterThan(0);
      expect((child.data!['requires'] as string[]).length).toBeGreaterThan(0);
    }
  });

  it('stand for one chip on the start page, not for one chip each', () => {
    const chips = HOME_CARDS.flatMap((c) => c.chips).map((c) => c.path);

    expect(chips).toContain('/manage');
    for (const legacy of Object.keys(MOVED)) {
      expect(chips).not.toContain('/' + legacy);
    }
  });
});

describe('Verwalten pages', () => {
  function render<T>(type: new () => T, ...privileges: string[]): HTMLElement {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), { provide: AuthService, useValue: { privileges: signal(grant(...privileges)) } }],
    });
    const fixture = TestBed.createComponent(type);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  const links = (root: HTMLElement, selector: string) => [...root.querySelectorAll<HTMLAnchorElement>(selector)].map((a) => a.getAttribute('href'));

  it('shows in the sub-navigation only the areas of the privileges, in the order of the list', () => {
    const root = render(ManageShellPage, 'itcheck:manage', 'access:role:read', 'quiz:assign');

    expect(links(root, '[data-testid="manage-nav"] a')).toEqual(['/manage', '/manage/access', '/manage/quiz', '/manage/it-check']);
  });

  it('shows only the overview to somebody without any of them', () => {
    expect(links(render(ManageShellPage, 'absence:read-own'), '[data-testid="manage-nav"] a')).toEqual(['/manage']);
  });

  it('describes the areas on the start page', () => {
    const root = render(ManageLandingPage, 'news:write', 'template:manage');

    expect(links(root, '[data-testid="manage-card"]')).toEqual(['/manage/news', '/manage/templates']);
    expect(root.textContent).toContain('Beiträge für den Tages-, Wochen- und Monatskurier');
  });

  it('says so on the start page when there are no areas', () => {
    expect(render(ManageLandingPage, 'absence:read-own').querySelector('[data-testid="nothing"]')).not.toBeNull();
  });

  it('shows "Filialen" only with the privilege to maintain the registers', () => {
    expect(links(render(ManageShellPage, 'storeregister:manage'), '[data-testid="manage-nav"] a')).toEqual(['/manage', '/manage/stores']);
  });

  it('does not show "Filialen" to those who only seal registers', () => {
    expect(links(render(ManageShellPage, 'cashregister:read', 'cashregister:record'), '[data-testid="manage-nav"] a')).toEqual(['/manage']);
  });

  it('knows which areas a privilege check lets through', () => {
    expect(visibleManageItems((keys) => keys?.includes('training:create') ?? false).map((i) => i.path)).toEqual(['manage/trainings']);
  });
});
