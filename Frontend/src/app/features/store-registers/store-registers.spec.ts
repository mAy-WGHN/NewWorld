import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAX_NAME_LENGTH, StoreRegister, StoreRegisterApi, StoreRegisterList, kindName, nameProblem } from './store-register.api';
import { StoreKey, StoreKeyApi } from './store-key.api';
import { StoreRegistersPage } from './store-registers.page';

const entry = (patch: Partial<StoreRegister>): StoreRegister => ({
  id: 'e1',
  storeId: 's1',
  storeNumber: '017',
  storeName: 'Augsburg',
  name: 'Kasse 1',
  kind: 'register',
  active: true,
  ...patch,
});

const keyOf = (patch: Partial<StoreKey>): StoreKey => ({
  id: 'dk1',
  storeId: 's1',
  storeNumber: '017',
  storeName: 'Augsburg',
  name: 'Ladenschlüssel',
  active: true,
  holder: { id: 'p1', name: 'Erika Mustermann', left: false },
  holderSince: '2026-12-01T08:00:00Z',
  pending: null,
  ...patch,
});

const listOf = (items: StoreRegister[], stores = [{ id: 's1', number: '017', name: 'Augsburg' }], keys: StoreKey[] = []): StoreRegisterList => ({ stores, items, keys });

describe('store register helpers', () => {
  it('names the kinds in German', () => {
    expect(kindName('register')).toBe('Kasse');
    expect(kindName('keybox')).toBe('Schlüsselbehälter');
  });

  it('refuses an empty or a too long name', () => {
    expect(nameProblem('  ')).toContain('Namen');
    expect(nameProblem('x'.repeat(MAX_NAME_LENGTH + 1))).toContain('höchstens');
    expect(nameProblem(' Kasse 2 ')).toBeNull();
    expect(nameProblem('x'.repeat(MAX_NAME_LENGTH))).toBeNull();
  });
});

describe('StoreRegisterApi', () => {
  let api: StoreRegisterApi;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    api = TestBed.inject(StoreRegisterApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('lists, creates and changes through the right places and unwraps the envelope', async () => {
    const listed = api.list();
    http.expectOne('/svc/portal/api/store-registers').flush({ success: true, data: listOf([entry({})]) });
    expect((await listed).items).toHaveLength(1);

    const filtered = api.list('s1');
    http.expectOne('/svc/portal/api/store-registers?storeId=s1').flush({ success: true, data: listOf([]) });
    await filtered;

    const created = api.create('s1', 'Kasse 2', 'register');
    const post = http.expectOne('/svc/portal/api/store-registers');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ storeId: 's1', name: 'Kasse 2', kind: 'register' });
    post.flush({ success: true, data: entry({ id: 'e2', name: 'Kasse 2' }) });
    expect((await created).name).toBe('Kasse 2');

    const changed = api.update('e2', { name: 'Kasse 3', active: false });
    const put = http.expectOne('/svc/portal/api/store-registers/e2');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ name: 'Kasse 3', active: false });
    put.flush({ success: true, data: entry({ id: 'e2', name: 'Kasse 3', active: false }) });
    expect((await changed).active).toBe(false);
  });
});

describe('StoreRegistersPage', () => {
  let api: Record<'list' | 'create' | 'update' | 'saveCodes', ReturnType<typeof vi.fn>>;
  let keyApi: Record<'create' | 'update' | 'assign' | 'people', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<StoreRegistersPage>;
  let root: HTMLElement;

  const settle = async () => {
    for (let i = 0; i < 4; i++) {
      await fixture.whenStable();
      await new Promise((r) => setTimeout(r));
    }
  };
  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const all = (s: string) => [...root.querySelectorAll<HTMLElement>(s)];
  const click = async (e: HTMLElement | null) => {
    e!.click();
    await settle();
  };
  const type = async (selector: string, value: string, event = 'input') => {
    const element = q<HTMLInputElement | HTMLSelectElement>(selector)!;
    element.value = value;
    element.dispatchEvent(new Event(event));
    await settle();
  };

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: StoreRegisterApi, useValue: api }, { provide: StoreKeyApi, useValue: keyApi }] });
    fixture = TestBed.createComponent(StoreRegistersPage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  beforeEach(() => {
    api = {
      list: vi.fn().mockResolvedValue(listOf([entry({ id: 'e2', name: 'Kasse 2' }), entry({ id: 'e1' }), entry({ id: 'k1', name: 'Schlüsselbehälter', kind: 'keybox' })])),
      create: vi.fn().mockResolvedValue(entry({})),
      update: vi.fn().mockResolvedValue(entry({})),
      saveCodes: vi.fn().mockResolvedValue(undefined),
    };
    keyApi = {
      create: vi.fn().mockResolvedValue(keyOf({})),
      update: vi.fn().mockResolvedValue(keyOf({})),
      assign: vi.fn().mockResolvedValue(keyOf({})),
      people: vi.fn().mockResolvedValue([{ id: 'b', name: 'Ben Beispiel' }]),
    };
  });

  it('has the only store chosen and lists the key box first, then the registers by name, with kind and status', async () => {
    await create();

    expect(q('h1')!.textContent).toContain('Filialen');
    expect(root.textContent).toContain('Das liefert BC nicht');
    expect(q<HTMLSelectElement>('[data-testid="store"]')!.value).toBe('s1');
    expect(all('[data-testid="entry-name"]').map((x) => x.textContent!.trim())).toEqual(['Schlüsselbehälter', 'Kasse 1', 'Kasse 2']);
    expect(all('[data-testid="entry-kind"]').map((x) => x.textContent!.trim())).toEqual(['Schlüsselbehälter', 'Kasse', 'Kasse']);
    expect(all('[data-testid="entry-status"]')[0].textContent).toContain('Aktiv');
  });

  it('saves only the changed short codes, in upper case', async () => {
    api.list.mockResolvedValue(listOf([], [{ id: 's1', number: '95', name: 'HeadOffice' }, { id: 's2', number: '17', name: 'Musterstadt', code: 'MUS' }] as StoreRegisterList['stores']));
    await create();
    expect(q('[data-testid="codes-count"]')!.textContent).toContain('1 von 2');
    expect(q<HTMLButtonElement>('[data-testid="codes-save"]')!.disabled).toBe(true);

    await type('[data-testid="code-s1"]', ' ho ');
    await click(q('[data-testid="codes-save"]'));

    expect(api.saveCodes).toHaveBeenCalledExactlyOnceWith([{ storeId: 's1', code: 'HO' }]);
    expect(root.textContent).toContain('Die Kürzel sind gespeichert.');
  });

  it('keeps what was typed when the service refuses the codes', async () => {
    api.saveCodes.mockRejectedValue(new HttpErrorResponse({ status: 409, error: { success: false, message: 'Das Kürzel „HO“ ist schon vergeben.' } }));
    await create();
    await type('[data-testid="code-s1"]', 'HO');
    await click(q('[data-testid="codes-save"]'));
    expect(root.textContent).toContain('schon vergeben');
    expect(q<HTMLInputElement>('[data-testid="code-s1"]')!.value).toBe('HO');
  });

  it('waits for a store when there are several and shows only that one', async () => {
    api.list.mockResolvedValue(
      listOf([entry({}), entry({ id: 'x', storeId: 's2', storeNumber: '018', storeName: 'München', name: 'Kasse A' })], [
        { id: 's1', number: '017', name: 'Augsburg' },
        { id: 's2', number: '018', name: 'München' },
      ]),
    );
    await create();
    expect(q('[data-testid="entries"]')).toBeNull();

    await type('[data-testid="store"]', 's2', 'change');
    expect(all('[data-testid="entry-name"]').map((x) => x.textContent!.trim())).toEqual(['Kasse A']);
  });

  it('adds a register with the trimmed name and reloads the list', async () => {
    await create();

    await type('[data-testid="new-name"]', ' Kasse 3 ');
    await click(q('[data-testid="create-save"]'));

    expect(api.create).toHaveBeenCalledWith('s1', 'Kasse 3', 'register');
    expect(api.list).toHaveBeenCalledTimes(2);
    expect(q('[data-testid="status"]')!.textContent).toContain('Kasse 3');
    expect(q<HTMLInputElement>('[data-testid="new-name"]')!.value).toBe('');
  });

  it('does not send an empty name', async () => {
    await create();

    q('[data-testid="create-form"]')!.dispatchEvent(new Event('submit')); // the browser itself stops an empty required field; the page checks again
    await settle();

    expect(api.create).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('Namen');
  });

  it('offers the key box only while the store has no active one, and adds it when chosen', async () => {
    api.list.mockResolvedValue(listOf([entry({})]));
    await create();
    expect(all('[data-testid="new-kind"] option').map((o) => (o as HTMLOptionElement).value)).toEqual(['register', 'keybox', 'key']);

    await type('[data-testid="new-name"]', 'Schlüsselbehälter');
    await type('[data-testid="new-kind"]', 'keybox', 'change');
    await click(q('[data-testid="create-save"]'));
    expect(api.create).toHaveBeenCalledWith('s1', 'Schlüsselbehälter', 'keybox');
  });

  it('does not offer a second key box and says why', async () => {
    await create();

    expect(all('[data-testid="new-kind"] option').map((o) => (o as HTMLOptionElement).value)).toEqual(['register', 'key']);
    expect(q('[data-testid="keybox-hint"]')!.textContent).toContain('nur einen');
  });

  it('offers the key box again when the old one is deactivated', async () => {
    api.list.mockResolvedValue(listOf([entry({ id: 'k1', name: 'Alt', kind: 'keybox', active: false })]));
    await create();

    expect(all('[data-testid="new-kind"] option')).toHaveLength(3);
    expect(q('[data-testid="keybox-hint"]')).toBeNull();
  });

  it('renames an entry with the form and sends only the name', async () => {
    await create();

    await click(all('[data-action="rename"]')[1]); // Kasse 1
    expect(q<HTMLInputElement>('[data-testid="rename-name"]')!.value).toBe('Kasse 1');
    await type('[data-testid="rename-name"]', 'Hauptkasse');
    await click(q('[data-testid="rename-save"]'));

    expect(api.update).toHaveBeenCalledWith('e1', { name: 'Hauptkasse' });
    expect(q('[data-testid="rename-form"]')).toBeNull();
    expect(q('[data-testid="status"]')!.textContent).toContain('Hauptkasse');
  });

  it('closes the rename form without a call when the name did not change, and can be cancelled', async () => {
    await create();

    await click(all('[data-action="rename"]')[1]);
    await click(q('[data-testid="rename-save"]'));
    expect(api.update).not.toHaveBeenCalled();
    expect(q('[data-testid="rename-form"]')).toBeNull();

    await click(all('[data-action="rename"]')[1]);
    await click(q('[data-testid="rename-cancel"]'));
    expect(q('[data-testid="rename-form"]')).toBeNull();
  });

  it('deactivates and activates an entry', async () => {
    api.list.mockResolvedValue(listOf([entry({}), entry({ id: 'e2', name: 'Kasse 2', active: false })]));
    await create();

    await click(all('[data-action="toggle"]')[0]);
    expect(api.update).toHaveBeenLastCalledWith('e1', { active: false });
    expect(q('[data-testid="status"]')!.textContent).toContain('deaktiviert');

    await click(all('[data-action="toggle"]')[1]);
    expect(api.update).toHaveBeenLastCalledWith('e2', { active: true });
    expect(all('[data-testid="entry-status"]')[1].textContent).toContain('Deaktiviert');
  });

  it('shows the message of the service when it refuses (duplicate name)', async () => {
    api.create.mockRejectedValue(new HttpErrorResponse({ status: 409, error: { success: false, message: 'In dieser Filiale gibt es schon eine Kasse mit diesem Namen.', errors: [] } }));
    await create();

    await type('[data-testid="new-name"]', 'Kasse 1');
    await click(q('[data-testid="create-save"]'));

    expect(q('[data-testid="error"]')!.textContent).toContain('schon eine Kasse');
    expect(q<HTMLInputElement>('[data-testid="new-name"]')!.value).toBe('Kasse 1'); // kept
  });

  it('says so when no store may be maintained, and shows the error when loading fails', async () => {
    api.list.mockResolvedValue(listOf([], []));
    await create();
    expect(q('[data-testid="no-stores"]')).not.toBeNull();

    TestBed.resetTestingModule();
    api.list.mockRejectedValue(new HttpErrorResponse({ status: 403, error: { success: false, message: 'Keine Berechtigung.', errors: [] } }));
    await create();
    expect(q('[data-testid="error"]')!.textContent).toContain('Keine Berechtigung');
  });

  // ------------------------------------------------------------------ digital keys (decision 67)

  it('lists the digital keys of the chosen store with holder, waiting handover and a warning for a holder who has left', async () => {
    api.list.mockResolvedValue(
      listOf([entry({})], undefined, [
        keyOf({}),
        keyOf({ id: 'dk2', name: 'Hintertür', holder: { id: 'p2', name: 'Ben Beispiel', left: true }, pending: { id: 't1', toId: 'p3', toName: 'Rita Revisorin', requestedAt: 'x' } }),
        keyOf({ id: 'dk3', name: 'Reserve', holder: null, holderSince: null, active: false }),
        keyOf({ id: 'dkx', storeId: 's2', name: 'Andere Filiale' }),
      ]),
    );
    await create();

    expect(all('[data-testid="key-name"]').map((x) => x.textContent!.trim())).toEqual(['Hintertür', 'Ladenschlüssel', 'Reserve']);
    const holders = all('[data-testid="key-holder"]').map((x) => x.textContent!.replace(/\s+/g, ' '));
    expect(holders[1]).toContain('Hat Erika Mustermann seit 01.12.2026');
    expect(holders[0]).toContain('Übergabe an Rita Revisorin wartet auf Bestätigung');
    expect(q('[data-testid="key-left"]')!.textContent).toContain('zurückholen');
    expect(holders[2]).toContain('Niemand hat diesen Schlüssel');
    expect(all('[data-testid="key-status"]').map((x) => x.textContent!.trim())).toEqual(['Aktiv', 'Aktiv', 'Deaktiviert']);
  });

  it('says so when a store has no digital key', async () => {
    await create();

    expect(q('[data-testid="no-keys"]')!.textContent).toContain('noch kein Schlüssel');
  });

  it('adds a digital key as the third kind, with the holder that was searched for', async () => {
    await create();

    await type('[data-testid="new-name"]', ' Ladenschlüssel ');
    await type('[data-testid="new-kind"]', 'key', 'change');
    await type('[data-testid="person-search"]', 'be');
    await click(q('[data-action="person-search"]'));
    await click(q('[data-testid="person-hit"]'));
    expect(q('[data-testid="new-holder-name"]')!.textContent).toContain('Ben Beispiel');
    await click(q('[data-testid="create-save"]'));

    expect(keyApi.people).toHaveBeenCalledWith('be', true);
    expect(keyApi.create).toHaveBeenCalledWith('s1', 'Ladenschlüssel', 'b');
    expect(api.create).not.toHaveBeenCalled();
    expect(api.list).toHaveBeenCalledTimes(2);
    expect(q('[data-testid="status"]')!.textContent).toContain('Ladenschlüssel');
  });

  it('adds a digital key without a holder', async () => {
    await create();

    await type('[data-testid="new-name"]', 'Reserve');
    await type('[data-testid="new-kind"]', 'key', 'change');
    await click(q('[data-testid="create-save"]'));

    expect(keyApi.create).toHaveBeenCalledWith('s1', 'Reserve', undefined);
  });

  it('assigns the holder at once from the list of keys', async () => {
    api.list.mockResolvedValue(listOf([entry({})], undefined, [keyOf({})]));
    await create();

    await click(q('[data-action="key-assign"]'));
    await type('[data-testid="person-search"]', 'be');
    await click(q('[data-action="person-search"]'));
    await click(q('[data-testid="person-hit"]'));

    expect(keyApi.assign).toHaveBeenCalledWith('dk1', 'b');
    expect(q('[data-testid="key-assign-box"]')).toBeNull();
    expect(q('[data-testid="status"]')!.textContent).toContain('Ben Beispiel hat jetzt „Ladenschlüssel“');
  });

  it('renames and deactivates a digital key', async () => {
    api.list.mockResolvedValue(listOf([entry({})], undefined, [keyOf({})]));
    await create();

    await click(q('[data-action="key-rename"]'));
    await type('[data-testid="key-rename-name"]', 'Hauptschlüssel');
    await click(q('[data-testid="key-rename-save"]'));
    expect(keyApi.update).toHaveBeenCalledWith('dk1', { name: 'Hauptschlüssel' });

    await click(q('[data-action="key-toggle"]'));
    expect(keyApi.update).toHaveBeenCalledWith('dk1', { active: false });
    expect(q('[data-testid="status"]')!.textContent).toContain('deaktiviert');
  });
});
