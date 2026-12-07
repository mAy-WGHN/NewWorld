import { ComponentFixture, TestBed } from '@angular/core/testing';
import { LOTTERY_FIELDS, LotteryForm, LotteryStock, LotteryStockApi, LotteryStockList, lotteryProblem, lotteryValues, parseField, parseTickets } from './lottery-stock.api';
import { LotteryStockHistoryPage } from './lottery-stock-history.page';
import { LotteryStocksPage } from './lottery-stocks.page';

const full = (tickets = '5', amount = '12,50'): Record<string, string> => Object.fromEntries(LOTTERY_FIELDS.map((f) => [f.key, f.kind === 'tickets' ? tickets : amount]));

describe('lottery stock helpers', () => {
  it('has tickets and terminal sales for eight games and the two cash amounts, in the order of the form', () => {
    expect(LOTTERY_FIELDS.length).toBe(18);
    expect(LOTTERY_FIELDS.slice(0, 8).every((f) => f.kind === 'tickets' && f.hint === 'Anzahl der Lose')).toBe(true);
    expect(LOTTERY_FIELDS[8].label).toBe('Losverkauf Terminal Bayernlos in €');
    expect(LOTTERY_FIELDS[16].key).toBe('cash.lottery');
    expect(LOTTERY_FIELDS[17].key).toBe('cash.zreport');
    expect(new Set(LOTTERY_FIELDS.map((f) => f.key)).size).toBe(18);
  });

  it('reads tickets as whole numbers and amounts with at most two decimals', () => {
    expect(parseTickets('0')).toBe(0);
    expect(parseTickets(' 12 ')).toBe(12);
    expect(parseTickets('100000')).toBe(100000);
    expect(parseTickets('100001')).toBeNull();
    expect(parseTickets('1,5')).toBeNull();
    expect(parseTickets('')).toBeNull();
    expect(parseField(LOTTERY_FIELDS[0], '3')).toBe(3);
    expect(parseField(LOTTERY_FIELDS[8], '12,50')).toBe(12.5);
    expect(parseField(LOTTERY_FIELDS[8], '1,234')).toBeNull();
  });

  it('checks a form like the service: the store and every field', () => {
    expect(lotteryProblem('s1', full())).toBeNull();
    expect(lotteryProblem('', full())).toContain('Filiale');
    expect(lotteryProblem('s1', { ...full(), 'tickets.magic7': '' })).toContain('MAGIC 7');
    expect(lotteryProblem('s1', { ...full(), 'sales.diridari': 'x' })).toContain('diridari');
    expect(lotteryProblem('s1', { ...full(), 'cash.zreport': '' })).toContain('Z-Bericht');
  });

  it('hands over the numbers of a complete form by key', () => {
    const values = lotteryValues(full('3', '1,5'));
    expect(values['tickets.bayernlos']).toBe(3);
    expect(values['sales.bayernlos']).toBe(1.5);
    expect(Object.keys(values).length).toBe(18);
  });
});

const store = (id: string, number: string, name: string, countedToday = false) => ({ id, number, name, countedToday, lastDay: null });

const settleOf = (fixture: ComponentFixture<unknown>) => async () => {
  for (let i = 0; i < 4; i++) {
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r));
  }
};

describe('LotteryStocksPage', () => {
  let api: Record<'form' | 'submit', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<LotteryStocksPage>;
  let root: HTMLElement;

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const settle = () => settleOf(fixture)();
  const fillAll = async () => {
    for (const f of LOTTERY_FIELDS) {
      const input = q<HTMLInputElement>(`[data-testid="field-${f.key}"]`)!;
      input.value = f.kind === 'tickets' ? '4' : '9,90';
      input.dispatchEvent(new Event('input'));
    }
    await settle();
  };
  const formOf = (stores = [store('s1', '017', 'Augsburg')]): LotteryForm => ({ today: '2026-10-24', stores });

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: LotteryStockApi, useValue: api }] });
    fixture = TestBed.createComponent(LotteryStocksPage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  beforeEach(() => {
    api = {
      form: vi.fn().mockResolvedValue(formOf()),
      submit: vi.fn().mockResolvedValue({ id: 'n1', day: '2026-10-24', countedAt: '2026-10-24T09:00:00Z', correction: false }),
    };
  });

  it('shows one field for every value and nothing of the history', async () => {
    await create();

    expect(LOTTERY_FIELDS.every((f) => q(`[data-testid="field-${f.key}"]`))).toBe(true);
    expect(q('[data-testid="lottery-history-section"]')).toBeNull();
  });

  it('has the only store chosen from the start and says whether today is in', async () => {
    api.form.mockResolvedValue(formOf([store('s1', '017', 'Augsburg', true)]));
    await create();

    expect(q<HTMLSelectElement>('[data-testid="form-store"]')!.value).toBe('s1');
    expect(q('[data-testid="today"] li')!.textContent).toContain('heute erfasst');
    expect(q('[data-testid="correction-hint"]')).not.toBeNull();
  });

  it('makes the person choose among several stores and shows the placeholder first', async () => {
    api.form.mockResolvedValue(formOf([store('s1', '017', 'Augsburg'), store('s2', '018', 'München')]));
    await create();

    const select = q<HTMLSelectElement>('[data-testid="form-store"]')!;
    expect(select.value).toBe('');
    expect(select.selectedOptions[0].disabled).toBe(true);
  });

  it('refuses an incomplete form before it asks the service', async () => {
    await create();

    q('[data-testid="lottery-form"]')!.dispatchEvent(new Event('submit'));
    await settle();

    expect(api.submit).not.toHaveBeenCalled();
    expect(q('[data-testid="lottery-problem"]')).not.toBeNull();
  });

  it('sends the numbers and says thanks, then empties the form', async () => {
    await create();
    await fillAll();

    q('[data-testid="lottery-form"]')!.dispatchEvent(new Event('submit'));
    await settle();

    expect(api.submit).toHaveBeenCalledTimes(1);
    const [storeId, values] = api.submit.mock.calls[0] as [string, Record<string, number>];
    expect(storeId).toBe('s1');
    expect(values['tickets.bayernlos']).toBe(4);
    expect(values['cash.lottery']).toBe(9.9);
    expect(q('[data-testid="status"]')!.textContent).toContain('Losbestand');
    expect(q<HTMLInputElement>('[data-testid="field-tickets.bayernlos"]')!.value).toBe('');
  });

  it('says it was a correction when the service says so', async () => {
    api.submit.mockResolvedValue({ id: 'n2', day: '2026-10-24', countedAt: '2026-10-24T10:00:00Z', correction: true });
    await create();
    await fillAll();

    q('[data-testid="lottery-form"]')!.dispatchEvent(new Event('submit'));
    await settle();

    expect(q('[data-testid="status"]')!.textContent).toContain('Korrektur');
  });
});

describe('LotteryStockHistoryPage', () => {
  let api: { list: ReturnType<typeof vi.fn> };
  let fixture: ComponentFixture<LotteryStockHistoryPage>;
  let root: HTMLElement;

  const entry = (patch: Partial<LotteryStock> = {}): LotteryStock => ({
    id: 'c1',
    storeId: 's1',
    storeNumber: '017',
    storeName: 'Augsburg',
    day: '2026-10-24',
    countedAt: '2026-10-24T08:30:00Z',
    countedBy: 'Erika Mustermann',
    values: Object.fromEntries(LOTTERY_FIELDS.map((f) => [f.key, f.kind === 'tickets' ? 5 : 12.5])),
    superseded: false,
    ...patch,
  });

  const listOf = (items: LotteryStock[]): LotteryStockList => ({ today: '2026-10-24', stores: [store('s1', '017', 'Augsburg'), store('s2', '018', 'München')], items });

  async function create(items: LotteryStock[]): Promise<void> {
    api = { list: vi.fn().mockResolvedValue(listOf(items)) };
    TestBed.configureTestingModule({ providers: [{ provide: LotteryStockApi, useValue: api }] });
    fixture = TestBed.createComponent(LotteryStockHistoryPage);
    root = fixture.nativeElement as HTMLElement;
    await settleOf(fixture)();
  }

  it('lists the entries with tickets and euro amounts and the stores that have not counted today', async () => {
    await create([entry()]);

    expect(root.querySelectorAll('[data-testid="lottery-row"]').length).toBe(1);
    expect(root.querySelector('[data-testid="lottery-row"]')!.textContent).toContain('Erika Mustermann');
    expect(root.querySelector('[data-testid="lottery-row"]')!.textContent).toContain('12,50');
    expect(root.querySelector('[data-testid="missing-total"]')!.textContent).toContain('2');
  });

  it('mutes an entry that a correction replaced', async () => {
    await create([entry({ id: 'c2' }), entry({ superseded: true })]);

    const rows = root.querySelectorAll('[data-testid="lottery-row"]');
    expect(rows[0].getAttribute('data-superseded')).toBe('false');
    expect(rows[1].getAttribute('data-superseded')).toBe('true');
    expect(rows[1].textContent).toContain('ersetzt durch Korrektur');
  });

  it('says so when there is nothing in the period', async () => {
    await create([]);

    expect(root.querySelector('[data-testid="no-items"]')).not.toBeNull();
  });
});
