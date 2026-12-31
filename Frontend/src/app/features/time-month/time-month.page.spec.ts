import { TestBed } from '@angular/core/testing';
import { StoreRegisterApi } from '../store-registers/store-register.api';
import { TimeMonthApi } from './time-month.api';
import { Stamp, absenceLabel, addMonths, axisOf, barOf, formatDuration, mergeDays, monthsOf, stampNotes, stampTimes, totals, weeksOf } from './time-month-models';
import { TimeMonthPage } from './time-month.page';

const day = { date: '2026-12-01', work: 7.5, travel: 1.25, break: 0.5, absence: 0, planned: false, issue: false };

const stamp: Stamp = {
  workLocation: 'F017', entryDate: '2026-12-01', entryTime: '08:59:53.1100000', exitDate: '2026-12-01', exitTime: '12:19:55.6670000',
  hours: 3.34, isTravel: false, autoClosed: false, source: 'Original',
};

const codes = vi.fn();

describe('time month', () => {
  beforeEach(() => {
    codes.mockReset().mockResolvedValue([]);
  });

  it('puts the stamps next to the paid day, without travel, and keeps days that only have stamps', () => {
    const days = mergeDays({ from: '2026-12-01', to: '2026-12-31', days: [day] }, [
      stamp,
      { ...stamp, hours: 1, isTravel: true },
      { ...stamp, entryDate: '2026-12-05' },
      { ...stamp, entryDate: '2027-01-01' },
    ]);
    expect(days.map((d) => [d.date, d.stamped, d.stamps.length, !!d.pay])).toEqual([
      ['2026-12-01', 3.34, 2, true],
      ['2026-12-05', 3.34, 1, false],
    ]);
  });

  it('marks stamps on a day that only counts as absence', () => {
    const absent = { ...day, work: 0, travel: 0, absence: 8, absenceType: 'URLAUB' };
    const month = { from: '2026-12-01', to: '2026-12-31', days: [absent] };
    expect(mergeDays(month, [stamp])[0].stampedWhileAbsent).toBe(true);
    expect(mergeDays(month, [])[0].stampedWhileAbsent).toBe(false);
    expect(absenceLabel('URLAUB')).toBe('Urlaub');
    expect(absenceLabel('SONDER')).toBe('SONDER');
  });

  it('says times over midnight, open stamps and where a stamp comes from', () => {
    expect(stampTimes(stamp)).toBe('08:59 – 12:19');
    expect(stampTimes({ ...stamp, entryDate: '2028-02-29', entryTime: '22:00:00', exitDate: '2028-03-01', exitTime: '06:00:00' })).toMatch(/^22:00 – 06:00 \(.*01\.03\.\)$/);
    expect(stampTimes({ ...stamp, exitDate: null, exitTime: null })).toBe('08:59 – offen');
    expect(stampNotes({ ...stamp, isTravel: true, autoClosed: true, source: 'Modified' })).toBe('Fahrt, automatisch geschlossen, bearbeitet');
    expect(stampNotes(stamp)).toBe('');
  });

  it('knows every month a salary period touches, also over the turn of the year', () => {
    expect(monthsOf('2026-12-01', '2026-12-31')).toEqual(['2026-12']);
    expect(monthsOf('2026-12-16', '2027-01-15')).toEqual(['2026-12', '2027-01']);
  });

  it('groups the days by ISO week, also over the turn of the year', () => {
    const days = ['2026-12-27', '2026-12-28', '2027-01-03', '2027-01-04'].map((date) => ({ ...day, date }));
    const weeks = weeksOf(mergeDays({ from: '2026-12-01', to: '2027-01-31', days }, []));
    expect(weeks.map((w) => [w.monday, w.label, w.days.length, w.paid])).toEqual([
      ['2026-12-21', 'KW 52', 1, 8.75],
      ['2026-12-28', 'KW 53', 2, 17.5],
      ['2027-01-04', 'KW 1', 1, 8.75],
    ]);
  });

  it('puts stamps on one axis that widens for early and late ones', () => {
    expect(axisOf([])).toMatchObject({ from: 7, to: 19 });
    const night = { ...stamp, entryTime: '18:00:00', exitDate: '2026-12-02', exitTime: '02:00:00' };
    const axis = axisOf([{ ...stamp, entryTime: '00:54:00' }, night]);
    expect(axis).toMatchObject({ from: 0, to: 24 });
    expect(axis.ticks.map((t) => t.hour)).toEqual([0, 4, 8, 12, 16, 20, 24]);
    expect(barOf(night, axis)).toEqual({ left: 75, width: 25 });
    expect(barOf({ ...stamp, exitDate: null, exitTime: null }, axis).width).toBe(0);
  });

  it('opens the stamps of a day', async () => {
    const api = { month: vi.fn().mockResolvedValue({ from: '2026-12-01', to: '2026-12-31', days: [{ ...day, issue: true }] }), stamps: vi.fn().mockResolvedValue([stamp]) };
    TestBed.configureTestingModule({ providers: [{ provide: TimeMonthApi, useValue: api }, { provide: StoreRegisterApi, useValue: { codes } }] });
    const fixture = TestBed.createComponent(TimeMonthPage);
    await fixture.whenStable();
    const page = fixture.nativeElement as HTMLElement;

    expect(page.querySelector('[data-testid="noticeable"]')!.textContent).toContain('01.12.');
    expect(page.querySelector('[data-testid="stamps-2026-12-01"]')).toBeNull();
    page.querySelector<HTMLButtonElement>('[data-testid="toggle-2026-12-01"]')!.click();
    await fixture.whenStable();
    expect(page.querySelector('[data-testid="stamps-2026-12-01"]')!.textContent).toContain('08:59 – 12:19');
  });

  it('keeps the paid hours when the stamps fail', async () => {
    const api = { month: vi.fn().mockResolvedValue({ from: '2026-12-01', to: '2026-12-31', days: [day] }), stamps: vi.fn().mockRejectedValue(new Error()) };
    TestBed.configureTestingModule({ providers: [{ provide: TimeMonthApi, useValue: api }, { provide: StoreRegisterApi, useValue: { codes } }] });
    const fixture = TestBed.createComponent(TimeMonthPage);
    await fixture.whenStable();
    const page = fixture.nativeElement as HTMLElement;

    expect(page.querySelector('[data-testid="stamps-failed"]')).not.toBeNull();
    expect(page.querySelector('[data-testid="total-work"]')!.textContent).toContain('7:30');
  });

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
    const api = { month: vi.fn().mockResolvedValue({ from: '2026-12-01', to: '2026-12-31', days: [day] }), stamps: vi.fn().mockResolvedValue([]) };
    TestBed.configureTestingModule({ providers: [{ provide: TimeMonthApi, useValue: api }, { provide: StoreRegisterApi, useValue: { codes } }] });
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

  it.each([
    { name: 'names the store behind a short code and keeps an unknown code', load: () => Promise.resolve([{ code: 'HO', storeNumber: '95', storeName: 'HeadOffice' }]), shown: ['HeadOffice', 'F017'] },
    { name: 'keeps the codes if the names cannot be loaded', load: () => Promise.reject(new Error('down')), shown: ['HO', 'F017'] },
  ])('$name', async ({ load, shown }) => {
    codes.mockImplementation(load);
    const api = { month: vi.fn().mockResolvedValue({ from: '2026-12-01', to: '2026-12-31', days: [day] }), stamps: vi.fn().mockResolvedValue([{ ...stamp, workLocation: 'HO' }, stamp]) };
    TestBed.configureTestingModule({ providers: [{ provide: TimeMonthApi, useValue: api }, { provide: StoreRegisterApi, useValue: { codes } }] });
    const fixture = TestBed.createComponent(TimeMonthPage);
    await fixture.whenStable();
    const page = fixture.nativeElement as HTMLElement;
    page.querySelector<HTMLButtonElement>('[data-testid="toggle-2026-12-01"]')!.click();
    await fixture.whenStable();
    const text = page.querySelector('[data-testid="stamps-2026-12-01"]')!.textContent!;
    for (const part of shown) {
      expect(text).toContain(part);
    }
  });
});
