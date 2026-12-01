import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ItCheckApi, ItCheckStatistics, currentMonth, shiftMonth } from './it-check.api';
import { ItCheckStatisticView } from './it-check-statistic.view';

async function settle(fixture: ComponentFixture<unknown>): Promise<void> {
  for (let i = 0; i < 4; i++) {
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r));
  }
}

const statistics = (patch: Partial<ItCheckStatistics> = {}): ItCheckStatistics => ({
  month: currentMonth(),
  monthName: 'Oktober 2026',
  dueOn: '2026-10-10',
  overdue: true,
  counts: { participants: 3, done: 1, open: 2, overdue: 2, attention: 1, resolved: 0 },
  rows: [
    { name: 'Ben Beispiel', personnelNumber: '10044', state: 'done', submittedAt: '2026-10-02T08:00:00Z' },
    { name: 'Erika Mustermann', personnelNumber: '10050', state: 'overdue', submittedAt: null },
    { name: 'Rita Revisorin', personnelNumber: '10051', state: 'overdue', submittedAt: null },
  ],
  ...patch,
});

describe('ItCheckStatisticView', () => {
  let api: Record<'statistics' | 'report', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<ItCheckStatisticView>;
  let root: HTMLElement;
  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: ItCheckApi, useValue: api }] });
    fixture = TestBed.createComponent(ItCheckStatisticView);
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  }

  beforeEach(() => {
    api = { statistics: vi.fn().mockResolvedValue(statistics()), report: vi.fn().mockResolvedValue(new Blob(['%PDF-'])) };
    URL.createObjectURL = vi.fn(() => 'blob:x');
    URL.revokeObjectURL = vi.fn();
  });

  it('shows the numbers and who has not confirmed, and nothing else about a person', async () => {
    await create();

    expect(q('[data-testid="done"]')!.textContent).toContain('1');
    expect(q('[data-testid="attention"]')!.textContent).toContain('1');
    expect([...root.querySelectorAll('[data-testid="missing-row"]')].map((r) => r.textContent)).toEqual([expect.stringContaining('Erika Mustermann'), expect.stringContaining('Rita Revisorin')]);
    expect(root.textContent).not.toContain('Ben Beispiel'); // confirmed: not listed
    expect(root.textContent).not.toContain('Bedrohung');
  });

  it('says so when everybody confirmed', async () => {
    api.statistics.mockResolvedValue(statistics({ counts: { participants: 1, done: 1, open: 0, overdue: 0, attention: 0, resolved: 0 }, rows: [{ name: 'Ben Beispiel', personnelNumber: '10044', state: 'done', submittedAt: '2026-10-02T08:00:00Z' }] }));
    await create();

    expect(q('[data-testid="nobody-missing"]')).not.toBeNull();
    expect(q('[data-testid="missing-list"]')).toBeNull();
  });

  it('moves to the month before, never beyond the current month', async () => {
    await create();
    expect(q<HTMLButtonElement>('[data-action="next"]')!.disabled).toBe(true);

    q('[data-action="previous"]')!.click();
    await settle(fixture);

    expect(api.statistics).toHaveBeenLastCalledWith(shiftMonth(currentMonth(), -1));
    expect(q<HTMLButtonElement>('[data-action="next"]')!.disabled).toBe(false);
  });

  it('loads the monthly report as a file', async () => {
    await create();

    q('[data-action="report"]')!.click();
    await settle(fixture);

    expect(api.report).toHaveBeenCalledWith(currentMonth());
  });

  it('shows the message of the service when it refuses', async () => {
    api.statistics.mockRejectedValue({ status: 403, error: { success: false, message: 'Dafür fehlt die Berechtigung.' } });
    await create();

    expect(q('[data-testid="error"]')).not.toBeNull();
    expect(q('[data-testid="summary"]')).toBeNull();
  });
});
