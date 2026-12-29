import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ConfigService } from '../../core/config';
import { TeamSicknessPage } from './team-sickness.page';

describe('TeamSicknessPage', () => {
  let fixture: ComponentFixture<TeamSicknessPage>;
  let http: HttpTestingController;
  let root: HTMLElement;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: ConfigService, useValue: { url: (_: string, path: string) => path } }],
    });
    fixture = TestBed.createComponent(TeamSicknessPage);
    http = TestBed.inject(HttpTestingController);
    root = fixture.nativeElement as HTMLElement;
  });

  async function answer(body: unknown, status = 200): Promise<void> {
    const request = http.expectOne((r) => r.url === '/api/sick-overview');
    expect(request.request.params.get('from')).toMatch(/-01$/);
    request.flush(body as object, { status, statusText: status === 200 ? 'OK' : 'Error' });
    await fixture.whenStable();
  }

  it('shows name and period of everybody who is reported sick', async () => {
    await answer([
      { employeeName: 'Erika Mustermann', from: '2026-11-02', to: '2026-11-06' },
      { employeeName: 'Ben Beispiel', from: '2026-11-10', to: null },
    ]);
    const rows = [...root.querySelectorAll('[data-testid="row"]')].map((r) => r.textContent!.replace(/\s+/g, ' ').trim());
    expect(rows).toHaveLength(2);
    expect(rows[0]).toContain('Erika Mustermann');
    expect(rows[0]).toContain('02.11.2026 – 06.11.2026');
    expect(rows[1]).toContain('(offen)');
  });

  it('says so when nobody is sick, and when loading fails', async () => {
    await answer([]);
    expect(root.querySelector('[data-testid="empty"]')).not.toBeNull();

    root.querySelector<HTMLButtonElement>('[data-action="next"]')!.click();
    await answer({}, 500);
    expect(root.querySelector('[data-testid="load-error"]')).not.toBeNull();
  });
});
