import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ClosingApi, ClosingStatistics } from './closing.api';
import { ClosingStatisticView, percentText, runStateText, todayStateText } from './closing-statistic.view';

const statistics = (patch: Partial<ClosingStatistics> = {}): ClosingStatistics => ({
  today: '2026-12-07',
  from: '2026-11-08',
  to: '2026-12-07',
  todayStat: { expected: 3, completed: 1, started: 1, notYet: 1 },
  range: { evaluated: 90, completed: 63, started: 9, missed: 18, completedPercent: 70 },
  stores: [
    { storeId: 's2', number: '018', name: 'München', evaluated: 30, completed: 9, started: 3, missed: 18, completedPercent: 30, todayState: 'none' },
    { storeId: 's1', number: '017', name: 'Augsburg', evaluated: 30, completed: 30, started: 0, missed: 0, completedPercent: 100, todayState: 'done' },
  ],
  days: [
    { day: '2026-12-07', expected: 3, completed: 1, started: 1, missed: 0, notYet: 1 },
    { day: '2026-12-06', expected: 3, completed: 2, started: 0, missed: 1, notYet: 0 },
  ],
  runs: [
    { id: 'r1', storeId: 's1', number: '017', name: 'Augsburg', day: '2026-12-07', startedAt: '2026-12-07T17:00:00Z', completedAt: '2026-12-07T18:00:00Z', completedBy: 'Erika Mustermann', completed: true, needsSignature: true, signedAt: '2026-12-07T17:59:00Z', signedBy: 'Erika Mustermann' },
    { id: 'r2', storeId: 's2', number: '018', name: 'München', day: '2026-12-07', startedAt: '2026-12-07T17:10:00Z', completedAt: null, completedBy: null, completed: false, needsSignature: true, signedAt: null, signedBy: null },
  ],
  ...patch,
});

describe('closing statistic helpers', () => {
  it('writes percentages with a dash for nothing evaluated and names the states', () => {
    expect(percentText(70)).toBe('70 %');
    expect(percentText(null)).toBe('–');
    expect(todayStateText('done')).toBe('Abgeschlossen');
    expect(todayStateText('open')).toBe('Begonnen');
    expect(todayStateText('none')).toBe('Noch nicht gemacht');
    expect(todayStateText('')).toBe('');
    expect(runStateText({ completed: true })).toBe('Abgeschlossen');
    expect(runStateText({ completed: false })).toContain('nicht abgeschlossen');
  });
});

describe('ClosingStatisticView', () => {
  let api: Record<'statistics' | 'signature', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<ClosingStatisticView>;
  let root: HTMLElement;

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const all = (s: string) => [...root.querySelectorAll<HTMLElement>(s)];
  const settle = async () => {
    for (let i = 0; i < 4; i++) {
      await fixture.whenStable();
      await new Promise((r) => setTimeout(r));
    }
  };
  const click = async (e: HTMLElement | null) => {
    e!.click();
    await settle();
  };

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: ClosingApi, useValue: api }] });
    fixture = TestBed.createComponent(ClosingStatisticView);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  beforeEach(() => {
    api = {
      statistics: vi.fn().mockResolvedValue(statistics()),
      signature: vi.fn().mockResolvedValue(new Blob(['png'], { type: 'image/png' })),
    };
  });

  it('shows how many stores did the closing today and in the range', async () => {
    await create();

    expect(q('[data-testid="today-expected"]')!.textContent).toBe('3');
    expect(q('[data-testid="today-completed"]')!.textContent).toBe('1');
    expect(q('[data-testid="today-started"]')!.textContent).toBe('1');
    expect(q('[data-testid="today-not-yet"]')!.textContent).toBe('1');
    expect(q('[data-testid="range-percent"]')!.textContent).toBe('70 %');
    expect(q('[data-testid="range-completed"]')!.textContent).toBe('63');
    expect(q('[data-testid="range-missed"]')!.textContent).toBe('18');
  });

  it('lists the stores with their rate and state today, and the days', async () => {
    await create();

    const rows = all('[data-testid="store-row"]');
    expect(rows.map((r) => r.textContent)).toEqual([expect.stringContaining('018 München'), expect.stringContaining('017 Augsburg')]);
    expect(rows[0].textContent).toContain('30 %');
    expect(rows[0].querySelector('[data-testid="store-today"]')!.textContent).toContain('Noch nicht gemacht');
    expect(rows[1].textContent).toContain('100 %');
    expect(all('[data-testid="day-row"]').length).toBe(2);
    expect(all('[data-testid="day-row"]')[0].textContent).toContain('heute noch offen');
  });

  it('asks for the last 30 days at first and for another range or a single store on request', async () => {
    await create();
    expect(api.statistics).toHaveBeenCalledTimes(1);
    const [from, to, store] = api.statistics.mock.calls[0] as [string, undefined, undefined];
    expect(from).toMatch(/^\d{4}-\d{2}-\d{2}$/);
    expect(to).toBeUndefined();
    expect(store).toBeUndefined();

    await click(q('[data-preset="7"]'));
    expect(api.statistics).toHaveBeenCalledTimes(2);
    expect((api.statistics.mock.calls[1] as [string])[0] > from).toBe(true); // a later start: 7 days instead of 30

    const select = q<HTMLSelectElement>('[data-testid="store-filter"]')!;
    select.value = 's2';
    select.dispatchEvent(new Event('change'));
    await settle();
    expect((api.statistics.mock.calls[2] as [string, undefined, string])[2]).toBe('s2');
  });

  it('shows who signed, marks a closing without signature and opens the picture in a new tab', async () => {
    URL.createObjectURL = vi.fn().mockReturnValue('blob:png');
    URL.revokeObjectURL = vi.fn();
    const open = vi.spyOn(window, 'open').mockReturnValue(null);
    await create();

    const runs = all('[data-testid="run"]');
    expect(runs[0].textContent).toContain('unterschrieben von Erika Mustermann');
    expect(runs[0].querySelector('[data-action="view-signature"]')).not.toBeNull();
    expect(runs[1].textContent).toContain('nicht unterschrieben');
    expect(runs[1].textContent).toContain('nicht abgeschlossen');
    expect(runs[1].querySelector('[data-action="view-signature"]')).toBeNull();

    await click(runs[0].querySelector<HTMLElement>('[data-action="view-signature"]'));

    expect(api.signature).toHaveBeenCalledWith('r1');
    expect(open).toHaveBeenCalledWith('blob:png', '_blank', 'noopener');
    open.mockRestore();
  });

  it('says so when no store has modules and when there was no closing', async () => {
    api.statistics.mockResolvedValue(statistics({ stores: [], runs: [], range: { evaluated: 0, completed: 0, started: 0, missed: 0, completedPercent: null } }));
    await create();

    expect(q('[data-testid="no-stores"]')).not.toBeNull();
    expect(q('[data-testid="no-runs"]')).not.toBeNull();
    expect(q('[data-testid="range-percent"]')!.textContent).toBe('–');
  });

  it('shows what the service refuses', async () => {
    api.statistics.mockRejectedValue(new Error('down'));
    await create();

    expect(q('[data-testid="error"]')).not.toBeNull();
  });
});
