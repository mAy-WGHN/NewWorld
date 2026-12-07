import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MONEY_FIELDS, MoneyCount, MoneyCountApi, MoneyCountList, MoneyForm, moneyProblem, moneyTotal, moneyValues, parseNotes } from './money-count.api';
import { MoneyCountHistoryPage } from './money-count-history.page';
import { MoneyCountsPage } from './money-counts.page';

const full = (notes = '5'): Record<string, string> => Object.fromEntries(MONEY_FIELDS.map((f) => [f.key, notes]));

describe('money count helpers', () => {
  it('has one field per euro banknote, in the order of the form', () => {
    expect(MONEY_FIELDS.map((f) => f.key)).toEqual(['notes.5', 'notes.10', 'notes.20', 'notes.50', 'notes.100', 'notes.200', 'notes.500']);
    expect(MONEY_FIELDS[0].label).toBe('5 €-Scheine');
  });

  it('reads the number of notes as whole numbers only', () => {
    expect(parseNotes('0')).toBe(0);
    expect(parseNotes(' 15 ')).toBe(15);
    expect(parseNotes('100000')).toBe(100000);
    expect(parseNotes('100001')).toBeNull();
    expect(parseNotes('1,5')).toBeNull();
    expect(parseNotes('')).toBeNull();
  });

  it('checks a form like the service: the store and every field', () => {
    expect(moneyProblem('s1', full())).toBeNull();
    expect(moneyProblem('', full())).toContain('Filiale');
    expect(moneyProblem('s1', { ...full(), 'notes.50': '' })).toContain('50 €-Scheine');
    expect(moneyProblem('s1', { ...full(), 'notes.500': 'x' })).toContain('500 €-Scheine');
  });

  it('hands over the numbers of a complete form by key and adds them up', () => {
    const values = moneyValues({ ...full('0'), 'notes.5': '15', 'notes.10': '20' });
    expect(values['notes.5']).toBe(15);
    expect(Object.keys(values).length).toBe(7);
    expect(moneyTotal(values)).toBe(275);
  });
});

const store = (id: string, number: string, name: string, countedToday = false) => ({ id, number, name, countedToday, lastDay: null });

const settleOf = (fixture: ComponentFixture<unknown>) => async () => {
  for (let i = 0; i < 4; i++) {
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r));
  }
};

describe('MoneyCountsPage', () => {
  let api: Record<'form' | 'submit', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<MoneyCountsPage>;
  let root: HTMLElement;

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const settle = () => settleOf(fixture)();
  const fillAll = async () => {
    for (const f of MONEY_FIELDS) {
      const input = q<HTMLInputElement>(`[data-testid="field-${f.key}"]`)!;
      input.value = '4';
      input.dispatchEvent(new Event('input'));
    }
    await settle();
  };
  const formOf = (stores = [store('s1', '017', 'Augsburg')]): MoneyForm => ({ today: '2026-10-24', stores });

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: MoneyCountApi, useValue: api }] });
    fixture = TestBed.createComponent(MoneyCountsPage);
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

    expect(MONEY_FIELDS.every((f) => q(`[data-testid="field-${f.key}"]`))).toBe(true);
    expect(q('[data-testid="money-history-section"]')).toBeNull();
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

    q('[data-testid="money-form"]')!.dispatchEvent(new Event('submit'));
    await settle();

    expect(api.submit).not.toHaveBeenCalled();
    expect(q('[data-testid="money-problem"]')).not.toBeNull();
  });

  it('sends the numbers and says thanks, then empties the form', async () => {
    await create();
    await fillAll();

    q('[data-testid="money-form"]')!.dispatchEvent(new Event('submit'));
    await settle();

    expect(api.submit).toHaveBeenCalledTimes(1);
    const [storeId, values] = api.submit.mock.calls[0] as [string, Record<string, number>];
    expect(storeId).toBe('s1');
    expect(values['notes.5']).toBe(4);
    expect(values['notes.500']).toBe(4);
    expect(q('[data-testid="status"]')!.textContent).toContain('Geldzählung');
    expect(q<HTMLInputElement>('[data-testid="field-notes.5"]')!.value).toBe('');
  });

  it('says it was a correction when the service says so', async () => {
    api.submit.mockResolvedValue({ id: 'n2', day: '2026-10-24', countedAt: '2026-10-24T10:00:00Z', correction: true });
    await create();
    await fillAll();

    q('[data-testid="money-form"]')!.dispatchEvent(new Event('submit'));
    await settle();

    expect(q('[data-testid="status"]')!.textContent).toContain('Korrektur');
  });
});

describe('MoneyCountHistoryPage', () => {
  let api: { list: ReturnType<typeof vi.fn> };
  let fixture: ComponentFixture<MoneyCountHistoryPage>;
  let root: HTMLElement;

  const entry = (patch: Partial<MoneyCount> = {}): MoneyCount => ({
    id: 'c1',
    storeId: 's1',
    storeNumber: '017',
    storeName: 'Augsburg',
    day: '2026-10-24',
    countedAt: '2026-10-24T08:30:00Z',
    countedBy: 'Erika Mustermann',
    values: Object.fromEntries(MONEY_FIELDS.map((f) => [f.key, 5])),
    total: 885,
    superseded: false,
    ...patch,
  });

  const listOf = (items: MoneyCount[]): MoneyCountList => ({ today: '2026-10-24', stores: [store('s1', '017', 'Augsburg'), store('s2', '018', 'München')], items });

  async function create(items: MoneyCount[]): Promise<void> {
    api = { list: vi.fn().mockResolvedValue(listOf(items)) };
    TestBed.configureTestingModule({ providers: [{ provide: MoneyCountApi, useValue: api }] });
    fixture = TestBed.createComponent(MoneyCountHistoryPage);
    root = fixture.nativeElement as HTMLElement;
    await settleOf(fixture)();
  }

  it('lists the entries with the notes, the total and the stores that have not counted today', async () => {
    await create([entry()]);

    expect(root.querySelectorAll('[data-testid="money-row"]').length).toBe(1);
    expect(root.querySelector('[data-testid="money-row"]')!.textContent).toContain('Erika Mustermann');
    expect(root.querySelector('[data-testid="money-row"]')!.textContent).toContain('885,00');
    expect(root.querySelector('[data-testid="missing-total"]')!.textContent).toContain('2');
  });

  it('mutes an entry that a correction replaced', async () => {
    await create([entry({ id: 'c2' }), entry({ superseded: true })]);

    const rows = root.querySelectorAll('[data-testid="money-row"]');
    expect(rows[0].getAttribute('data-superseded')).toBe('false');
    expect(rows[1].getAttribute('data-superseded')).toBe('true');
    expect(rows[1].textContent).toContain('ersetzt durch Korrektur');
  });

  it('says so when there is nothing in the period', async () => {
    await create([]);

    expect(root.querySelector('[data-testid="no-items"]')).not.toBeNull();
  });
});
