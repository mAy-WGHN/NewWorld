import { ComponentFixture, TestBed } from '@angular/core/testing';
import { NewsAcknowledgements, NewsApi, NewsStatisticItem } from './news.api';
import { NewsStatisticView } from './news-statistic.view';

const item = (patch: Partial<NewsStatisticItem> = {}): NewsStatisticItem => ({
  id: 'w1',
  title: 'Outlook gestört',
  scope: 'day',
  periodStart: '2026-12-01',
  periodEnd: '2026-12-01',
  publishedAt: '2026-12-01T08:00:00Z',
  authorName: 'Anna Admin',
  total: 3,
  acknowledged: 1,
  ...patch,
});

const detail: NewsAcknowledgements = {
  postId: 'w1',
  title: 'Outlook gestört',
  publishedAt: '2026-12-01T08:00:00Z',
  total: 3,
  acknowledged: 1,
  people: [
    { employeeId: 'e1', name: 'Ben Beispiel', personnelNumber: '10001', store: '017 Augsburg', acknowledgedAt: null, readAt: '2026-12-01T09:00:00Z' },
    { employeeId: 'e2', name: 'Cora Muster', personnelNumber: '10002', store: null, acknowledgedAt: null, readAt: null },
    { employeeId: 'e3', name: 'Dana Probe', personnelNumber: '10003', store: '018 München', acknowledgedAt: '2026-12-01T09:30:00Z', readAt: '2026-12-01T09:30:00Z' },
  ],
};

describe('NewsStatisticView', () => {
  let api: { statistics: ReturnType<typeof vi.fn>; acknowledgements: ReturnType<typeof vi.fn> };
  let fixture: ComponentFixture<NewsStatisticView>;
  let root: HTMLElement;

  const all = (s: string) => [...root.querySelectorAll<HTMLElement>(s)];
  const q = (s: string) => root.querySelector<HTMLElement>(s);
  const settle = async () => {
    for (let i = 0; i < 4; i++) {
      await fixture.whenStable();
      await new Promise((r) => setTimeout(r));
    }
  };
  const click = async (e: HTMLElement | null) => {
    e!.click();
    await settle();
  };

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: NewsApi, useValue: api }] });
    fixture = TestBed.createComponent(NewsStatisticView);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  beforeEach(() => {
    api = { statistics: vi.fn().mockResolvedValue([item(), item({ id: 'w2', title: 'Alles bestätigt', total: 2, acknowledged: 2 })]), acknowledgements: vi.fn().mockResolvedValue(detail) };
  });

  it('lists the important posts with "X von Y haben bestätigt" and does not load the people with the list', async () => {
    await create();

    const posts = all('[data-testid="statistic-post"]');
    expect(posts).toHaveLength(2);
    expect(posts[0].querySelector('[data-testid="post-summary"]')!.textContent).toContain('1 von 3 haben bestätigt');
    expect(posts[1].querySelector('[data-testid="post-summary"]')!.textContent).toContain('2 von 2');
    expect(api.acknowledgements).not.toHaveBeenCalled();
    expect(q('[data-testid="detail"]')).toBeNull();
  });

  it('shows who is still missing on demand, the open ones with what they saw', async () => {
    await create();

    await click(all('[data-testid="statistic-post"]')[0].querySelector('[data-action="missing"]'));

    expect(api.acknowledgements).toHaveBeenCalledWith('w1');
    const rows = all('[data-testid="detail-row"]');
    expect(rows.map((r) => r.getAttribute('data-acknowledged'))).toEqual(['false', 'false']);
    expect(rows[0].textContent).toContain('Ben Beispiel');
    expect(rows[0].textContent).toContain('nur gesehen');
    expect(rows[1].textContent).toContain('noch nicht gesehen');
  });

  it('switches between the open, the confirmed and all without asking again, and closes with the same button', async () => {
    await create();
    const post = all('[data-testid="statistic-post"]')[0];
    await click(post.querySelector('[data-action="missing"]'));

    await click(q('[data-filter="done"]'));
    expect(all('[data-testid="detail-row"]')).toHaveLength(1);
    expect(q('[data-testid="detail-row"]')!.textContent).toContain('Dana Probe');
    await click(q('[data-filter="all"]'));
    expect(all('[data-testid="detail-row"]')).toHaveLength(3);
    expect(api.acknowledgements).toHaveBeenCalledTimes(1);

    await click(post.querySelector('[data-action="missing"]')); // a different part on the open detail: stays open, shows the open ones
    expect(q('[data-testid="detail"]')).not.toBeNull();
    expect(all('[data-testid="detail-row"]')).toHaveLength(2);
    await click(post.querySelector('[data-action="missing"]')); // the same again: closes
    expect(q('[data-testid="detail"]')).toBeNull();
  });

  it('says so when there are no important posts', async () => {
    api.statistics.mockResolvedValue([]);
    await create();

    expect(q('[data-testid="no-posts"]')).not.toBeNull();
  });
});
