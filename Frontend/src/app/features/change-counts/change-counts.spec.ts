import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ChangeCountApi, Count, CountForm, CountList, DENOMINATIONS, countProblem, differenceText, formatDay, formatEuro, parseAmount, parseRolls } from './change-count.api';
import { ChangeCountHistoryPage } from './change-count-history.page';
import { ChangeCountsPage } from './change-counts.page';

describe('change count helpers', () => {
  it('reads whole numbers of rolls, 0 included, and nothing else', () => {
    expect(parseRolls('0')).toBe(0);
    expect(parseRolls(' 12 ')).toBe(12);
    expect(parseRolls('10000')).toBe(10000);
    expect(parseRolls('10001')).toBeNull();
    expect(parseRolls('')).toBeNull();
    expect(parseRolls('-1')).toBeNull();
    expect(parseRolls('1,5')).toBeNull();
    expect(parseRolls('abc')).toBeNull();
  });

  it('reads an amount with comma or point and at most two decimals', () => {
    expect(parseAmount('120,50')).toBe(120.5);
    expect(parseAmount('120.5')).toBe(120.5);
    expect(parseAmount('0')).toBe(0);
    expect(parseAmount('1 000')).toBe(1000);
    expect(parseAmount('1,234')).toBeNull();
    expect(parseAmount('-1')).toBeNull();
    expect(parseAmount('')).toBeNull();
    expect(parseAmount('1000000.01')).toBeNull();
  });

  const full = (): Record<string, string> => Object.fromEntries(DENOMINATIONS.map((d) => [d.key, '5']));

  it('checks a form like the service: the store, every coin value and the other cash', () => {
    expect(countProblem('s1', full(), '120,50')).toBeNull();
    expect(countProblem('', full(), '1')).toContain('Filiale');
    expect(countProblem('s1', { ...full(), '50': '' }, '1')).toContain('0,50 €');
    expect(countProblem('s1', { ...full(), '1': 'x' }, '1')).toContain('0,01 €');
    expect(countProblem('s1', full(), '')).toContain('sonstige');
  });

  it('writes days, euros and differences for people', () => {
    expect(formatDay('2026-10-03')).toBe('03.10.2026');
    expect(formatDay(null)).toBe('');
    expect(formatEuro(120.5)).toContain('120,50');
    expect(differenceText({ key: '20', label: '0,20 €', previous: 5, current: 3 })).toBe('vorher 5, jetzt 3');
    expect(differenceText({ key: 'other', label: 'Sonstiges', previous: 120.5, current: 100 })).toContain('vorher 120,50');
  });
});

const register = (id: string, name: string, countedToday = false) => ({ id, name, countedToday, lastDay: null });

/** A store with one register (`<id>-r1`, "Kasse 1") unless told otherwise; the store counts as counted when it has registers and all are in. */
const store = (id: string, number: string, name: string, countedToday = false, registers = [register(`${id}-r1`, 'Kasse 1', countedToday)]) => ({
  id,
  number,
  name,
  countedToday: registers.length > 0 && registers.every((r) => r.countedToday),
  lastDay: null,
  registers,
});

const count = (patch: Partial<Count> = {}): Count => ({
  id: 'c1',
  storeId: 's1',
  storeNumber: '017',
  storeName: 'Augsburg',
  registerId: 's1-r1',
  registerName: 'Kasse 1',
  day: '2026-10-24',
  countedAt: '2026-10-24T08:30:00Z',
  countedBy: 'Erika Mustermann',
  rolls: Object.fromEntries(DENOMINATIONS.map((d) => [d.key, 5])),
  otherAmount: 120.5,
  hasDifference: false,
  differences: [],
  superseded: false,
  ...patch,
});

const settleOf = (fixture: ComponentFixture<unknown>) => async () => {
  for (let i = 0; i < 4; i++) {
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r));
  }
};

describe('ChangeCountsPage', () => {
  type Api = Record<'form' | 'submit', ReturnType<typeof vi.fn>>;
  let api: Api;
  let fixture: ComponentFixture<ChangeCountsPage>;
  let root: HTMLElement;

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const settle = () => settleOf(fixture)();
  const click = async (e: HTMLElement | null) => {
    e!.click();
    await settle();
  };
  const type = async (selector: string, value: string) => {
    const input = q<HTMLInputElement>(selector)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await settle();
  };
  const fillAll = async (rolls = '5') => {
    for (const d of DENOMINATIONS) {
      await type(`[data-testid="rolls-${d.key}"]`, rolls);
    }
    await type('[data-testid="other"]', '120,50');
  };

  const formOf = (stores = [store('s1', '017', 'Augsburg')]): CountForm => ({ today: '2026-10-24', stores });

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: ChangeCountApi, useValue: api }] });
    fixture = TestBed.createComponent(ChangeCountsPage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  beforeEach(() => {
    api = {
      form: vi.fn().mockResolvedValue(formOf()),
      submit: vi.fn().mockResolvedValue({ id: 'n1', day: '2026-10-24', countedAt: '2026-10-24T09:00:00Z', correction: false }),
    };
  });

  it('shows one field for every coin value and the other cash, and nothing of the history', async () => {
    await create();

    expect(DENOMINATIONS.every((d) => q(`[data-testid="rolls-${d.key}"]`))).toBe(true);
    expect(q('[data-testid="other"]')).not.toBeNull();
    expect(q('[data-testid="history-section"]')).toBeNull();
  });

  it('has the only store chosen from the start and says whether today is counted', async () => {
    api.form.mockResolvedValue(formOf([store('s1', '017', 'Augsburg', true)]));
    await create();

    expect(q<HTMLSelectElement>('[data-testid="form-store"]')!.value).toBe('s1');
    expect(q('[data-testid="today"] li')!.textContent).toContain('heute gezählt');
    expect(q('[data-testid="correction-hint"]')).not.toBeNull();
  });

  it('makes the person choose when there are several stores', async () => {
    api.form.mockResolvedValue(formOf([store('s1', '017', 'Augsburg'), store('s2', '018', 'München')]));
    await create();

    expect(root.querySelectorAll('[data-testid="form-store"] option').length).toBe(3); // the hint and both stores
    expect(q('[data-testid="count-form"]')).toBeNull(); // no register is shown before a store is chosen
  });

  it('shows each register of the store as a section of its own with its state', async () => {
    api.form.mockResolvedValue(formOf([store('s1', '017', 'Augsburg', false, [register('r1', 'Kasse 1', true), register('r2', 'Kasse 2')])]));
    await create();

    const sections = [...root.querySelectorAll<HTMLElement>('[data-testid="register-section"]')];
    expect(sections.map((x) => x.querySelector('h2')!.textContent)).toEqual(['Kasse 1', 'Kasse 2']);
    expect(sections.map((x) => x.querySelector('[data-testid="register-state"]')!.textContent!.trim())).toEqual(['heute gezählt', 'heute noch nicht gezählt']);
    expect(sections[0].querySelector('[data-testid="correction-hint"]')).not.toBeNull();
    expect(sections[1].querySelector('[data-testid="correction-hint"]')).toBeNull();
  });

  it('sends the register of the section that was submitted', async () => {
    api.form.mockResolvedValue(formOf([store('s1', '017', 'Augsburg', false, [register('r1', 'Kasse 1'), register('r2', 'Kasse 2')])]));
    await create();

    const second = root.querySelectorAll<HTMLElement>('[data-testid="register-section"]')[1];
    for (const d of DENOMINATIONS) {
      const input = second.querySelector<HTMLInputElement>(`[data-testid="rolls-${d.key}"]`)!;
      input.value = '3';
      input.dispatchEvent(new Event('input'));
    }
    const other = second.querySelector<HTMLInputElement>('[data-testid="other"]')!;
    other.value = '10';
    other.dispatchEvent(new Event('input'));
    await settle();
    second.querySelector<HTMLElement>('[data-testid="count-submit"]')!.click();
    await settle();

    expect(api.submit).toHaveBeenCalledWith('s1', 'r2', Object.fromEntries(DENOMINATIONS.map((d) => [d.key, 3])), 10);
  });

  it('blocks counting and says what to do when the store has no registers', async () => {
    api.form.mockResolvedValue(formOf([store('s1', '017', 'Augsburg', false, [])]));
    await create();

    expect(q('[data-testid="no-registers"]')!.textContent).toContain('Verwalten > Filialen');
    expect(q('[data-testid="count-form"]')).toBeNull();
  });

  it('says so when no store is known for the person', async () => {
    api.form.mockResolvedValue(formOf([]));
    await create();

    expect(q('[data-testid="no-stores"]')).not.toBeNull();
    expect(q('[data-testid="count-form"]')).toBeNull();
  });

  it('does not send a form with a missing value and says which one', async () => {
    await create();
    await type('[data-testid="rolls-200"]', '5');

    // the browser itself stops a form with an empty required field; the page checks again for what the browser lets through
    q('[data-testid="count-form"]')!.dispatchEvent(new Event('submit'));
    await settle();

    expect(api.submit).not.toHaveBeenCalled();
    expect(q('[data-testid="count-problem"]')!.textContent).toContain('1 €');
  });

  it('sends the numbers, thanks, empties the form and loads the state again', async () => {
    await create();
    await fillAll('4');

    await click(q('[data-testid="count-submit"]'));

    expect(api.submit).toHaveBeenCalledWith('s1', 's1-r1', Object.fromEntries(DENOMINATIONS.map((d) => [d.key, 4])), 120.5);
    expect(q('[data-testid="status"]')!.textContent).toContain('ist gespeichert');
    expect(q<HTMLInputElement>('[data-testid="rolls-200"]')!.value).toBe('');
    expect(api.form).toHaveBeenCalledTimes(2);
  });

  it('says that a second count of the day is a correction', async () => {
    api.submit.mockResolvedValue({ id: 'n2', day: '2026-10-24', countedAt: '2026-10-24T09:00:00Z', correction: true });
    await create();
    await fillAll();

    await click(q('[data-testid="count-submit"]'));

    expect(q('[data-testid="status"]')!.textContent).toContain('Korrektur');
  });

  it('keeps what was typed when the service refuses and shows its message', async () => {
    api.submit.mockRejectedValue({ status: 403, error: { success: false, message: 'Dafür fehlt die Berechtigung.' } });
    await create();
    await fillAll();

    await click(q('[data-testid="count-submit"]'));

    expect(q('[data-testid="error"]')).not.toBeNull();
    expect(q<HTMLInputElement>('[data-testid="rolls-200"]')!.value).toBe('5');
  });
});

describe('ChangeCountHistoryPage', () => {
  type Api = Record<'list', ReturnType<typeof vi.fn>>;
  let api: Api;
  let fixture: ComponentFixture<ChangeCountHistoryPage>;
  let root: HTMLElement;

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const all = (s: string) => [...root.querySelectorAll<HTMLElement>(s)];
  const settle = () => settleOf(fixture)();

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: ChangeCountApi, useValue: api }] });
    fixture = TestBed.createComponent(ChangeCountHistoryPage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  beforeEach(() => {
    const list: CountList = {
      today: '2026-10-24',
      stores: [store('s1', '017', 'Augsburg', true), store('s2', '018', 'München')],
      items: [
        count({ id: 'c3', hasDifference: true, differences: [{ key: '20', label: '0,20 €', previous: 5, current: 3 }], rolls: { ...count().rolls, '20': 3 } }),
        count({ id: 'c2', countedAt: '2026-10-24T07:00:00Z', superseded: true }),
        count({ id: 'c1', day: '2026-10-23' }),
      ],
    };
    api = { list: vi.fn().mockResolvedValue(list) };
  });

  it('shows the counts with the differences marked, the replaced count muted, and who has not counted today', async () => {
    await create();

    expect(q('[data-testid="form"]')).toBeNull();
    const rows = all('[data-testid="count-row"]');
    expect(rows.length).toBe(3);
    expect(rows[0].getAttribute('data-difference')).toBe('true');
    expect(rows[0].querySelector('[data-differs="true"]')!.getAttribute('title')).toBe('vorher 5, jetzt 3');
    expect(rows[0].querySelectorAll('[data-differs="true"]').length).toBe(1);
    expect(rows[0].querySelector('[data-testid="count-state"]')!.textContent).toContain('Abweichung');
    expect(rows[1].getAttribute('data-superseded')).toBe('true');
    expect(rows[1].querySelector('[data-testid="count-state"]')!.textContent).toContain('ersetzt');
    expect(rows[2].querySelector('[data-testid="count-state"]')!.textContent).toContain('ohne Abweichung');
    expect(q('[data-testid="missing-total"]')!.textContent).toContain('1');
    expect(q('[data-testid="missing-list"]')!.textContent).toContain('018 München');
    expect(q('[data-testid="difference-total"]')!.textContent).toContain('1'); // the replaced count is not counted again
  });

  it('shows the register of a count, and "ohne Kasse (Altbestand)" for one from before', async () => {
    api.list.mockResolvedValue({ today: '2026-10-24', stores: [store('s1', '017', 'Augsburg')], items: [count({ id: 'a' }), count({ id: 'b', registerId: null, registerName: null })] });
    await create();

    expect(all('[data-testid="count-register"]').map((x) => x.textContent!.trim())).toEqual(['Kasse 1', 'ohne Kasse (Altbestand)']);
  });

  it('filters by register of the chosen store', async () => {
    const two = store('s1', '017', 'Augsburg', false, [register('r1', 'Kasse 1'), register('r2', 'Kasse 2', true)]);
    api.list.mockResolvedValue({ today: '2026-10-24', stores: [two], items: [count({ id: 'a', registerId: 'r1', registerName: 'Kasse 1' }), count({ id: 'b', registerId: 'r2', registerName: 'Kasse 2' })] });
    await create();
    expect(q<HTMLSelectElement>('[data-testid="filter-register"]')!.disabled).toBe(true);
    expect(q('[data-testid="missing-list"]')!.textContent).toContain('(Kasse 1)');

    const select = q<HTMLSelectElement>('[data-testid="filter-store"]')!;
    select.value = 's1';
    select.dispatchEvent(new Event('change'));
    await settle();
    const registerSelect = q<HTMLSelectElement>('[data-testid="filter-register"]')!;
    expect(registerSelect.disabled).toBe(false);
    registerSelect.value = 'r2';
    registerSelect.dispatchEvent(new Event('change'));
    await settle();

    expect(all('[data-testid="count-row"]')).toHaveLength(1);
    expect(all('[data-testid="count-register"]')[0].textContent).toContain('Kasse 2');
  });

  it('asks again when the filter changes', async () => {
    await create();

    const select = q<HTMLSelectElement>('[data-testid="filter-store"]')!;
    select.value = 's2';
    select.dispatchEvent(new Event('change'));
    await settle();

    expect(api.list).toHaveBeenLastCalledWith({ storeId: 's2', from: '', to: '' });
  });

  it('says so when there are no counts in the period', async () => {
    api.list.mockResolvedValue({ today: '2026-10-24', stores: [store('s1', '017', 'Augsburg', true)], items: [] });
    await create();

    expect(q('[data-testid="no-items"]')).not.toBeNull();
  });

  it('shows the message of the service when it refuses', async () => {
    api.list.mockRejectedValue({ status: 403, error: { success: false, message: 'Dafür fehlt die Berechtigung.' } });
    await create();

    expect(q('[data-testid="error"]')).not.toBeNull();
    expect(q('[data-testid="history-section"]')).toBeNull();
  });
});
