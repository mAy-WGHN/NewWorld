import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AuthService } from '../../core/auth/auth.service';
import { PrivilegeSet } from '../../core/auth/privileges';
import { AbsencesApi } from '../absences/absences.api';
import { BcVacationApi, OwnVacation } from './bc-vacation.api';
import { VacationPage } from './vacation.page';

const vacation: OwnVacation = {
  balance: { days: 30, carriedForward: 2.5, correction: 0, taken: 12, pending: 5, remaining: 15.5 },
  requests: [
    { from: '2026-12-07', to: '2026-12-11', days: 5, status: 'approved' },
    { from: '2026-12-21', to: '2026-12-23', days: 3, status: 'requested' },
    { from: '2027-01-11', to: '2027-01-15', days: 5, status: 'supervisorApproved' },
  ],
};

const grant = (...keys: string[]) => new PrivilegeSet(keys.map((key) => ({ key, unrestricted: true, storeIds: [], employeeIds: [] })));
const problem = (title: string) => new HttpErrorResponse({ status: 422, error: { title } });

describe('VacationPage', () => {
  let api: Record<'own' | 'request', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<VacationPage>;
  let root: HTMLElement;

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-10T12:00:00'));
    api = { own: vi.fn().mockResolvedValue(vacation), request: vi.fn().mockResolvedValue(undefined) };
  });
  afterEach(() => vi.useRealTimers());

  async function create(privileges = grant('absence:read-own', 'absence:create-own')): Promise<void> {
    TestBed.configureTestingModule({
      providers: [
        { provide: BcVacationApi, useValue: api },
        { provide: AbsencesApi, useValue: { holidays: vi.fn().mockResolvedValue([]) } },
        { provide: AuthService, useValue: { privileges: signal(privileges) } },
      ],
    });
    fixture = TestBed.createComponent(VacationPage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  async function settle(): Promise<void> {
    for (let i = 0; i < 4; i++) {
      await fixture.whenStable();
      await new Promise((r) => setTimeout(r));
    }
  }

  const q = <T extends Element = HTMLElement>(selector: string): T | null => root.querySelector<T>(selector);

  async function submit(from: string, to: string): Promise<void> {
    q<HTMLButtonElement>('[data-testid="request-button"]')!.click();
    await settle();
    for (const [id, value] of [['#vac-from', from], ['#vac-to', to]]) {
      const input = q<HTMLInputElement>(id)!;
      input.value = value;
      input.dispatchEvent(new Event('input'));
    }
    q<HTMLFormElement>('[data-testid="request-form"]')!.dispatchEvent(new Event('submit'));
    await settle();
  }

  it('shows the account and the requests of the month from BC, the open one first', async () => {
    await create();

    expect(q('[data-testid="balance"]')!.textContent).toContain('15.5');
    const rows = [...root.querySelectorAll('[data-testid="vacation-row"]')].map((r) => r.textContent!);
    expect(rows).toHaveLength(2);
    expect(rows[0]).toContain('Wartet auf Genehmigung');
    expect(rows[1]).toContain('Genehmigt');
  });

  it('files a request in BC and reloads', async () => {
    await create();

    await submit('2027-02-01', '2027-02-03');

    expect(api.request).toHaveBeenCalledWith('2027-02-01', '2027-02-03');
    expect(api.own).toHaveBeenCalledTimes(2);
    expect(q('[data-testid="status"]')!.textContent).toContain('Urlaub beantragt.');
  });

  it('says what BC refused', async () => {
    api.request.mockRejectedValue(problem('NoWorkdays'));
    await create();

    await submit('2027-02-06', '2027-02-07');

    expect(root.textContent).toContain('kein freier Arbeitstag');
  });

  it('offers no request without the privilege', async () => {
    await create(grant('absence:read-own'));

    expect(q('[data-testid="request-button"]')).toBeNull();
  });
});
