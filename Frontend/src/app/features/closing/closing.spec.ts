import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { WghnSignaturePad } from '../../shared/wghn/wghn-signature-pad';
import { DENOMINATIONS } from '../change-counts/change-count.api';
import { ClosingManagePage, moduleProblem } from './closing-manage.page';
import { AdminModule, ClosingApi, ClosingModule, ClosingRegister, ClosingRun, ClosingStores, firstOpenStep, openModules, progressText } from './closing.api';
import { ClosingPage } from './closing.page';

const checklist = (patch: Partial<ClosingModule> = {}): ClosingModule => ({
  id: 'm1',
  name: 'Kaffeemaschine',
  kind: 'Checklist',
  embeddedKey: null,
  embeddedLabel: null,
  done: false,
  registers: [],
  items: [
    { id: 'i1', title: 'Reinigen', hint: null, checked: false, checkedAt: null },
    { id: 'i2', title: 'Bohnen auffüllen', hint: 'bis zur Markierung', checked: false, checkedAt: null },
  ],
  ...patch,
});

const counting = (done = false, registers?: ClosingRegister[]): ClosingModule => ({ id: 'm2', name: 'Wechselgeld', kind: 'Embedded', embeddedKey: 'change-count', embeddedLabel: 'Wechselgeld zählen', done, registers: registers ?? [{ id: 'k1', name: 'Kasse 1', counted: done }], items: [] });
const money = (done = false, registers?: ClosingRegister[]): ClosingModule => ({ id: 'm4', name: 'Geldzählung', kind: 'Embedded', embeddedKey: 'money-count', embeddedLabel: 'Geldzählung (Scheine)', done, registers: registers ?? [{ id: 'k1', name: 'Kasse 1', counted: done }], items: [] });
const signing = (done = false): ClosingModule => ({ id: 'm5', name: 'Unterschrift', kind: 'Embedded', embeddedKey: 'signature', embeddedLabel: 'Unterschrift (immer der letzte Schritt)', done, registers: [], items: [] });
const lottery = (done = false): ClosingModule => ({ id: 'm3', name: 'Losbestand', kind: 'Embedded', embeddedKey: 'lottery-stock', embeddedLabel: 'Losbestand erfassen', done, registers: [], items: [] });

const runOf = (modules: ClosingModule[], patch: Partial<ClosingRun> = {}): ClosingRun => ({
  id: 'r1',
  storeId: 's1',
  storeNumber: '017',
  storeName: 'Augsburg',
  day: '2026-10-23',
  startedAt: '2026-10-23T18:00:00Z',
  completedAt: null,
  completed: false,
  canComplete: false,
  modules,
  ...patch,
});

const settleOf = (fixture: ComponentFixture<unknown>) => async () => {
  for (let i = 0; i < 4; i++) {
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r));
  }
};

describe('closing helpers', () => {
  it('starts at the first module that is not done, or at the summary', () => {
    expect(firstOpenStep(runOf([checklist({ done: true }), counting(false)]))).toBe(1);
    expect(firstOpenStep(runOf([checklist({ done: true }), counting(true)]))).toBe(2);
    expect(firstOpenStep(runOf([]))).toBe(0);
  });

  it('lists the modules that are open and says how far the closing is', () => {
    const run = runOf([checklist({ done: true }), counting(false)]);
    expect(openModules(run).map((m) => m.name)).toEqual(['Wechselgeld']);
    expect(progressText(run)).toBe('1 von 2 Schritten erledigt');
    expect(progressText(runOf([counting(true)]))).toBe('1 von 1 Schritt erledigt');
  });

  it('checks a module like the service', () => {
    const ok = { name: 'Kaffee', kind: 'Checklist' as const, embeddedKey: '', items: [{ id: null, title: 'Reinigen', hint: '' }] };
    expect(moduleProblem(ok)).toBeNull();
    expect(moduleProblem({ ...ok, name: ' ' })).toContain('Namen');
    expect(moduleProblem({ ...ok, items: [] })).toContain('Punkt');
    expect(moduleProblem({ ...ok, items: [{ id: null, title: ' ', hint: '' }] })).toContain('Titel');
    expect(moduleProblem({ ...ok, kind: 'Embedded', items: [] })).toContain('Formular');
    expect(moduleProblem({ ...ok, kind: 'Embedded', embeddedKey: 'change-count', items: [] })).toBeNull();
  });
});

describe('ClosingPage', () => {
  type Api = Record<'stores' | 'start' | 'setChecked' | 'submitChangeCount' | 'submitLotteryStock' | 'submitMoneyCount' | 'submitSignature' | 'run' | 'complete', ReturnType<typeof vi.fn>>;
  let api: Api;
  let fixture: ComponentFixture<ClosingPage>;
  let root: HTMLElement;

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const settle = () => settleOf(fixture)();
  const click = async (e: HTMLElement | null) => {
    e!.click();
    await settle();
  };

  const stores = (patch: Partial<ClosingStores> = {}): ClosingStores => ({
    today: '2026-10-23',
    homeStoreId: 's1',
    stores: [
      { id: 's1', number: '017', name: 'Augsburg', state: 'none', hasModules: true },
      { id: 's2', number: '018', name: 'München', state: 'none', hasModules: false },
    ],
    ...patch,
  });

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: ClosingApi, useValue: api }] });
    fixture = TestBed.createComponent(ClosingPage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  beforeEach(() => {
    api = {
      stores: vi.fn().mockResolvedValue(stores()),
      start: vi.fn().mockResolvedValue(runOf([checklist(), counting()])),
      setChecked: vi.fn(),
      submitChangeCount: vi.fn().mockResolvedValue({ correction: false }),
      submitLotteryStock: vi.fn().mockResolvedValue({ correction: false }),
      submitMoneyCount: vi.fn().mockResolvedValue({ correction: false }),
      submitSignature: vi.fn().mockResolvedValue(runOf([checklist({ done: true }), signing(true)], { canComplete: true })),
      run: vi.fn(),
      complete: vi.fn(),
    };
  });

  it('preselects the main store and starts the closing', async () => {
    await create();

    expect(q<HTMLSelectElement>('[data-testid="store"]')!.value).toBe('s1');
    await click(q('[data-action="start"]'));

    expect(api.start).toHaveBeenCalledWith('s1');
    expect(q('[data-testid="module"]')!.getAttribute('data-module')).toBe('Kaffeemaschine');
    expect(root.querySelectorAll('[data-testid="item"]').length).toBe(2);
  });

  it('does not start a store without modules and says why', async () => {
    api.stores.mockResolvedValue(stores({ homeStoreId: 's2' }));
    await create();

    expect(q('[data-testid="no-modules"]')).not.toBeNull();
    expect(q<HTMLButtonElement>('[data-action="start"]')!.disabled).toBe(true);
  });

  it('ticks a point with the service and only goes on when the step is done', async () => {
    api.setChecked.mockResolvedValueOnce(runOf([checklist({ items: [{ id: 'i1', title: 'Reinigen', hint: null, checked: true, checkedAt: 'x' }, { id: 'i2', title: 'Bohnen auffüllen', hint: null, checked: false, checkedAt: null }] }), counting()]));
    await create();
    await click(q('[data-action="start"]'));

    expect(q<HTMLButtonElement>('[data-action="next"]')!.disabled).toBe(true);
    await click(root.querySelector<HTMLInputElement>('[data-testid="item"]'));

    expect(api.setChecked).toHaveBeenCalledWith('r1', 'i1', true);
    expect(q<HTMLButtonElement>('[data-action="next"]')!.disabled).toBe(true); // the second point is open
  });

  it('shows the change money form as a step, sends the values and then calls the step done', async () => {
    api.start.mockResolvedValue(runOf([counting()]));
    api.run.mockResolvedValue(runOf([counting(true)], { canComplete: true }));
    await create();
    await click(q('[data-action="start"]'));

    for (const d of DENOMINATIONS) {
      const input = q<HTMLInputElement>(`[data-testid="rolls-${d.key}"]`)!;
      input.value = '5';
      input.dispatchEvent(new Event('input'));
    }
    const other = q<HTMLInputElement>('[data-testid="other"]')!;
    other.value = '120,50';
    other.dispatchEvent(new Event('input'));
    await settle();
    q('[data-testid="count-form"]')!.dispatchEvent(new Event('submit'));
    await settle();

    expect(api.submitChangeCount).toHaveBeenCalledWith('r1', 'k1', Object.fromEntries(DENOMINATIONS.map((d) => [d.key, 5])), 120.5);
    expect(q('[data-testid="count-done"]')).not.toBeNull();
    expect(q('[data-testid="status"]')!.textContent).toContain('Zählung');
  });

  it('shows the registers of the change money step separately, each with its state, and sends the one that was filled in', async () => {
    const two = [{ id: 'k1', name: 'Kasse 1', counted: true }, { id: 'k2', name: 'Kasse 2', counted: false }];
    api.start.mockResolvedValue(runOf([counting(false, two)]));
    api.run.mockResolvedValue(runOf([counting(false, [two[0], { ...two[1], counted: true }])]));
    await create();
    await click(q('[data-action="start"]'));

    const blocks = [...root.querySelectorAll<HTMLElement>('[data-testid="register-block"]')];
    expect(blocks.map((b) => b.querySelector('h3')!.textContent)).toEqual(['Kasse 1', 'Kasse 2']);
    expect(blocks.map((b) => b.querySelector('[data-testid="register-state"]')!.textContent!.trim())).toEqual(['gezählt', 'offen']);
    expect(blocks[0].querySelector('[data-testid="count-done"]')).not.toBeNull(); // counted: no form, but a correction button
    expect(blocks[0].querySelector('[data-action="correct"]')!.textContent).toContain('Neu zählen (Korrektur)');
    expect(blocks[0].querySelector('[data-testid="count-form"]')).toBeNull();
    expect(blocks[1].querySelector('[data-testid="count-form"]')).not.toBeNull();
    expect(root.querySelector<HTMLButtonElement>('[data-action="next"]')!.disabled).toBe(true); // one register is still open

    for (const d of DENOMINATIONS) {
      const input = blocks[1].querySelector<HTMLInputElement>(`[data-testid="rolls-${d.key}"]`)!;
      input.value = '2';
      input.dispatchEvent(new Event('input'));
    }
    const other = blocks[1].querySelector<HTMLInputElement>('[data-testid="other"]')!;
    other.value = '5';
    other.dispatchEvent(new Event('input'));
    await settle();
    blocks[1].querySelector('[data-testid="count-form"]')!.dispatchEvent(new Event('submit'));
    await settle();

    expect(api.submitChangeCount).toHaveBeenCalledWith('r1', 'k2', Object.fromEntries(DENOMINATIONS.map((d) => [d.key, 2])), 5);
    expect(q('[data-testid="status"]')!.textContent).toContain('Kasse 2');
  });

  it('lets one register be counted again as a correction without touching the others', async () => {
    const two = [{ id: 'k1', name: 'Kasse 1', counted: true }, { id: 'k2', name: 'Kasse 2', counted: true }];
    api.start.mockResolvedValue(runOf([counting(true, two)]));
    await create();
    await click(q('[data-action="start"]'));

    await click(q('[data-testid="steps"] button')); // everything is done: the wizard shows the summary first
    await click(root.querySelectorAll<HTMLElement>('[data-testid="register-block"]')[1].querySelector<HTMLElement>('[data-action="correct"]'));

    const blocks = [...root.querySelectorAll<HTMLElement>('[data-testid="register-block"]')];
    expect(blocks[0].querySelector('[data-testid="count-form"]')).toBeNull();
    expect(blocks[1].querySelector('[data-testid="count-form"]')).not.toBeNull();
    expect(blocks[1].querySelector('[data-testid="correction-hint"]')).not.toBeNull();
  });

  it('says what to do when the store has no registers, and the step stays open', async () => {
    api.start.mockResolvedValue(runOf([counting(false, []), money(false, [])]));
    await create();
    await click(q('[data-action="start"]'));

    expect(q('[data-testid="no-registers"]')!.textContent).toContain('Verwalten > Filialen');
    expect(q('[data-testid="count-form"]')).toBeNull();
    expect(q<HTMLButtonElement>('[data-action="next"]')!.disabled).toBe(true);
  });

  it('shows the registers of the money count step separately too', async () => {
    api.start.mockResolvedValue(runOf([money(false, [{ id: 'k1', name: 'Kasse 1', counted: false }, { id: 'k2', name: 'Kasse 2', counted: true }])]));
    await create();
    await click(q('[data-action="start"]'));

    const blocks = [...root.querySelectorAll<HTMLElement>('[data-testid="register-block"]')];
    expect(blocks).toHaveLength(2);
    expect(blocks[0].querySelector('[data-testid="money-form"]')).not.toBeNull();
    expect(blocks[1].querySelector('[data-testid="money-done"]')).not.toBeNull();
  });

  it('refuses an incomplete count before it asks the service', async () => {
    api.start.mockResolvedValue(runOf([counting()]));
    await create();
    await click(q('[data-action="start"]'));

    q('[data-testid="count-form"]')!.dispatchEvent(new Event('submit'));
    await settle();

    expect(api.submitChangeCount).not.toHaveBeenCalled();
    expect(q('[data-testid="count-problem"]')).not.toBeNull();
  });

  it('lists what is open at the end and completes only when all is done', async () => {
    api.start.mockResolvedValue(runOf([checklist({ done: true }), counting(false)]));
    await create();
    await click(q('[data-action="start"]'));
    await click(q('[data-testid="step-summary"]'));

    expect(q('[data-testid="open-list"]')!.textContent).toContain('Wechselgeld');
    expect(q<HTMLButtonElement>('[data-action="complete"]')!.disabled).toBe(true);
  });

  it('completes the closing when the service says everything is done', async () => {
    api.start.mockResolvedValue(runOf([checklist({ done: true })], { canComplete: true }));
    api.complete.mockResolvedValue(runOf([checklist({ done: true })], { completed: true, completedAt: '2026-10-23T19:00:00Z' }));
    await create();
    await click(q('[data-action="start"]'));

    expect(q('[data-testid="summary"]')).not.toBeNull(); // all done: starts at the summary
    await click(q('[data-action="complete"]'));

    expect(api.complete).toHaveBeenCalledWith('r1');
    expect(q('[data-testid="completed"]')).not.toBeNull();
    expect(q('[data-action="complete"]')).toBeNull();
  });

  it('shows the lottery stock form as a step, sends the values and then calls the step done', async () => {
    api.start.mockResolvedValue(runOf([lottery()]));
    api.run.mockResolvedValue(runOf([lottery(true)], { canComplete: true }));
    await create();
    await click(q('[data-action="start"]'));

    for (const input of Array.from(root.querySelectorAll<HTMLInputElement>('[data-testid^="field-"]'))) {
      input.value = input.getAttribute('data-testid')!.startsWith('field-tickets.') ? '4' : '9,90';
      input.dispatchEvent(new Event('input'));
    }
    await settle();
    q('[data-testid="lottery-form"]')!.dispatchEvent(new Event('submit'));
    await settle();

    expect(api.submitLotteryStock).toHaveBeenCalledTimes(1);
    const [runId, values] = api.submitLotteryStock.mock.calls[0] as [string, Record<string, number>];
    expect(runId).toBe('r1');
    expect(values['tickets.bayernlos']).toBe(4);
    expect(values['cash.zreport']).toBe(9.9);
    expect(q('[data-testid="lottery-done"]')).not.toBeNull();
  });

  it('refuses an incomplete lottery stock before it asks the service', async () => {
    api.start.mockResolvedValue(runOf([lottery()]));
    await create();
    await click(q('[data-action="start"]'));

    q('[data-testid="lottery-form"]')!.dispatchEvent(new Event('submit'));
    await settle();

    expect(api.submitLotteryStock).not.toHaveBeenCalled();
    expect(q('[data-testid="lottery-problem"]')).not.toBeNull();
  });

  it('shows the money count form as a step, sends the numbers of notes and then calls the step done', async () => {
    api.start.mockResolvedValue(runOf([money()]));
    api.run.mockResolvedValue(runOf([money(true)], { canComplete: true }));
    await create();
    await click(q('[data-action="start"]'));

    for (const input of Array.from(root.querySelectorAll<HTMLInputElement>('[data-testid^="field-"]'))) {
      input.value = '15';
      input.dispatchEvent(new Event('input'));
    }
    await settle();
    q('[data-testid="money-form"]')!.dispatchEvent(new Event('submit'));
    await settle();

    expect(api.submitMoneyCount).toHaveBeenCalledTimes(1);
    const [runId, registerId, values] = api.submitMoneyCount.mock.calls[0] as [string, string, Record<string, number>];
    expect(runId).toBe('r1');
    expect(registerId).toBe('k1');
    expect(values['notes.5']).toBe(15);
    expect(values['notes.500']).toBe(15);
    expect(q('[data-testid="money-done"]')).not.toBeNull();
  });

  it('keeps the signature step closed until everything else is done and then sends the drawn signature', async () => {
    api.start.mockResolvedValue(runOf([checklist({ done: true }), signing()]));
    await create();
    await click(q('[data-action="start"]'));
    expect(q('[data-testid="module"]')!.getAttribute('data-module')).toBe('Unterschrift'); // the first open step is the signature
    expect(q('[data-testid="sign-wait"]')).toBeNull();
    const button = q<HTMLButtonElement>('[data-action="sign"]')!;
    expect(button.disabled).toBe(true); // nothing drawn

    const pad = fixture.debugElement.query(By.directive(WghnSignaturePad)).componentInstance as WghnSignaturePad;
    pad.signed.emit('data:image/png;base64,AAAA');
    await settle();
    await click(q('[data-action="sign"]'));

    expect(api.submitSignature).toHaveBeenCalledWith('r1', 'data:image/png;base64,AAAA');
    expect(q('[data-testid="signature-done"]')).not.toBeNull();
  });

  it('tells the person that the signature comes last while another step is still open', async () => {
    api.start.mockResolvedValue(runOf([signing(), checklist()])); // as the service would never send it, but the page must not offer the pad
    await create();
    await click(q('[data-action="start"]'));

    expect(q('[data-testid="sign-wait"]')!.textContent).toContain('zuletzt');
    expect(q('[data-action="sign"]')).toBeNull();
  });

  it('refuses an incomplete money count before it asks the service', async () => {
    api.start.mockResolvedValue(runOf([money()]));
    await create();
    await click(q('[data-action="start"]'));

    q('[data-testid="money-form"]')!.dispatchEvent(new Event('submit'));
    await settle();

    expect(api.submitMoneyCount).not.toHaveBeenCalled();
    expect(q('[data-testid="money-problem"]')).not.toBeNull();
  });
});

describe('ClosingManagePage', () => {
  type Api = Record<'modules' | 'embeddedTypes' | 'manageStores' | 'createModule' | 'updateModule' | 'deleteModule' | 'setOrder' | 'setStores', ReturnType<typeof vi.fn>>;
  let api: Api;
  let fixture: ComponentFixture<ClosingManagePage>;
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

  const module = (patch: Partial<AdminModule> = {}): AdminModule => ({
    id: 'm1',
    name: 'Kaffeemaschine',
    kind: 'Checklist',
    embeddedKey: null,
    embeddedLabel: null,
    position: 0,
    items: [{ id: 'i1', title: 'Reinigen', hint: null }],
    storeIds: ['s1'],
    ...patch,
  });

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: ClosingApi, useValue: api }] });
    fixture = TestBed.createComponent(ClosingManagePage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  beforeEach(() => {
    api = {
      modules: vi.fn().mockResolvedValue([module()]),
      embeddedTypes: vi.fn().mockResolvedValue([{ key: 'change-count', label: 'Wechselgeld zählen' }]),
      manageStores: vi.fn().mockResolvedValue([{ id: 's1', number: '017', name: 'Augsburg' }, { id: 's2', number: '018', name: 'München' }]),
      createModule: vi.fn().mockResolvedValue(module({ id: 'm9', name: 'Licht' })),
      updateModule: vi.fn().mockResolvedValue(module()),
      deleteModule: vi.fn().mockResolvedValue(undefined),
      setOrder: vi.fn().mockResolvedValue([module()]),
      setStores: vi.fn().mockResolvedValue(module()),
    };
  });

  it('lists the modules with their points and stores', async () => {
    await create();

    expect(root.querySelectorAll('[data-testid="module"]').length).toBe(1);
    expect(q('[data-testid="module"]')!.textContent).toContain('1 Punkt');
    expect(q('[data-testid="module"]')!.textContent).toContain('1 Filiale');
  });

  it('numbers the modules in the order of the wizard', async () => {
    api.modules.mockResolvedValue([module({ id: 'a', name: 'Erstes' }), module({ id: 'b', name: 'Zweites' })]);
    await create();

    const numbers = Array.from(root.querySelectorAll('[data-testid="module-number"]')).map((n) => n.textContent!.trim());
    expect(numbers).toEqual(['1', '2']);
    expect(q('[data-testid="order-hint"]')).not.toBeNull();
  });

  it('creates a checklist with a point and the stores it is shown for', async () => {
    await create();
    await click(q('[data-action="new"]'));

    await type('[data-testid="name"]', 'Licht');
    await type('[data-field="title"]', 'Ausschalten');
    await click(q('[data-store="s2"]'));
    await click(q('[data-action="save"]'));

    expect(api.createModule).toHaveBeenCalledWith({ name: 'Licht', kind: 'Checklist', embeddedKey: null, items: [{ id: null, title: 'Ausschalten', hint: null }] });
    expect(api.setStores).toHaveBeenCalledWith('m9', ['s2']);
    expect(q('[data-testid="editor"]')).toBeNull();
  });

  it('refuses a module without a point before it asks the service', async () => {
    await create();
    await click(q('[data-action="new"]'));
    await type('[data-testid="name"]', 'Licht');
    await click(q('[data-action="remove-point"]'));
    await click(q('[data-action="save"]'));

    expect(api.createModule).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('Punkt');
  });

  it('shows the placeholder of the form list as chosen until a form is picked, so the screen never claims a form the page does not know', async () => {
    await create();
    await click(q('[data-action="new"]'));
    const kind = q<HTMLSelectElement>('[data-testid="kind"]')!;
    kind.value = 'Embedded';
    kind.dispatchEvent(new Event('change'));
    await settle();

    const embedded = q<HTMLSelectElement>('[data-testid="embedded"]')!;
    expect(embedded.value).toBe('');
    expect(embedded.selectedOptions[0].disabled).toBe(true);
  });

  it('shows or hides all stores at once', async () => {
    await create();
    await click(q('[data-action="edit"]'));
    await click(q('[data-action="all-stores"]'));

    expect(root.querySelectorAll<HTMLInputElement>('[data-store]:checked').length).toBe(2);
    await click(q('[data-action="no-stores"]'));
    expect(root.querySelectorAll<HTMLInputElement>('[data-store]:checked').length).toBe(0);
  });

  it('asks before deleting and then deletes', async () => {
    await create();
    await click(q('[data-action="ask-delete"]'));
    expect(api.deleteModule).not.toHaveBeenCalled();

    await click(q('[data-action="delete"]'));

    expect(api.deleteModule).toHaveBeenCalledWith('m1');
  });

  it('explains the signature module and does not let it be moved', async () => {
    api.embeddedTypes.mockResolvedValue([{ key: 'change-count', label: 'Wechselgeld zählen' }, { key: 'signature', label: 'Unterschrift (immer der letzte Schritt)' }]);
    api.modules.mockResolvedValue([module(), module({ id: 'sig', name: 'Unterschrift', embeddedKey: 'signature', embeddedLabel: 'Unterschrift (immer der letzte Schritt)', kind: 'Embedded', items: [], position: 1 })]);
    await create();

    const cards = Array.from(root.querySelectorAll<HTMLElement>('[data-testid="module"]'));
    expect(cards[1].textContent).toContain('kommt immer zuletzt');
    expect(cards[1].querySelector<HTMLButtonElement>('[data-action="up"]')!.disabled).toBe(true);
    expect(cards[0].querySelector<HTMLButtonElement>('[data-action="down"]')!.disabled).toBe(false); // the other one can move, the order is fixed by the service
    expect(root.querySelectorAll('[data-testid="module-number"]').length).toBe(2);
  });

  it('moves a module down and sends the whole order', async () => {
    api.modules.mockResolvedValue([module(), module({ id: 'm2', name: 'Licht', position: 1 })]);
    await create();
    await click(q('[data-action="down"]'));

    expect(api.setOrder).toHaveBeenCalledWith(['m2', 'm1']);
  });
});
