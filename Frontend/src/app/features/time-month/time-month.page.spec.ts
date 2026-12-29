import { TestBed } from '@angular/core/testing';
import { TimeMonthApi } from './time-month.api';
import { addMonths, formatDuration, totals } from './time-month-models';
import { TimeMonthPage } from './time-month.page';

const day = { date: '2026-12-01', work: 7.5, travel: 1.25, break: 0.5, absence: 0, planned: false, issue: false };

describe('time month', () => {
  it('formats and adds up hours', () => {
    expect(formatDuration(7.5)).toBe('7:30');
    expect(formatDuration(0)).toBe('–');
    expect(totals([day, { ...day, date: '2026-12-02' }])).toEqual({ work: 15, travel: 2.5, break: 1, absence: 0 });
  });

  it('moves over the turn of the year', () => {
    expect(addMonths('2026-01', -1)).toBe('2025-12');
    expect(addMonths('2026-12', 1)).toBe('2027-01');
  });

  it('shows the days with their totals and asks again for another month', async () => {
    const api = { month: vi.fn().mockResolvedValue({ from: '2026-12-01', to: '2026-12-31', days: [day] }) };
    TestBed.configureTestingModule({ providers: [{ provide: TimeMonthApi, useValue: api }] });
    const fixture = TestBed.createComponent(TimeMonthPage);
    await fixture.whenStable();

    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('[data-testid="total-work"]')!.textContent).toContain('7:30');
    expect(page.querySelector('[data-testid="total-travel"]')!.textContent).toContain('1:15');
    expect(page.querySelector<HTMLButtonElement>('[data-testid="next"]')!.disabled).toBe(true);

    page.querySelector<HTMLButtonElement>('[data-testid="previous"]')!.click();
    await fixture.whenStable();
    expect(api.month).toHaveBeenCalledTimes(2);
  });
});
