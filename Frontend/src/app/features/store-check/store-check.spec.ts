import { ComponentFixture, TestBed } from '@angular/core/testing';
import {
  Form,
  StoreCheck,
  StoreCheckApi,
  emptyContent,
  formatDate,
  progress,
  reportText,
  sectionsFor,
} from './store-check.api';
import { StoreCheckPage } from './store-check.page';

const form: Form = {
  today: '2026-12-28',
  stores: [{ id: 's1', number: '017', name: 'Augsburg' }],
  figures: [{ key: 'revenue', label: 'Umsatz (€)' }],
  sections: [
    {
      key: 'exterior',
      title: 'Außenwirkung',
      scope: 'all',
      hint: null,
      items: [{ key: 'exterior.1', text: 'Von außen erkennbar', photo: true }],
    },
    {
      key: 'stock',
      title: 'Warenbestand',
      scope: 'shop',
      hint: null,
      items: [{ key: 'stock.1', text: 'Artikel verfügbar', photo: false }],
    },
    {
      key: 'advice',
      title: 'Beratung',
      scope: 'vaping',
      hint: null,
      items: [{ key: 'advice.1', text: 'Anliegen geklärt', photo: false }],
    },
  ],
};

const check = (patch: Partial<StoreCheck> = {}): StoreCheck => ({
  id: 'c1',
  storeId: 's1',
  storeNumber: '017',
  storeName: 'Augsburg',
  type: 'vaping',
  visitDate: '2026-12-28',
  status: 'draft',
  auditor: 'Ben Beispiel',
  version: 1,
  canEdit: true,
  completedAt: null,
  content: emptyContent(),
  photos: [],
  sections: form.sections,
  ...patch,
});

describe('store check helpers', () => {
  it('gives each store type its sections', () => {
    expect(sectionsFor(form.sections, 'vaping').map((s) => s.key)).toEqual(['exterior', 'advice']);
    expect(sectionsFor(form.sections, 'kiosk').map((s) => s.key)).toEqual(['exterior', 'stock']);
    expect(sectionsFor(form.sections, 'mixed').map((s) => s.key)).toEqual(['exterior', 'stock']);
  });

  it('counts only the points of the shown sections', () => {
    expect(
      progress(sectionsFor(form.sections, 'vaping'), { 'exterior.1': 'bad', 'stock.1': 'ok' }),
    ).toEqual({ total: 2, rated: 1, ok: 0, warn: 0, bad: 1 });
  });

  it('writes the report with open points and figures for shops only', () => {
    const text = reportText(
      check({
        content: {
          ...emptyContent(),
          answers: { 'exterior.1': 'warn' },
          itemNotes: { 'exterior.1': 'Schild' },
        },
      }),
      form.sections,
      form.figures,
    );
    expect(text).toContain('[Verbesserungsbedarf] Von außen erkennbar');
    expect(text).toContain('Info zur Nacharbeitung: Schild');
    expect(text).toContain('[Offen] Anliegen geklärt');
    expect(text).not.toContain('KENNZAHLEN');
    expect(reportText(check({ type: 'kiosk' }), form.sections, form.figures)).toContain(
      'Umsatz (€)',
    );
    expect(formatDate('2028-02-29')).toBe('29.02.2028');
  });
});

async function settle(fixture: ComponentFixture<unknown>): Promise<void> {
  for (let i = 0; i < 4; i++) {
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r));
  }
}

describe('StoreCheckPage', () => {
  type Api = Record<
    | 'form'
    | 'list'
    | 'load'
    | 'create'
    | 'save'
    | 'complete'
    | 'remove'
    | 'addPhoto'
    | 'photo'
    | 'removePhoto',
    ReturnType<typeof vi.fn>
  >;
  let api: Api;
  let fixture: ComponentFixture<StoreCheckPage>;
  let root: HTMLElement;

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const click = async (s: string) => {
    q<HTMLElement>(s)!.click();
    await settle(fixture);
  };

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: StoreCheckApi, useValue: api }] });
    fixture = TestBed.createComponent(StoreCheckPage);
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  }

  beforeEach(() => {
    api = {
      form: vi.fn().mockResolvedValue(form),
      list: vi.fn().mockResolvedValue([]),
      load: vi.fn(),
      create: vi.fn().mockResolvedValue(check()),
      save: vi.fn().mockImplementation(async () => check({ version: 2 })),
      complete: vi
        .fn()
        .mockResolvedValue(check({ status: 'completed', canEdit: false, version: 3 })),
      remove: vi.fn(),
      addPhoto: vi.fn(),
      photo: vi.fn(),
      removePhoto: vi.fn(),
    };
  });

  it('starts a visit with the only store preselected', async () => {
    await create();
    await click('[data-testid="start"]');

    expect(api.create).toHaveBeenCalledWith('s1', 'vaping', '2026-12-28');
    expect(q('[data-testid="section-advice"]')).not.toBeNull();
    expect(q('[data-testid="section-stock"]')).toBeNull();
    expect(q('[data-testid="figures"]')).toBeNull();
  });

  it('saves the rating before it completes, with the version of that save', async () => {
    await create();
    await click('[data-testid="start"]');
    await click('[data-testid="item-exterior.1"] [data-rating="bad"]');
    expect(q('[data-testid="progress-card"]')!.textContent).toContain('/ 2 bewertet');
    expect(q('[data-testid="count-bad"]')!.textContent!.trim()).toBe('1');
    await click('[data-action="complete"]');
    await click('[data-action="complete-yes"]');

    expect(api.save).toHaveBeenCalledWith(
      'c1',
      1,
      'vaping',
      '2026-12-28',
      expect.objectContaining({ answers: { 'exterior.1': 'bad' } }),
    );
    expect(api.complete).toHaveBeenCalledWith('c1', 2);
    expect(q('[data-testid="report"]')).not.toBeNull();
    expect(q('[data-action="edit"]')).toBeNull();
  });

  it('offers no new visit to somebody who may only read', async () => {
    api.form.mockResolvedValue({ ...form, stores: [] });
    await create();

    expect(q('[data-testid="new-check"]')).toBeNull();
    expect(q('[data-testid="no-checks"]')).not.toBeNull();
  });
});
