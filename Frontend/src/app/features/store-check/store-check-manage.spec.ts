import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { Statistics, StoreCheckApi, Template } from './store-check.api';
import { StoreCheckManagePage } from './store-check-manage.page';
import { StoreCheckStatisticView } from './store-check-statistic.view';

const template: Template = {
  version: 2,
  changedAt: '2026-12-28T10:00:00+00:00',
  changedBy: 'Erika',
  sections: [{ key: 'exterior', title: 'Außenwirkung', scope: 'all', hint: null, items: [{ key: 'exterior.1', text: 'Erkennbar', photo: true }] }],
};

const statistics: Statistics = {
  from: '2025-12-30',
  to: '2026-12-29',
  checks: 1,
  visitedStores: 1,
  percent: 50,
  warn: 0,
  bad: 1,
  stores: [
    { storeId: 'a', number: '017', name: 'Augsburg', checks: 1, lastVisit: '2026-12-01', lastPercent: 50, percent: 50, warn: 0, bad: 1, findings: [{ visitDate: '2026-12-01', section: 'Außenwirkung', text: 'Erkennbar' }] },
    { storeId: 'b', number: '018', name: 'Ulm', checks: 0, lastVisit: null, lastPercent: null, percent: null, warn: 0, bad: 0, findings: [] },
  ],
  sections: [],
  points: [{ key: 'exterior.1', text: 'Erkennbar', section: 'Außenwirkung', ok: 1, warn: 0, bad: 1 }],
  months: [],
};

async function settle(fixture: ComponentFixture<unknown>): Promise<void> {
  for (let i = 0; i < 4; i++) {
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r));
  }
}

async function create<T>(type: new () => T, api: object): Promise<{ root: HTMLElement; click: (s: string) => Promise<void> }> {
  TestBed.configureTestingModule({ providers: [{ provide: StoreCheckApi, useValue: api }] });
  const fixture = TestBed.createComponent(type);
  const root = fixture.nativeElement as HTMLElement;
  await settle(fixture);
  return {
    root,
    click: async (s) => {
      root.querySelector<HTMLElement>(s)!.click();
      await settle(fixture);
    },
  };
}

describe('StoreCheckManagePage', () => {
  it('saves a new point without a key on the version it loaded', async () => {
    const api = { template: vi.fn().mockResolvedValue(template), saveTemplate: vi.fn().mockResolvedValue({ ...template, version: 3 }) };
    const { root, click } = await create(StoreCheckManagePage, api);
    expect(root.querySelector<HTMLButtonElement>('[data-action="save"]')!.disabled).toBe(true);

    await click('[data-action="add-item"]');
    await click('[data-action="save"]');

    const [version, sections] = api.saveTemplate.mock.calls[0];
    expect(version).toBe(2);
    expect(sections[0].items.map((i: { key: string | null }) => i.key)).toEqual(['exterior.1', null]);
    expect(root.querySelector('[data-testid="version"]')!.textContent).toContain('Version 3');
  });
});

describe('StoreCheckStatisticView', () => {
  it('shows the figures with stores that were never visited first', async () => {
    const api = { statistics: vi.fn().mockResolvedValue(statistics) };
    const { root } = await create(StoreCheckStatisticView, api);

    expect(api.statistics).toHaveBeenCalledWith('', '');
    const rows = [...root.querySelectorAll('[data-testid="store-row"]')].map((r) => r.textContent!);
    expect(rows[0]).toContain('nicht besucht');
    expect(rows[1]).toContain('50 %');
    expect(root.querySelector('[data-testid="point-row"]')!.textContent).toContain('Erkennbar');
  });

  it('opens the points that need action by store from the figure', async () => {
    const api = { statistics: vi.fn().mockResolvedValue(statistics) };
    const { click } = await create(StoreCheckStatisticView, api);
    expect(document.querySelector('[data-testid="bad-dialog"]')).toBeNull();

    await click('[data-testid="open-bad"]');

    const stores = [...document.querySelectorAll('[data-testid="bad-store"]')];
    expect(stores).toHaveLength(1);
    expect(stores[0].textContent).toContain('017 Augsburg');
    expect(stores[0].textContent).toContain('01.12.2026');
    expect(stores[0].textContent).toContain('Erkennbar');
    TestBed.inject(MatDialog).closeAll();
  });
});
