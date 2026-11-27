import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, UrlTree, provideRouter } from '@angular/router';
import { AuthService } from '../auth/auth.service';
import { PrivilegeSet } from '../auth/privileges';
import { visibleAreaGuard } from '../auth/guards';
import { NavigationAdminPage } from '../../features/navigation-admin/navigation-admin.page';
import { HiddenAreas } from './hidden-areas.service';
import { visibleItems, visibleNav } from './nav-items';

const all = new PrivilegeSet(
  ['workingtime:read-own', 'absence:read-own', 'absence:create-own', 'navigation:manage'].map((key) => ({ key, unrestricted: true, storeIds: [], employeeIds: [] })),
);

describe('hidden areas', () => {
  it('leaves hidden areas out of the navigation and the flat list, and keeps everything else', () => {
    const hidden = new Set(['working-time']);

    expect(visibleNav(all).flatMap((g) => g.items).map((i) => i.path)).toContain('working-time');
    expect(visibleNav(all, hidden).flatMap((g) => g.items).map((i) => i.path)).not.toContain('working-time');
    expect(visibleNav(all, hidden).flatMap((g) => g.items).map((i) => i.path)).toContain('absences');
    expect(visibleItems(all, hidden).map((i) => i.path)).not.toContain('working-time');
  });

  describe('service and guard', () => {
    let http: HttpTestingController;
    let areas: HiddenAreas;

    beforeEach(() => {
      TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
      http = TestBed.inject(HttpTestingController);
      areas = TestBed.inject(HiddenAreas);
    });

    afterEach(() => http.verify());

    it('loads the list, knows a path with and without a slash, and keeps everything visible when loading fails', async () => {
      const loading = areas.load();
      http.expectOne('/svc/portal/api/navigation/hidden').flush({ success: true, data: ['working-time'] });
      await loading;

      expect(areas.isHidden('working-time')).toBe(true);
      expect(areas.isHidden('/working-time')).toBe(true);
      expect(areas.isHidden('absences')).toBe(false);

      const again = areas.load();
      http.expectOne('/svc/portal/api/navigation/hidden').flush('boom', { status: 500, statusText: 'Server Error' });
      await again;
      expect(areas.isHidden('working-time')).toBe(true); // the last known list stays
    });

    it('saves the list and takes the answer of the service', async () => {
      const saving = areas.save(['faq']);
      const request = http.expectOne('/svc/portal/api/navigation/hidden');
      expect(request.request.method).toBe('PUT');
      expect(request.request.body).toEqual({ paths: ['faq'] });
      request.flush({ success: true, data: ['faq'] });
      await saving;

      expect(areas.isHidden('faq')).toBe(true);
    });

    it('sends the address of a hidden area to the page for "not allowed"', async () => {
      const loading = areas.load();
      http.expectOne('/svc/portal/api/navigation/hidden').flush({ success: true, data: ['working-time'] });
      await loading;

      const guard = (path: string) => TestBed.runInInjectionContext(() => visibleAreaGuard({ routeConfig: { path } } as ActivatedRouteSnapshot, {} as never));

      expect(guard('absences')).toBe(true);
      const result = guard('working-time');
      expect(result).toBeInstanceOf(UrlTree);
      expect(TestBed.inject(Router).serializeUrl(result as UrlTree)).toBe('/forbidden');
    });
  });
});

describe('NavigationAdminPage', () => {
  it('lists the areas, never the pages of the administration, and saves what was hidden', async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: AuthService, useValue: { privileges: signal(all) } }],
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(NavigationAdminPage);
    http.expectOne('/svc/portal/api/navigation/hidden').flush({ success: true, data: [] });
    await fixture.whenStable();
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;

    expect(root.querySelector('[data-area="working-time"]')).not.toBeNull();
    expect(root.querySelector('[data-area="admin/navigation"]')).toBeNull();
    expect(root.querySelector('[data-area^="admin/"]')).toBeNull();
    expect(root.querySelector<HTMLButtonElement>('[data-testid="save"]')!.disabled).toBe(true); // nothing changed

    root.querySelector<HTMLInputElement>('[data-area="working-time"] input')!.click();
    fixture.detectChanges();
    expect(root.querySelector('[data-testid="summary"]')!.textContent).toContain('1 Bereich');
    root.querySelector<HTMLButtonElement>('[data-testid="save"]')!.click();
    await fixture.whenStable();

    const save = http.expectOne('/svc/portal/api/navigation/hidden');
    expect(save.request.body).toEqual({ paths: ['working-time'] });
    save.flush({ success: true, data: ['working-time'] });
    await fixture.whenStable();
    http.verify();
  });
});
