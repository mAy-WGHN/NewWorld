import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { StoreRegisterApi } from '../store-registers/store-register.api';
import { VacationApproval, VacationRequest } from './approval-models';
import { ApprovalsApi } from './approvals.api';
import { ApprovalsPage } from './approvals.page';

function approval(id: string, name: string, request: Partial<VacationRequest>, rights: Partial<VacationApproval> = {}): VacationApproval {
  return {
    request: {
      id, requestedAt: 't-' + id, personnelNumber: '10' + id, name, workLocation: 'HO', supervisorNumber: '3000', supervisorName: 'Max Chef',
      flexible: false, status: 'requested', from: '2026-12-21', to: '2026-12-31', days: 7, ...request,
    },
    canDecideAsSupervisor: false, canDecideAsHumanResources: false, waiting: false, ...rights,
  };
}

const HR = { canDecideAsHumanResources: true };
const released = approval('1', 'Erika Mustermann', { status: 'supervisorApproved', supervisorApprovedBy: 'Max Chef' }, { ...HR, waiting: true });
const early = approval('2', 'Ben Beispiel', { comment: 'Skiurlaub' }, HR);
const approved = approval('3', 'Clara Clever', { status: 'approved', finalApprovedBy: 'Petra Perso' });
const rejected = approval('4', 'Dora Dorn', { status: 'rejected', rejectedBy: 'Max Chef', rejectionReason: 'Inventur' });
const forSupervisor = approval('5', 'Emil Eifrig', {}, { canDecideAsSupervisor: true, waiting: true });

const problem = (title: string, status = 409) => new HttpErrorResponse({ status, error: { title } });

describe('ApprovalsPage', () => {
  let api: Record<'list' | 'decide', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<ApprovalsPage>;
  let root: HTMLElement;

  async function settle(): Promise<void> {
    for (let i = 0; i < 4; i++) {
      await fixture.whenStable();
      await new Promise((r) => setTimeout(r));
    }
  }

  async function create(): Promise<void> {
    TestBed.configureTestingModule({
      providers: [
        { provide: ApprovalsApi, useValue: api },
        { provide: StoreRegisterApi, useValue: { codes: vi.fn().mockResolvedValue([{ code: 'HO', storeName: 'Head Office' }]) } },
      ],
    });
    fixture = TestBed.createComponent(ApprovalsPage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  const q = <T extends Element = HTMLElement>(selector: string): T | null => root.querySelector<T>(selector);
  const row = (id: string) => q(`[data-testid="request-row"][data-id="${id}"]`);
  const ids = (within: string) => [...root.querySelectorAll(`${within} [data-testid="request-row"]`)].map((e) => e.getAttribute('data-id'));

  async function click(selector: string): Promise<void> {
    q<HTMLButtonElement>(selector)!.click();
    await settle();
  }

  async function type(selector: string, value: string): Promise<void> {
    const input = q<HTMLInputElement>(selector)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await settle();
  }

  beforeEach(() => {
    api = {
      list: vi.fn().mockResolvedValue({ everybody: true, requests: [released, early, approved, rejected] }),
      decide: vi.fn().mockResolvedValue(undefined),
    };
  });

  it('marks what waits for HR and shows every other request with its state', async () => {
    await create();

    expect(ids('[data-testid="attention"]')).toEqual(['1']);
    expect(ids('[data-testid="others"]')).toEqual(['2', '3', '4']);
    expect(row('1')!.textContent).toContain('21.12.2026 – 31.12.2026, 7 Tage · Head Office');
    expect(row('1')!.textContent).toContain('Freigegeben von Max Chef, wartet auf die Personalabteilung');
    expect(row('2')!.textContent).toContain('Wartet auf Freigabe durch Max Chef');
    expect(row('2')!.textContent).toContain('Skiurlaub');
    expect(row('3')!.textContent).toContain('Genehmigt von Petra Perso (ohne Freigabe durch Vorgesetzte)');
    expect(row('4')!.textContent).toContain('Abgelehnt von Max Chef: Inventur');
    expect(row('3')!.querySelector('[data-action="approve"]')).toBeNull();
  });

  it('approves a released request at once and loads the list again', async () => {
    await create();
    api['list'].mockClear();

    await click('[data-id="1"] [data-action="approve"]');

    expect(api['decide']).toHaveBeenCalledWith(released.request, 'HumanResources', null);
    expect(q('[data-testid="status"]')!.textContent).toContain('Der Urlaub von Erika Mustermann wurde genehmigt');
    expect(api['list']).toHaveBeenCalledTimes(1);
  });

  it('asks HR once more when the supervisor has not released it, naming them', async () => {
    await create();

    await click('[data-id="2"] [data-action="approve"]');
    expect(api['decide']).not.toHaveBeenCalled();
    expect(row('2')!.textContent).toContain('Die Freigabe fehlt noch (Max Chef)');

    await click('[data-id="2"] [data-action="confirm-skip"]');
    expect(api['decide']).toHaveBeenCalledWith(early.request, 'HumanResources', null);
  });

  it('says that nobody is entered as supervisor', async () => {
    api['list'].mockResolvedValue({ everybody: true, requests: [approval('6', 'Ohne Chef', { supervisorName: null, supervisorNumber: null, flexible: true, days: 0 }, HR)] });
    await create();

    expect(row('6')!.textContent).toContain('kein Vorgesetzter hinterlegt');
    expect(q('[data-testid="flexible"]')!.textContent).toContain('in BC');
    expect(row('6')!.textContent).not.toContain('0 Tage');
  });

  it('lets a supervisor release the request; HR decides afterwards', async () => {
    api['list'].mockResolvedValue({ everybody: false, requests: [forSupervisor] });
    await create();
    expect(q('[data-id="5"] [data-action="approve"]')!.textContent).toContain('Freigeben');

    await click('[data-id="5"] [data-action="approve"]');

    expect(api['decide']).toHaveBeenCalledWith(forSupervisor.request, 'Supervisor', null);
    expect(q('[data-testid="status"]')!.textContent).toContain('Jetzt entscheidet die Personalabteilung');
  });

  it('rejects only with a reason', async () => {
    await create();
    await click('[data-id="1"] [data-action="reject"]');
    expect(q<HTMLButtonElement>('[data-action="confirm-reject"]')!.disabled).toBe(true);

    await type('[data-testid="reason"]', ' Inventur ');
    await click('[data-action="confirm-reject"]');

    expect(api['decide']).toHaveBeenCalledWith(released.request, 'HumanResources', 'Inventur');
    expect(q('[data-testid="status"]')!.textContent).toContain('abgelehnt');
  });

  it('asks about one request at a time and can be cancelled', async () => {
    await create();

    await click('[data-id="1"] [data-action="reject"]');
    await click('[data-id="2"] [data-action="reject"]');
    expect(root.querySelectorAll('[data-testid="reason"]')).toHaveLength(1);

    await click('[data-action="cancel"]');
    expect(q('[data-testid="reason"]')).toBeNull();
    expect(api['decide']).not.toHaveBeenCalled();
  });

  it('filters by state and by name', async () => {
    await create();

    await click('[data-filter="rejected"] button');
    expect(ids('[data-testid="others"]')).toEqual(['4']);
    await click('[data-filter="all"] button');
    await type('[data-testid="search"]', 'clara');
    expect(ids('[data-testid="others"]')).toEqual(['3']);
    await type('[data-testid="search"]', 'niemand');
    expect(q('[data-testid="no-match"]')).not.toBeNull();
  });

  it('says that somebody was quicker, and that a lost answer leaves it open; the list is loaded again', async () => {
    api['decide'].mockRejectedValueOnce(problem('AlreadyDecided'));
    await create();
    api['list'].mockClear();
    await click('[data-id="1"] [data-action="approve"]');
    expect(q('[role="alert"]')!.textContent).toContain('schon entschieden');
    expect(api['list']).toHaveBeenCalledTimes(1);

    api['decide'].mockRejectedValueOnce(problem('BcUnavailable', 503));
    await click('[data-id="1"] [data-action="approve"]');
    expect(q('[role="alert"]')!.textContent).toContain('Unklar');
  });

  it('says that nothing waits, and does not when the list cannot be loaded', async () => {
    api['list'].mockResolvedValue({ everybody: false, requests: [] });
    await create();
    expect(q('[data-testid="nothing-waiting"]')).not.toBeNull();

    api['list'].mockRejectedValue(problem('BcUnavailable', 503));
    TestBed.resetTestingModule();
    await create();
    expect(q('[role="alert"]')!.textContent).toContain('geladen');
    expect(q('[data-testid="nothing-waiting"]')).toBeNull();
  });
});
