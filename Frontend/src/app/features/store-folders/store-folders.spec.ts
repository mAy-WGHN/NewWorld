import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { StoreFolderApi, StoreFolderList } from './store-folder.api';
import { StoreFoldersPage } from './store-folders.page';

const list = (canManage: boolean): StoreFolderList => ({
  canManage,
  items: [
    { storeId: 's10', number: '0010', name: 'Augsburg Oberhausen', url: 'https://wintergerst.sharepoint.com/a', isOwn: true },
    { storeId: 's12', number: '0012', name: 'Augsburg HBF', url: 'https://wintergerst.sharepoint.com/b', isOwn: false },
  ],
});

describe('StoreFoldersPage', () => {
  let api: Record<'list' | 'admin' | 'save' | 'remove', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<StoreFoldersPage>;
  let root: HTMLElement;

  async function settle(): Promise<void> {
    for (let i = 0; i < 4; i++) {
      await fixture.whenStable();
      await new Promise((r) => setTimeout(r));
    }
  }

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: StoreFolderApi, useValue: api }] });
    fixture = TestBed.createComponent(StoreFoldersPage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const all = (s: string) => [...root.querySelectorAll<HTMLElement>(s)];

  beforeEach(() => {
    api = {
      list: vi.fn().mockResolvedValue(list(false)),
      admin: vi.fn().mockResolvedValue([
        { storeId: 's10', number: '0010', name: 'Augsburg Oberhausen', url: 'https://wintergerst.sharepoint.com/a' },
        { storeId: 's11', number: '0011', name: 'Neu', url: null },
      ]),
      save: vi.fn().mockResolvedValue({}),
      remove: vi.fn().mockResolvedValue(undefined),
    };
  });

  it('shows the folders as links that open in a new tab and marks the own store', async () => {
    await create();

    const folders = all('[data-testid="folder"]');
    expect(folders).toHaveLength(2);
    const open = folders[0].querySelector<HTMLAnchorElement>('[data-action="open"]')!;
    expect(open.getAttribute('href')).toBe('https://wintergerst.sharepoint.com/a');
    expect(open.target).toBe('_blank');
    expect(open.rel).toContain('noopener');
    expect(folders[0].querySelector('[data-testid="own"]')).not.toBeNull();
    expect(folders[1].querySelector('[data-testid="own"]')).toBeNull();
    expect(q('[data-testid="manage"]')).toBeNull();
    expect(api.admin).not.toHaveBeenCalled();
  });

  it('says so when no folder is stored for the person', async () => {
    api.list.mockResolvedValue({ canManage: false, items: [] });
    await create();

    expect(q('[data-testid="empty"]')).not.toBeNull();
  });

  it('lets those who maintain the links enter, change and remove them', async () => {
    api.list.mockResolvedValue(list(true));
    await create();
    const rows = all('[data-testid="manage-row"]');
    expect(rows).toHaveLength(2);
    expect(rows[0].querySelector('[data-action="remove"]')).not.toBeNull();
    expect(rows[1].querySelector('[data-action="remove"]')).toBeNull(); // no link yet

    const input = rows[1].querySelector<HTMLInputElement>('[data-testid="url"]')!;
    input.value = 'https://wintergerst.sharepoint.com/neu';
    input.dispatchEvent(new Event('input'));
    await settle();
    all('[data-testid="manage-row"]')[1].querySelector<HTMLButtonElement>('[data-action="save"]')!.click();
    await settle();
    expect(api.save).toHaveBeenCalledWith('s11', 'https://wintergerst.sharepoint.com/neu');
    expect(q('[data-testid="status"]')!.textContent).toContain('gespeichert');

    all('[data-testid="manage-row"]')[0].querySelector<HTMLButtonElement>('[data-action="remove"]')!.click();
    await settle();
    expect(api.remove).toHaveBeenCalledWith('s10');
  });

  it('wants a link before saving and tells what the service refuses', async () => {
    api.list.mockResolvedValue(list(true));
    await create();
    all('[data-testid="manage-row"]')[1].querySelector<HTMLButtonElement>('[data-action="save"]')!.click();
    await settle();
    expect(api.save).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('Freigabelink');

    api.save.mockRejectedValue(new HttpErrorResponse({ status: 422, error: { success: false, message: 'x', errors: [{ field: 'url', message: 'Bitte einen vollständigen Link angeben, der mit https:// beginnt.' }] } }));
    const input = all('[data-testid="manage-row"]')[0].querySelector<HTMLInputElement>('[data-testid="url"]')!;
    input.value = 'http://x';
    input.dispatchEvent(new Event('input'));
    await settle();
    all('[data-testid="manage-row"]')[0].querySelector<HTMLButtonElement>('[data-action="save"]')!.click();
    await settle();
    expect(q('[data-testid="error"]')!.textContent).toContain('https://');
  });
});
