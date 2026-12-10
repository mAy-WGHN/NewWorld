import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideHttpClient } from '@angular/common/http';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AuthService } from '../../core/auth/auth.service';
import { PrivilegeSet } from '../../core/auth/privileges';
import { StoreKey, StoreKeyApi, StoreKeyMine, StoreKeyTransfer, searchProblem, transferText } from '../store-registers/store-key.api';
import { StoreKeysPage } from './store-keys.page';

const key = (patch: Partial<StoreKey>): StoreKey => ({
  id: 'k1',
  storeId: 's1',
  storeNumber: '017',
  storeName: 'Augsburg',
  name: 'Ladenschlüssel',
  active: true,
  holder: { id: 'me', name: 'Erika Mustermann', left: false },
  holderSince: '2026-12-01T08:00:00Z',
  pending: null,
  ...patch,
});

const transfer = (patch: Partial<StoreKeyTransfer>): StoreKeyTransfer => ({
  id: 't1',
  status: 'Accepted',
  fromId: 'a',
  fromName: 'Anna',
  toId: 'b',
  toName: 'Ben',
  requestedAt: '2026-12-02T08:00:00Z',
  requestedByName: 'Anna',
  respondedAt: '2026-12-02T09:00:00Z',
  ...patch,
});

const grant = (...keys: string[]) => new PrivilegeSet(keys.map((k) => ({ key: k, unrestricted: true, storeIds: [], employeeIds: [] })));

describe('store key helpers', () => {
  it('tells every step of the history in German', () => {
    expect(transferText(transfer({ status: 'Accepted' }))).toBe('Anna → Ben: übergeben und bestätigt');
    expect(transferText(transfer({ status: 'Declined' }))).toContain('abgelehnt');
    expect(transferText(transfer({ status: 'Cancelled' }))).toContain('zurückgenommen');
    expect(transferText(transfer({ status: 'Pending' }))).toContain('wartet auf Bestätigung');
    expect(transferText(transfer({ status: 'Assigned', fromId: null, fromName: null }))).toBe('Von der Verwaltung an Ben vergeben');
    expect(transferText(transfer({ status: 'Assigned' }))).toBe('Von der Verwaltung von Anna auf Ben gesetzt');
    expect(transferText(transfer({ toName: null }))).toContain('gelöschte Person');
  });

  it('wants two letters before it searches', () => {
    expect(searchProblem(' e ')).toContain('zwei Zeichen');
    expect(searchProblem('er')).toBeNull();
  });
});

describe('StoreKeyApi', () => {
  let api: StoreKeyApi;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    api = TestBed.inject(StoreKeyApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('goes to the right places and unwraps the envelope', async () => {
    const mine = api.mine();
    http.expectOne('/svc/portal/api/store-keys/mine').flush({ success: true, data: { held: [], incoming: [] } });
    expect(await mine).toEqual({ held: [], incoming: [] });

    const found = api.people('er');
    const search = http.expectOne((r) => r.url === '/svc/portal/api/store-keys/people');
    expect(search.request.params.get('query')).toBe('er');
    search.flush({ success: true, data: [{ id: 'b', name: 'Ben' }] });
    expect(await found).toEqual([{ id: 'b', name: 'Ben' }]);

    const handed = api.handOver('k1', 'b');
    const post = http.expectOne('/svc/portal/api/store-keys/k1/handover');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ toEmployeeId: 'b' });
    post.flush({ success: true, data: { id: 't1', toId: 'b', toName: 'Ben', requestedAt: 'x' } });
    await handed;

    const accepted = api.accept('t1');
    http.expectOne('/svc/portal/api/store-keys/transfers/t1/accept').flush({ success: true, data: {} });
    await accepted;
    const declined = api.decline('t1');
    http.expectOne('/svc/portal/api/store-keys/transfers/t1/decline').flush({ success: true, data: {} });
    await declined;
    const cancelled = api.cancel('t1');
    http.expectOne('/svc/portal/api/store-keys/transfers/t1/cancel').flush({ success: true, data: {} });
    await cancelled;
  });

  it('maintains the keys for the Head Office: create with a holder, rename or deactivate, assign', async () => {
    const created = api.create('s1', 'Hauptschlüssel', 'e1');
    const post = http.expectOne('/svc/portal/api/store-keys');
    expect(post.request.body).toEqual({ storeId: 's1', name: 'Hauptschlüssel', holderId: 'e1' });
    post.flush({ success: true, data: key({}) });
    await created;

    const withoutHolder = api.create('s1', 'Ersatz');
    const bare = http.expectOne('/svc/portal/api/store-keys');
    expect(bare.request.body).toEqual({ storeId: 's1', name: 'Ersatz', holderId: null });
    bare.flush({ success: true, data: key({ holder: null }) });
    await withoutHolder;

    const renamed = api.update('k1', { name: 'Neu', active: false });
    const put = http.expectOne('/svc/portal/api/store-keys/k1');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ name: 'Neu', active: false });
    put.flush({ success: true, data: key({}) });
    await renamed;

    const assigned = api.assign('k1', 'b');
    const assign = http.expectOne('/svc/portal/api/store-keys/k1/assign');
    expect(assign.request.body).toEqual({ employeeId: 'b' });
    assign.flush({ success: true, data: key({}) });
    await assigned;
  });
});

describe('StoreKeysPage', () => {
  let api: Record<'mine' | 'list' | 'ownStore' | 'history' | 'people' | 'handOver' | 'accept' | 'decline' | 'cancel', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<StoreKeysPage>;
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

  async function create(privileges: PrivilegeSet): Promise<void> {
    TestBed.configureTestingModule({
      providers: [
        { provide: StoreKeyApi, useValue: api },
        { provide: AuthService, useValue: { privileges: signal(privileges) } },
      ],
    });
    fixture = TestBed.createComponent(StoreKeysPage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  const mineOf = (patch: Partial<StoreKeyMine>): StoreKeyMine => ({ held: [], incoming: [], ...patch });

  beforeEach(() => {
    api = {
      mine: vi.fn().mockResolvedValue(mineOf({ held: [key({})] })),
      list: vi.fn().mockResolvedValue([key({}), key({ id: 'k2', storeId: 's2', storeNumber: '018', storeName: 'Ulm', name: 'Hintertür', holder: null, holderSince: null })]),
      ownStore: vi.fn().mockResolvedValue([key({ holder: { id: 'x', name: 'Anna Schmidt', left: false } })]),
      history: vi.fn().mockResolvedValue([transfer({}), transfer({ id: 't0', status: 'Assigned', fromId: null, fromName: null })]),
      people: vi.fn().mockResolvedValue([{ id: 'b', name: 'Ben Beispiel' }]),
      handOver: vi.fn().mockResolvedValue({ id: 't9', toId: 'b', toName: 'Ben Beispiel', requestedAt: 'x' }),
      accept: vi.fn().mockResolvedValue({}),
      decline: vi.fn().mockResolvedValue({}),
      cancel: vi.fn().mockResolvedValue({}),
    };
  });

  it('shows the own keys to a participant and nothing of the overview', async () => {
    await create(grant('storekey:handover-own'));

    expect(q('h1')!.textContent).toContain('Schlüssel');
    expect(all('[data-testid="held-name"]').map((x) => x.textContent!.trim())).toEqual(['Ladenschlüssel']);
    expect(q('[data-testid="all"]')).toBeNull();
    expect(api.list).not.toHaveBeenCalled();
  });

  it('shows everybody who holds the keys of the own store, even without the privilege to read all', async () => {
    await create(grant('storekey:handover-own'));

    expect(api.ownStore).toHaveBeenCalled();
    expect(q('[data-testid="own-holder"]')!.textContent).toContain('Anna Schmidt');
    expect(q('[data-testid="all"]')).toBeNull();
  });

  it('says so when the person holds no key', async () => {
    api.mine.mockResolvedValue(mineOf({}));
    await create(grant('storekey:handover-own'));

    expect(q('[data-testid="none-held"]')!.textContent).toContain('keinen digitalen Schlüssel');
  });

  it('hands a key over only after the person is chosen and the question is answered', async () => {
    await create(grant('storekey:handover-own'));

    await click(q('[data-action="hand-over"]'));
    q<HTMLInputElement>('[data-testid="person-search"]')!.value = 'be';
    q<HTMLInputElement>('[data-testid="person-search"]')!.dispatchEvent(new Event('input'));
    await click(q('[data-action="person-search"]'));
    expect(api.people).toHaveBeenCalledWith('be', false);
    await click(q('[data-testid="person-hit"]'));

    expect(q('[data-testid="recipient-name"]')!.textContent).toContain('Ben Beispiel');
    expect(api.handOver).not.toHaveBeenCalled();
    await click(q('[data-action="confirm-hand-over"]'));
    expect(api.handOver).toHaveBeenCalledWith('k1', 'b');
    expect(root.textContent).toContain('sobald Ben Beispiel den Erhalt bestätigt');
    expect(q('[data-testid="key-animation"]')).not.toBeNull();
    await click(q('[data-testid="key-animation"]'));
    expect(q('[data-testid="key-animation"]')).toBeNull();
    expect(q('[data-testid="hand-over-box"]')).toBeNull();
  });

  it('can drop the handover before it is sent', async () => {
    await create(grant('storekey:handover-own'));
    await click(q('[data-action="hand-over"]'));

    await click(q('[data-action="cancel-hand-over"]'));

    expect(q('[data-testid="hand-over-box"]')).toBeNull();
    expect(api.handOver).not.toHaveBeenCalled();
  });

  it('shows a waiting handover and lets the holder take it back', async () => {
    api.mine.mockResolvedValue(mineOf({ held: [key({ pending: { id: 't5', toId: 'b', toName: 'Ben Beispiel', requestedAt: 'x' } })] }));
    await create(grant('storekey:handover-own'));

    expect(q('[data-testid="held-pending"]')!.textContent).toContain('Ben Beispiel');
    expect(q('[data-action="hand-over"]')).toBeNull();
    await click(q('[data-action="cancel"]'));

    expect(api.cancel).toHaveBeenCalledWith('t5');
  });

  it('asks the recipient to confirm or decline and tells what happens', async () => {
    api.mine.mockResolvedValue(
      mineOf({ incoming: [{ transferId: 't7', keyId: 'k1', keyName: 'Ladenschlüssel', storeId: 's1', storeNumber: '017', storeName: 'Augsburg', fromId: 'a', fromName: 'Anna', requestedAt: 'x' }] }),
    );
    await create(grant('storekey:handover-own'));

    expect(q('[data-testid="incoming-item"]')!.textContent).toContain('von Anna');
    await click(q('[data-action="accept"]'));
    expect(api.accept).toHaveBeenCalledWith('t7');
    expect(root.textContent).toContain('Du hast „Ladenschlüssel“ erhalten');

    await click(q('[data-action="decline"]'));
    expect(api.decline).toHaveBeenCalledWith('t7');
  });

  it('shows the readers who holds which key, with a filter by store and the history', async () => {
    await create(grant('storekey:read'));

    expect(api.mine).not.toHaveBeenCalled();
    expect(all('[data-testid="all-name"]').map((x) => x.textContent!.trim())).toEqual(['Ladenschlüssel', 'Hintertür']);
    expect(all('[data-testid="all-holder"]')[0].textContent).toContain('Erika Mustermann');
    expect(all('[data-testid="all-holder"]')[1].textContent).toContain('Niemand hat diesen Schlüssel');

    const filter = q<HTMLSelectElement>('[data-testid="store-filter"]')!;
    filter.value = 's2';
    filter.dispatchEvent(new Event('change'));
    await settle();
    expect(all('[data-testid="all-name"]').map((x) => x.textContent!.trim())).toEqual(['Hintertür']);

    await click(q('[data-action="history"]'));
    expect(api.history).toHaveBeenCalledWith('k2');
    expect(all('[data-testid="history"] li')).toHaveLength(2);
  });

  it('warns when the holder has left the company', async () => {
    api.list.mockResolvedValue([key({ holder: { id: 'x', name: 'Ben Beispiel', left: true } })]);
    await create(grant('storekey:read'));

    expect(q('[data-testid="all-left"]')!.textContent).toContain('zurückholen');
  });
});
