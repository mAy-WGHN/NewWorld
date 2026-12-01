import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CashRegisterApi } from './cash-register.api';
import { CashRegisterStatistics, daysSince, sealedRate } from './cash-register-models';
import { CashRegisterStatisticView } from './cash-register-statistic.view';

async function settle(fixture: ComponentFixture<unknown>): Promise<void> {
  for (let i = 0; i < 4; i++) {
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r));
  }
}

describe('cash register statistic helpers', () => {
  it('rounds the share of sealed registers and is 0 without registers', () => {
    expect(sealedRate(1, 3)).toBe(33);
    expect(sealedRate(2, 3)).toBe(67);
    expect(sealedRate(0, 0)).toBe(0);
    expect(sealedRate(5, 5)).toBe(100);
  });

  it('counts calendar days, also over the change of the month, the year and the leap day', () => {
    expect(daysSince('2026-10-23T08:00:00', new Date(2026, 9, 23, 20, 0))).toBe(0);
    expect(daysSince('2026-10-22T23:59:00', new Date(2026, 9, 23, 0, 1))).toBe(1);
    expect(daysSince('2026-12-31T12:00:00', new Date(2027, 0, 2, 9, 0))).toBe(2);
    expect(daysSince('2028-02-28T12:00:00', new Date(2028, 2, 1, 9, 0))).toBe(2); // 29 February exists in 2028
    expect(daysSince('2026-03-28T12:00:00', new Date(2026, 2, 30, 9, 0))).toBe(2); // the day of the switch to summer time
    expect(daysSince(null, new Date())).toBeNull();
    expect(daysSince('kaputt', new Date())).toBeNull();
  });
});

const statistics = (patch: Partial<CashRegisterStatistics> = {}): CashRegisterStatistics => ({
  summary: { stores: 3, registers: 5, sealed: 3, notSealed: 2 },
  stores: [
    { storeId: 's1', storeNumber: '017', storeName: 'Augsburg', registers: 2, sealed: 2, notSealed: 0, notSealedSince: null },
    { storeId: 's2', storeNumber: '018', storeName: 'München', registers: 2, sealed: 1, notSealed: 1, notSealedSince: '2026-10-20T10:00:00Z' },
    { storeId: 's3', storeNumber: '019', storeName: 'Ulm', registers: 1, sealed: 0, notSealed: 1, notSealedSince: '2026-10-01T10:00:00Z' },
  ],
  months: [
    { month: '2026-09', sealed: 4, unsealed: 1 },
    { month: '2026-10', sealed: 6, unsealed: 2 },
  ],
  ...patch,
});

describe('CashRegisterStatisticView', () => {
  let api: Record<'statistics', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<CashRegisterStatisticView>;
  let root: HTMLElement;
  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const all = (s: string) => [...root.querySelectorAll<HTMLElement>(s)];

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: CashRegisterApi, useValue: api }] });
    fixture = TestBed.createComponent(CashRegisterStatisticView);
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  }

  beforeEach(() => {
    api = { statistics: vi.fn().mockResolvedValue(statistics()) };
  });

  it('shows the numbers and the share of sealed registers', async () => {
    await create();

    expect(q('[data-testid="registers"]')!.textContent).toContain('5');
    expect(q('[data-testid="sealed"]')!.textContent).toContain('3');
    expect(q('[data-testid="not-sealed"]')!.textContent).toContain('2');
    expect(q('[data-testid="rate"]')!.textContent).toContain('60 %');
  });

  it('lists the stores without a seal first, the longest without one at the top', async () => {
    await create();

    expect(all('[data-testid="store-row"]').map((r) => r.querySelector('td')!.textContent!.trim())).toEqual(['019 Ulm', '018 München', '017 Augsburg']);
    expect(all('[data-testid="store-row"]')[2].getAttribute('data-not-sealed')).toBe('0');
    expect(all('[data-testid="row-since"]')[2].textContent!.trim()).toBe('');
    expect(all('[data-testid="row-since"]')[0].textContent).toContain('seit');
  });

  it('shows the seals set and lifted per month', async () => {
    await create();

    const rows = all('[data-testid="month-row"]');
    expect(rows.length).toBe(2);
    expect(rows[1].textContent).toContain('2026-10');
    expect(rows[1].textContent).toContain('6');
  });

  it('says so when there are no registers in the stores of the person', async () => {
    api.statistics.mockResolvedValue(statistics({ summary: { stores: 2, registers: 0, sealed: 0, notSealed: 0 }, stores: [] }));
    await create();

    expect(q('[data-testid="no-stores"]')).not.toBeNull();
    expect(q('[data-testid="rate"]')!.textContent).toContain('0 %');
  });

  it('shows the message of the service when it refuses', async () => {
    api.statistics.mockRejectedValue({ status: 403, error: { success: false, message: 'Dafür fehlt die Berechtigung.' } });
    await create();

    expect(q('[data-testid="error"]')).not.toBeNull();
    expect(q('[data-testid="summary"]')).toBeNull();
  });
});
