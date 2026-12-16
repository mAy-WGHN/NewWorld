import { ComponentFixture, TestBed } from '@angular/core/testing';
import { currentMonth, shiftMonth } from '../it-check/it-check.api';
import { ExpenseListsPage } from './expense-lists.page';
import { ExpenseStatisticView } from './expense-statistic.view';
import { ExpenseApi, ExpenseForm, ExpenseLists, ExpenseMonth, ExpenseOption, ExpenseStatistics, amountInput, expenseProblem, formatAmount, optionNameProblem, parseAmount } from './expense.api';
import { ExpensesPage } from './expenses.page';

describe('expense helpers', () => {
  it('reads an amount with a comma or a point, with at most two decimals and more than 0', () => {
    expect(parseAmount('12,50')).toBe(12.5);
    expect(parseAmount('12.5')).toBe(12.5);
    expect(parseAmount('7')).toBe(7);
    expect(parseAmount(' 0,05 ')).toBe(0.05);
    expect(parseAmount('1.234,50')).toBe(1234.5);
    expect(parseAmount('1.234')).toBe(1234); // a point and three digits are a thousands separator
    expect(parseAmount('1000000')).toBe(1_000_000);
  });

  it('refuses what is not a usable amount', () => {
    for (const text of ['', ' ', '0', '0,00', '-5', 'abc', '1,234', '12,5,0', '1000000,01', '5 €', '1e3']) {
      expect(parseAmount(text), text).toBeNull();
    }
  });

  it('keeps only digits and one decimal sign while typing', () => {
    expect(amountInput('12a3')).toBe('123');
    expect(amountInput('12.5')).toBe('12,5');
    expect(amountInput('1,2,3')).toBe('1,23');
    expect(amountInput('12,345')).toBe('12,34');
    expect(amountInput('-5 €')).toBe('5');
    expect(amountInput('')).toBe('');
  });

  it('shows an amount in the german format with the currency', () => {
    expect(formatAmount(1234.5, 'EUR')).toBe('1.234,50 EUR');
    expect(formatAmount(0.05, 'CHF')).toBe('0,05 CHF');
  });

  const ok = { date: '2026-12-10', description: 'Taxi', categoryId: 'c1', amount: '12,50', currencyId: 'u1' };

  it('checks the form like the service, one problem at a time in the order of the form', () => {
    expect(expenseProblem(ok, '2026-12-11')).toBeNull();
    expect(expenseProblem({ ...ok, date: '2026-12-11' }, '2026-12-11')).toBeNull();
    expect(expenseProblem({ ...ok, date: '' }, '2026-12-11')).toContain('Datum');
    expect(expenseProblem({ ...ok, date: '2026-12-12' }, '2026-12-11')).toContain('Zukunft');
    expect(expenseProblem({ ...ok, description: '  ' }, '2026-12-11')).toContain('beschreiben');
    expect(expenseProblem({ ...ok, description: 'x'.repeat(501) }, '2026-12-11')).toContain('500');
    expect(expenseProblem({ ...ok, categoryId: '' }, '2026-12-11')).toContain('Art der Ausgabe');
    expect(expenseProblem({ ...ok, amount: '' }, '2026-12-11')).toContain('Betrag');
    expect(expenseProblem({ ...ok, amount: '0' }, '2026-12-11')).toContain('größer als 0');
    expect(expenseProblem({ ...ok, currencyId: '' }, '2026-12-11')).toContain('Währung');
  });

  it('checks the name of a list entry', () => {
    expect(optionNameProblem('Taxi')).toBeNull();
    expect(optionNameProblem('  ')).toContain('Namen');
    expect(optionNameProblem('x'.repeat(101))).toContain('100');
  });
});

const option = (id: string, name: string, active = true): ExpenseOption => ({ id, name, active, sortOrder: 1 });

const settleOf = (fixture: ComponentFixture<unknown>) => async () => {
  for (let i = 0; i < 4; i++) {
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r));
  }
};

describe('ExpensesPage', () => {
  let api: Record<'form' | 'month' | 'create' | 'remove' | 'report', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<ExpensesPage>;
  let root: HTMLElement;

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const settle = () => settleOf(fixture)();
  const form: ExpenseForm = { today: '2026-12-11', categories: [option('c1', 'Taxi'), option('c2', 'Übernachtung')], currencies: [option('u1', 'EUR'), option('u2', 'USD')] };
  const entry = (id: string, amount: number, currency: string) => ({ id, date: '2026-12-10', description: 'Taxi zum Kunden', categoryId: 'c1', category: 'Taxi', amount, currencyId: 'u1', currency, createdAt: '2026-12-10T10:00:00Z' });
  const monthOf = (items: ReturnType<typeof entry>[] = []): ExpenseMonth => ({
    month: currentMonth(),
    monthName: 'Dezember 2026',
    items,
    totals: [...new Set(items.map((i) => i.currency))].map((c) => ({ currency: c, total: items.filter((i) => i.currency === c).reduce((s, i) => s + i.amount, 0), count: items.filter((i) => i.currency === c).length })),
  });

  const type = async (testId: string, value: string, event = 'input') => {
    const el = q<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>(`[data-testid="${testId}"]`)!;
    el.value = value;
    el.dispatchEvent(new Event(event));
    await settle();
  };
  const fill = async () => {
    await type('form-description', 'Taxi zum Kunden');
    await type('form-category', 'c1', 'change');
    await type('form-amount', '12,5');
  };

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: ExpenseApi, useValue: api }] });
    fixture = TestBed.createComponent(ExpensesPage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  beforeEach(() => {
    api = {
      form: vi.fn().mockResolvedValue(form),
      month: vi.fn().mockResolvedValue(monthOf()),
      create: vi.fn().mockResolvedValue(entry('e1', 12.5, 'EUR')),
      remove: vi.fn().mockResolvedValue(undefined),
      report: vi.fn().mockResolvedValue(new Blob(['%PDF'])),
    };
  });

  it('shows the form with today, the first currency and the lists of the Head Office', async () => {
    await create();

    expect(q<HTMLInputElement>('[data-testid="form-date"]')!.value).toBe('2026-12-11');
    expect(q<HTMLInputElement>('[data-testid="form-date"]')!.max).toBe('2026-12-11');
    expect([...root.querySelectorAll('[data-testid="form-category"] option')].map((o) => o.textContent!.trim())).toEqual(['Art wählen', 'Taxi', 'Übernachtung']);
    expect(q<HTMLSelectElement>('[data-testid="form-currency"]')!.value).toBe('u1');
    expect(q('[data-testid="form-description"]')!.tagName).toBe('TEXTAREA');
    expect(q('[data-testid="empty"]')).not.toBeNull();
  });

  it('keeps everything but digits and a decimal sign out of the amount', async () => {
    await create();

    await type('form-amount', '12abc,5x');

    expect(q<HTMLInputElement>('[data-testid="form-amount"]')!.value).toBe('12,5');
  });

  it('refuses an incomplete form without asking the service', async () => {
    await create();

    q('[data-testid="expense-form"]')!.dispatchEvent(new Event('submit'));
    await settle();

    expect(api.create).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('beschreiben');
  });

  it('saves an expense, shows its month and keeps date and currency for the next one', async () => {
    api.month.mockResolvedValueOnce(monthOf()).mockResolvedValue(monthOf([entry('e1', 12.5, 'EUR')]));
    await create();
    await fill();

    q<HTMLButtonElement>('[data-testid="form-submit"]')!.click();
    await settle();

    expect(api.create).toHaveBeenCalledWith({ date: '2026-12-11', description: 'Taxi zum Kunden', categoryId: 'c1', amount: '12,5', currencyId: 'u1' });
    expect(q('[data-testid="status"]')!.textContent).toContain('gespeichert');
    expect(q<HTMLTextAreaElement>('[data-testid="form-description"]')!.value).toBe('');
    expect(q<HTMLInputElement>('[data-testid="form-amount"]')!.value).toBe('');
    expect(q<HTMLInputElement>('[data-testid="form-date"]')!.value).toBe('2026-12-11');
    expect(root.querySelectorAll('[data-testid="entry"]').length).toBe(1);
  });

  it('adds the month up per currency', async () => {
    api.month.mockResolvedValue(monthOf([entry('e1', 12.5, 'EUR'), entry('e2', 7.5, 'EUR'), entry('e3', 80, 'USD')]));
    await create();

    expect([...root.querySelectorAll('[data-testid="total"]')].map((x) => x.textContent!.trim())).toEqual(['20,00 EUR', '80,00 USD']);
    expect([...root.querySelectorAll('[data-testid="entry-amount"]')].map((x) => x.textContent!.trim())).toEqual(['12,50 EUR', '7,50 EUR', '80,00 USD']);
  });

  it('says what the service refused and keeps the input', async () => {
    api.create.mockRejectedValue({ status: 422, error: { success: false, message: 'Validierung fehlgeschlagen.', errors: [{ field: 'categoryId', message: 'Diese Art der Ausgabe gibt es nicht (mehr). Bitte eine andere wählen.' }] } });
    await create();
    await fill();

    q<HTMLButtonElement>('[data-testid="form-submit"]')!.click();
    await settle();

    expect(q('[data-testid="error"]')).not.toBeNull();
    expect(q<HTMLInputElement>('[data-testid="form-amount"]')!.value).toBe('12,5');
  });

  it('deletes an entry only after the question', async () => {
    api.month.mockResolvedValue(monthOf([entry('e1', 12.5, 'EUR')]));
    await create();

    q<HTMLButtonElement>('[data-action="remove"]')!.click();
    await settle();
    expect(api.remove).not.toHaveBeenCalled();
    q<HTMLButtonElement>('[data-action="cancel-delete"]')!.click();
    await settle();
    expect(api.remove).not.toHaveBeenCalled();

    q<HTMLButtonElement>('[data-action="remove"]')!.click();
    await settle();
    q<HTMLButtonElement>('[data-action="delete"]')!.click();
    await settle();

    expect(api.remove).toHaveBeenCalledWith('e1');
  });

  it('goes back to the month before and never to one that has not begun', async () => {
    await create();
    expect(q<HTMLButtonElement>('[data-action="next-month"]')!.disabled).toBe(true);

    q<HTMLButtonElement>('[data-action="prev-month"]')!.click();
    await settle();

    expect(api.month).toHaveBeenLastCalledWith(shiftMonth(currentMonth(), -1));
    expect(q<HTMLButtonElement>('[data-action="next-month"]')!.disabled).toBe(false);
  });

  it('exports the shown month as a PDF', async () => {
    const createObjectURL = vi.fn().mockReturnValue('blob:x');
    vi.stubGlobal('URL', Object.assign(URL, { createObjectURL, revokeObjectURL: vi.fn() }));
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
    await create();

    q<HTMLButtonElement>('[data-action="export"]')!.click();
    await settle();

    expect(api.report).toHaveBeenCalledWith(currentMonth());
    expect(createObjectURL).toHaveBeenCalled();
    expect(click).toHaveBeenCalled();
    click.mockRestore();
  });

  it('tells when no kind of expense exists yet', async () => {
    api.form.mockResolvedValue({ ...form, categories: [] });
    await create();

    expect(q('[data-testid="no-categories"]')).not.toBeNull();
  });
});

describe('ExpenseListsPage', () => {
  let api: Record<'lists' | 'createOption' | 'updateOption' | 'costCenters' | 'setCostCenter', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<ExpenseListsPage>;
  let root: HTMLElement;

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const section = (kind: string) => root.querySelector<HTMLElement>(`[data-kind="${kind}"]`)!;
  const settle = () => settleOf(fixture)();
  const lists: ExpenseLists = { categories: [option('c1', 'Taxi'), option('c2', 'Maut', false)], currencies: [option('u1', 'EUR')] };

  beforeEach(async () => {
    api = {
      lists: vi.fn().mockResolvedValue(lists),
      createOption: vi.fn().mockResolvedValue(option('n', 'Neu')),
      updateOption: vi.fn().mockResolvedValue(option('c1', 'Taxi')),
      costCenters: vi.fn().mockResolvedValue([
        { employeeId: 'p1', name: 'Anna Springer', personnelNumber: '10044', costCenter: 'KST-4711' },
        { employeeId: 'p2', name: 'Ben Bezirk', personnelNumber: '10052', costCenter: null },
      ]),
      setCostCenter: vi.fn().mockImplementation((id: string, costCenter: string) => Promise.resolve({ employeeId: id, name: 'Ben Bezirk', personnelNumber: '10052', costCenter: costCenter || null })),
    };
    TestBed.configureTestingModule({ providers: [{ provide: ExpenseApi, useValue: api }] });
    fixture = TestBed.createComponent(ExpenseListsPage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  });

  it('shows both lists with inactive entries marked', () => {
    expect([...section('categories').querySelectorAll('[data-testid="entry-name"]')].map((x) => x.textContent)).toEqual(['Taxi', 'Maut']);
    expect([...section('categories').querySelectorAll('[data-testid="entry-status"]')].map((x) => x.textContent!.trim())).toEqual(['Aktiv', 'Deaktiviert']);
    expect(section('currencies').querySelectorAll('[data-testid="entry"]').length).toBe(1);
  });

  it('adds an entry to the list it was typed in', async () => {
    const input = section('currencies').querySelector<HTMLInputElement>('[data-testid="add-name"]')!;
    input.value = 'chf';
    input.dispatchEvent(new Event('input'));
    section('currencies').querySelector<HTMLButtonElement>('[data-testid="add-submit"]')!.click();
    await settle();

    expect(api.createOption).toHaveBeenCalledWith('currencies', 'chf');
    expect(q('[data-testid="status"]')!.textContent).toContain('angelegt');
  });

  it('does not send an empty name', async () => {
    section('categories').querySelector('[data-testid="add-form"]')!.dispatchEvent(new Event('submit'));
    await settle();

    expect(api.createOption).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')).not.toBeNull();
  });

  it('deactivates and activates again instead of deleting', async () => {
    const [taxi, maut] = [...section('categories').querySelectorAll<HTMLElement>('[data-testid="entry"]')];
    taxi.querySelector<HTMLButtonElement>('[data-action="toggle"]')!.click();
    await settle();
    maut.querySelector<HTMLButtonElement>('[data-action="toggle"]')!.click();
    await settle();

    expect(api.updateOption).toHaveBeenNthCalledWith(1, 'categories', 'c1', { active: false });
    expect(api.updateOption).toHaveBeenNthCalledWith(2, 'categories', 'c2', { active: true });
    expect(root.querySelector('[data-action="delete"]')).toBeNull();
  });

  it('renames an entry', async () => {
    section('categories').querySelector<HTMLButtonElement>('[data-action="rename"]')!.click();
    await settle();
    const input = q<HTMLInputElement>('[data-testid="rename-name"]')!;
    expect(input.value).toBe('Taxi');
    input.value = 'Taxi / Uber';
    input.dispatchEvent(new Event('input'));
    q<HTMLButtonElement>('[data-testid="rename-save"]')!.click();
    await settle();

    expect(api.updateOption).toHaveBeenCalledWith('categories', 'c1', { name: 'Taxi / Uber' });
  });

  it('lists the people who may enter expenses with their cost center', () => {
    const rows = [...root.querySelectorAll('[data-testid="cost-center-row"]')];
    expect(rows.map((r) => r.querySelector('[data-testid="cost-center-name"]')!.textContent)).toEqual(['Anna Springer', 'Ben Bezirk']);
    expect(rows.map((r) => r.querySelector<HTMLInputElement>('[data-testid="cost-center-input"]')!.value)).toEqual(['KST-4711', '']);
  });

  it('saves the cost center of one person', async () => {
    const row = q('[data-employee="p2"]')!;
    const input = row.querySelector<HTMLInputElement>('[data-testid="cost-center-input"]')!;
    input.value = '4711';
    input.dispatchEvent(new Event('input'));
    row.querySelector<HTMLButtonElement>('[data-testid="cost-center-save"]')!.click();
    await settle();

    expect(api.setCostCenter).toHaveBeenCalledWith('p2', '4711');
  });

  it('does not send a cost center that is too long', async () => {
    const row = q('[data-employee="p1"]')!;
    const input = row.querySelector<HTMLInputElement>('[data-testid="cost-center-input"]')!;
    input.value = '12345678901';
    input.dispatchEvent(new Event('input'));
    row.querySelector<HTMLButtonElement>('[data-testid="cost-center-save"]')!.click();
    await settle();

    expect(api.setCostCenter).not.toHaveBeenCalled();
    expect(root.textContent).toContain('höchstens 10 Zeichen');
  });
});

describe('ExpenseStatisticView', () => {
  let api: Record<'statistics' | 'personReport' | 'personExport', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<ExpenseStatisticView>;
  let root: HTMLElement;

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const settle = () => settleOf(fixture)();
  const stat: ExpenseStatistics = {
    month: currentMonth(),
    monthName: 'Dezember 2026',
    people: [
      { employeeId: 'p1', name: 'Anna Springer', personnelNumber: '10044', costCenter: 'KST-4711', count: 3, totals: [{ currency: 'EUR', total: 20, count: 2 }, { currency: 'USD', total: 80, count: 1 }] },
      { employeeId: 'p2', name: 'Ben Bezirk', personnelNumber: '10052', costCenter: null, count: 1, totals: [{ currency: 'EUR', total: 5.5, count: 1 }] },
    ],
    totals: [{ currency: 'EUR', total: 25.5, count: 3 }, { currency: 'USD', total: 80, count: 1 }],
  };

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: ExpenseApi, useValue: api }] });
    fixture = TestBed.createComponent(ExpenseStatisticView);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  beforeEach(() => {
    api = {
      statistics: vi.fn().mockResolvedValue(stat),
      personReport: vi.fn().mockResolvedValue(new Blob(['%PDF'])),
      personExport: vi.fn().mockResolvedValue(new Blob(['PK'])),
    };
    vi.stubGlobal('URL', Object.assign(URL, { createObjectURL: vi.fn().mockReturnValue('blob:x'), revokeObjectURL: vi.fn() }));
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
  });

  it('lists every person of the month with the sums per currency and the sums of all', async () => {
    await create();

    expect([...root.querySelectorAll('[data-testid="person-name"]')].map((x) => x.textContent!.trim())).toEqual(['Anna Springer', 'Ben Bezirk']);
    expect([...root.querySelectorAll('[data-testid="person-totals"]')].map((x) => x.textContent!.trim())).toEqual(['20,00 EUR, 80,00 USD', '5,50 EUR']);
    expect([...root.querySelectorAll('[data-testid="total"]')].map((x) => x.textContent!.trim())).toEqual(['25,50 EUR', '80,00 USD']);
    expect(q('[data-testid="people"]')!.textContent!.trim()).toBe('2');
    expect([...root.querySelectorAll('[data-testid="person-cost-center"]')].map((x) => x.textContent!.trim())).toEqual(['KST-4711', '–']);
  });

  it('says so when nobody has expenses in the month', async () => {
    api.statistics.mockResolvedValue({ ...stat, people: [], totals: [] });
    await create();

    expect(q('[data-testid="empty"]')).not.toBeNull();
    expect(q('[data-testid="people-table"]')).toBeNull();
  });

  it('loads the statement of one person as a PDF and as an Excel file for the shown month', async () => {
    await create();
    const row = q('[data-employee="p2"]')!;

    row.querySelector<HTMLButtonElement>('[data-action="pdf"]')!.click();
    await settle();
    row.querySelector<HTMLButtonElement>('[data-action="excel"]')!.click();
    await settle();

    expect(api.personReport).toHaveBeenCalledWith('p2', currentMonth());
    expect(api.personExport).toHaveBeenCalledWith('p2', currentMonth());
  });

  it('goes back to earlier months and never to one that has not begun', async () => {
    await create();
    expect(q<HTMLButtonElement>('[data-action="next"]')!.disabled).toBe(true);

    q<HTMLButtonElement>('[data-action="previous"]')!.click();
    await settle();

    expect(api.statistics).toHaveBeenLastCalledWith(shiftMonth(currentMonth(), -1));
    expect(q<HTMLButtonElement>('[data-action="next"]')!.disabled).toBe(false);
  });

  it('shows the error when the service refuses', async () => {
    api.statistics.mockRejectedValue({ status: 403, error: { success: false, message: 'Keine Berechtigung.', errors: [] } });
    await create();

    expect(q('[data-testid="error"]')).not.toBeNull();
  });
});

describe('Spesenabrechnung on the start page', () => {
  it('has a chip for those who may enter expenses', async () => {
    const { HOME_CARDS } = await import('../home/home-cards');
    const chip = HOME_CARDS.flatMap((c) => c.chips).find((c) => c.path === '/expenses');

    expect(chip?.label).toBe('Spesenabrechnung');
    expect(chip?.requires).toEqual(['expense:submit']);
  });
});
