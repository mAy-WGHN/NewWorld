import { monthCells, shiftMonth } from './month-grid';

describe('shiftMonth', () => {
  it('moves over the change of the year in both directions', () => {
    expect(shiftMonth('2026-12-01', 1)).toBe('2027-01-01');
    expect(shiftMonth('2027-01-01', -1)).toBe('2026-12-01');
    expect(shiftMonth('2026-11-01', 14)).toBe('2028-01-01');
  });
});

describe('monthCells', () => {
  it('starts on Monday, fills the weeks with days of the neighbouring months and marks today', () => {
    const rows = monthCells('2026-11-01', {}, '2026-11-30'); // 1 November 2026 is a Sunday
    expect(rows).toHaveLength(6);
    expect(rows[0][0]).toMatchObject({ date: '2026-10-26', inMonth: false });
    expect(rows[0][6]).toMatchObject({ date: '2026-11-01', inMonth: true });
    expect(rows.every((r) => r.length === 7)).toBe(true);
    const today = rows.flat().filter((c) => c.today);
    expect(today.map((c) => c.date)).toEqual(['2026-11-30']);
    expect(rows.flat().find((c) => c.date === '2026-11-29')!.past).toBe(true);
  });

  it('handles a leap year February that fits four weeks exactly', () => {
    const rows = monthCells('2027-02-01', {}, '2027-02-10'); // 1 February 2027 is a Monday, 28 days
    expect(rows).toHaveLength(4);
    expect(rows[3][6].date).toBe('2027-02-28');
    const leap = monthCells('2028-02-01', {}, '2028-02-10');
    expect(leap.flat().some((c) => c.date === '2028-02-29' && c.inMonth)).toBe(true);
  });

  it('shows at most three marks of a day and counts the rest', () => {
    const marks = { '2026-12-08': [1, 2, 3, 4, 5].map((n) => ({ text: String(n), tone: 'free' as const })) };
    const cell = monthCells('2026-12-01', marks, '2026-12-01').flat().find((c) => c.date === '2026-12-08')!;

    expect(cell.marks).toHaveLength(3);
    expect(cell.more).toBe(2);
  });
});
