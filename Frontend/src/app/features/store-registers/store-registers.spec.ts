import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAX_NAME_LENGTH, StoreRegister, StoreRegisterApi, StoreRegisterList, kindName, nameProblem } from './store-register.api';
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

const listOf = (items: StoreRegister[], stores = [{ id: 's1', number: '017', name: 'Augsburg' }]): StoreRegisterList => ({ stores, items });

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
  let api: Record<'list' | 'create' | 'update', ReturnType<typeof vi.fn>>;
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
    TestBed.configureTestingModule({ providers: [{ provide: StoreRegisterApi, useValue: api }] });
    fixture = TestBed.createComponent(StoreRegistersPage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  beforeEach(() => {
    api = {
      list: vi.fn().mockResolvedValue(listOf([entry({ id: 'e2', name: 'Kasse 2' }), entry({ id: 'e1' }), entry({ id: 'k1', name: 'Schlüsselbehälter', kind: 'keybox' })])),
      create: vi.fn().mockResolvedValue(entry({})),
      update: vi.fn().mockResolvedValue(entry({})),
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
    expect(all('[data-testid="new-kind"] option').map((o) => (o as HTMLOptionElement).value)).toEqual(['register', 'keybox']);

    await type('[data-testid="new-name"]', 'Schlüsselbehälter');
    await type('[data-testid="new-kind"]', 'keybox', 'change');
    await click(q('[data-testid="create-save"]'));
    expect(api.create).toHaveBeenCalledWith('s1', 'Schlüsselbehälter', 'keybox');
  });

  it('does not offer a second key box and says why', async () => {
    await create();

    expect(all('[data-testid="new-kind"] option').map((o) => (o as HTMLOptionElement).value)).toEqual(['register']);
    expect(q('[data-testid="keybox-hint"]')!.textContent).toContain('nur einen');
  });

  it('offers the key box again when the old one is deactivated', async () => {
    api.list.mockResolvedValue(listOf([entry({ id: 'k1', name: 'Alt', kind: 'keybox', active: false })]));
    await create();

    expect(all('[data-testid="new-kind"] option')).toHaveLength(2);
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
});
