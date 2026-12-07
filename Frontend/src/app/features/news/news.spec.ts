import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AuthService } from '../../core/auth/auth.service';
import { PrivilegeSet } from '../../core/auth/privileges';
import { NewsApi, NewsDraft, NewsPeriod, NewsPost, NewsUnreadService, periodLabel, periodStart, shiftPeriod, weekNumber } from './news.api';
import { NewsWritePage } from './news-write.page';
import { NewsPage } from './news.page';

const grant = (...keys: string[]) => new PrivilegeSet(keys.map((key) => ({ key, unrestricted: true, storeIds: [], employeeIds: [] })));

describe('courier dates', () => {
  it('knows where a period begins', () => {
    expect(periodStart('day', '2026-12-24')).toBe('2026-12-24');
    expect(periodStart('week', '2026-12-24')).toBe('2026-12-21'); // a Thursday
    expect(periodStart('week', '2026-12-27')).toBe('2026-12-21'); // the Sunday belongs to the week of the Monday before
    expect(periodStart('week', '2027-01-01')).toBe('2026-12-28'); // over the change of the year
    expect(periodStart('month', '2028-02-29')).toBe('2028-02-01');
  });

  it('moves a period back and forward', () => {
    expect(shiftPeriod('day', '2026-12-31', 1)).toBe('2027-01-01');
    expect(shiftPeriod('day', '2026-03-01', -1)).toBe('2026-02-28');
    expect(shiftPeriod('day', '2028-03-01', -1)).toBe('2028-02-29'); // leap year
    expect(shiftPeriod('week', '2026-12-24', 1)).toBe('2026-12-28');
    expect(shiftPeriod('week', '2026-12-24', -1)).toBe('2026-12-14');
    expect(shiftPeriod('month', '2026-12-15', 1)).toBe('2027-01-01');
    expect(shiftPeriod('month', '2027-01-31', -1)).toBe('2026-12-01'); // the 31st does not run into February
    expect(shiftPeriod('month', '2026-01-31', 1)).toBe('2026-02-01');
  });

  it('counts calendar weeks the ISO way', () => {
    expect(weekNumber('2026-10-23')).toBe(43);
    expect(weekNumber('2027-01-01')).toBe(53); // 2026 has 53 weeks, the 1st of January 2027 is a Friday
    expect(weekNumber('2026-01-01')).toBe(1);
    expect(weekNumber('2024-12-30')).toBe(1); // Monday that already belongs to week 1 of 2025
  });

  it('writes the period for the screen', () => {
    expect(periodLabel('day', '2026-10-23', '2026-10-23')).toBe('Freitag, 23.10.2026');
    expect(periodLabel('day', '2026-10-25', '2026-10-25')).toBe('Sonntag, 25.10.2026');
    expect(periodLabel('week', '2026-10-19', '2026-10-25')).toBe('KW 43 · 19.10. bis 25.10.2026');
    expect(periodLabel('month', '2026-10-01', '2026-10-31')).toBe('Oktober 2026');
  });
});

const post = (patch: Partial<NewsPost> = {}): NewsPost => ({
  id: 'p1',
  title: 'Outlook ist gestört',
  content: { type: 'doc', content: [{ type: 'paragraph', content: [{ type: 'text', text: 'Wir arbeiten daran.' }] }] },
  scope: 'day',
  periodStart: '2026-12-01',
  periodEnd: '2026-12-01',
  important: false,
  status: 'published',
  authorName: 'Anna Admin',
  publishedAt: '2026-12-01T08:00:00Z',
  updatedAt: '2026-12-01T08:00:00Z',
  read: false,
  canEdit: false,
  ...patch,
});

const period = (posts: NewsPost[], scope: NewsPeriod['scope'] = 'day', begun = true): NewsPeriod => ({ scope, start: '2026-12-01', end: '2026-12-01', begun, posts });

type Api = Record<'period' | 'markRead' | 'acknowledge' | 'acknowledgements' | 'unread' | 'mine' | 'save' | 'publish' | 'withdraw' | 'remove', ReturnType<typeof vi.fn>>;

function setup(api: Api, privileges = grant('news:read-own')) {
  TestBed.configureTestingModule({
    providers: [
      { provide: NewsApi, useValue: api },
      { provide: AuthService, useValue: { privileges: signal(privileges) } },
    ],
  });
}

async function settle(fixture: ComponentFixture<unknown>): Promise<void> {
  for (let i = 0; i < 4; i++) {
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r));
  }
}

describe('NewsPage', () => {
  let api: Api;
  let fixture: ComponentFixture<NewsPage>;
  let root: HTMLElement;

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const all = (s: string) => [...root.querySelectorAll<HTMLElement>(s)];
  const click = async (e: HTMLElement | null) => {
    e!.click();
    await settle(fixture);
  };

  async function create(): Promise<void> {
    setup(api);
    fixture = TestBed.createComponent(NewsPage);
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  }

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-01T10:00:00'));
    api = {
      period: vi.fn().mockResolvedValue(period([post({ id: 'a', important: true, title: 'Wichtig!' }), post({ id: 'b', title: 'Normal', read: true })])),
      markRead: vi.fn().mockResolvedValue(undefined),
      acknowledge: vi.fn().mockResolvedValue(undefined),
      acknowledgements: vi.fn(),
      unread: vi.fn().mockResolvedValue({ day: 0, week: 0, month: 0, total: 0 }),
      mine: vi.fn(),
      save: vi.fn(),
      publish: vi.fn(),
      withdraw: vi.fn(),
      remove: vi.fn(),
    };
  });

  afterEach(() => vi.useRealTimers());

  it('opens with the daily courier of today and shows the posts, important ones marked', async () => {
    await create();

    expect(api.period).toHaveBeenCalledWith('day', '2026-12-01');
    expect(q('[data-testid="period-title"]')!.textContent).toBe('Dienstag, 01.12.2026');
    const posts = all('[data-testid="post"]');
    expect(posts).toHaveLength(2);
    expect(posts[0].querySelector('[data-testid="important-mark"]')).not.toBeNull();
    expect(posts[0].textContent).toContain('Wir arbeiten daran.');
    expect(posts[1].querySelector('[data-testid="important-mark"]')).toBeNull();
  });

  it('marks what was not read as read, keeps "Neu" on the screen and refreshes the marks', async () => {
    await create();

    expect(api.markRead).toHaveBeenCalledWith(['a']);
    expect(all('[data-testid="new-mark"]')).toHaveLength(1); // only the one that was new
    expect(api.unread).toHaveBeenCalled();
    expect(TestBed.inject(NewsUnreadService).counts().total).toBe(0);
  });

  it('shows "Verstanden" on an important post that is not confirmed and records it with the service', async () => {
    await create();

    const important = all('[data-testid="post"]')[0];
    expect(important.querySelector('[data-action="acknowledge"]')).not.toBeNull();
    expect(all('[data-testid="post"]')[1].querySelector('[data-action="acknowledge"]')).toBeNull(); // an ordinary post needs none

    await click(important.querySelector('[data-action="acknowledge"]'));

    expect(api.acknowledge).toHaveBeenCalledWith('a');
    expect(all('[data-testid="post"]')[0].querySelector('[data-action="acknowledge"]')).toBeNull();
  });

  it('keeps the button and says so when the confirmation could not be saved', async () => {
    api.acknowledge.mockRejectedValue(new Error('down'));
    await create();

    await click(all('[data-testid="post"]')[0].querySelector('[data-action="acknowledge"]'));

    expect(all('[data-testid="post"]')[0].querySelector('[data-action="acknowledge"]')).not.toBeNull();
    expect(q('[data-testid="error"]')).not.toBeNull();
  });

  it('does not mark anything when everything is read', async () => {
    api.period.mockResolvedValue(period([post({ read: true })]));
    await create();

    expect(api.markRead).not.toHaveBeenCalled();
  });

  it('switches to the weekly and monthly courier and goes back and forward through the periods', async () => {
    await create();

    await click(q('[data-scope="week"]'));
    expect(api.period).toHaveBeenLastCalledWith('week', '2026-12-01');
    await click(q('[data-action="previous"]'));
    expect(api.period).toHaveBeenLastCalledWith('week', '2026-11-23');
    expect(q<HTMLButtonElement>('[data-action="next"]')!.disabled).toBe(false);

    await click(q('[data-action="today"]'));
    expect(api.period).toHaveBeenLastCalledWith('week', '2026-12-01');
    expect(q('[data-action="today"]')).toBeNull(); // already on the running period
    expect(q<HTMLButtonElement>('[data-action="next"]')!.disabled).toBe(true); // nothing after the running period

    await click(q('[data-scope="month"]'));
    await click(q('[data-action="previous"]'));
    expect(api.period).toHaveBeenLastCalledWith('month', '2026-11-01');
  });

  it('says so when a period has no posts, and when it has not begun', async () => {
    api.period.mockResolvedValue(period([]));
    await create();
    expect(q('[data-testid="no-posts"]')).not.toBeNull();

    api.period.mockResolvedValue(period([], 'day', false));
    await click(q('[data-action="previous"]'));
    expect(q('[data-testid="not-begun"]')).not.toBeNull();
  });

  it('tells what the service refuses', async () => {
    api.period.mockRejectedValue(new Error('down'));
    await create();

    expect(q('[data-testid="error"]')).not.toBeNull();
    expect(all('[data-testid="post"]')).toHaveLength(0);
  });
});

describe('NewsWritePage', () => {
  let api: Api;
  let fixture: ComponentFixture<NewsWritePage>;
  let root: HTMLElement;

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const all = (s: string) => [...root.querySelectorAll<HTMLElement>(s)];
  const click = async (e: HTMLElement | null) => {
    e!.click();
    await settle(fixture);
  };
  const type = async (s: string, value: string, event = 'input') => {
    const e = q<HTMLInputElement | HTMLSelectElement>(s)!;
    e.value = value;
    e.dispatchEvent(new Event(event));
    await settle(fixture);
  };

  const draftPost = post({ id: 'd1', title: 'Entwurf', status: 'draft', canEdit: true, read: true });
  const livePost = post({ id: 'l1', title: 'Live', status: 'published', canEdit: true, read: true });

  async function create(privileges = grant('news:write')): Promise<void> {
    setup(api, privileges);
    fixture = TestBed.createComponent(NewsWritePage);
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  }

  /** Fills the form of a new post (the editor content is set through the component's draft, as the editor would). */
  async function fillNew(): Promise<void> {
    await click(q('[data-action="new-post"]'));
    await type('[data-testid="post-title"]', 'Oktoberfest');
    const editor = fixture.debugElement.query((d) => d.name === 'app-faq-editor');
    editor.triggerEventHandler('changed', { type: 'doc', content: [{ type: 'paragraph', content: [{ type: 'text', text: 'Nächste Woche!' }] }] });
    await settle(fixture);
  }

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-01T10:00:00'));
    api = {
      period: vi.fn(),
      markRead: vi.fn(),
      acknowledge: vi.fn(),
      acknowledgements: vi.fn(),
      unread: vi.fn(),
      mine: vi.fn().mockResolvedValue([draftPost, livePost]),
      save: vi.fn().mockImplementation(async (d: NewsDraft) => post({ id: d.id ?? 'new', status: 'draft', title: d.title })),
      publish: vi.fn().mockResolvedValue(livePost),
      withdraw: vi.fn().mockResolvedValue(draftPost),
      remove: vi.fn().mockResolvedValue(undefined),
    };
  });

  afterEach(() => vi.useRealTimers());

  it('lists the own posts with their state and the right buttons', async () => {
    await create();

    const rows = all('[data-testid="my-post"]');
    expect(rows).toHaveLength(2);
    expect(rows[0].querySelector('[data-testid="post-status"]')!.textContent).toBe('Entwurf');
    expect(rows[0].querySelector('[data-action="release-ask"]')).not.toBeNull();
    expect(rows[0].querySelector('[data-action="withdraw"]')).toBeNull();
    expect(rows[1].querySelector('[data-testid="post-status"]')!.textContent).toBe('Freigegeben');
    expect(rows[1].querySelector('[data-action="withdraw"]')).not.toBeNull();
    expect(rows[1].querySelector('[data-action="release-ask"]')).toBeNull();
  });

  it('saves a draft only with a title and a text and does not release it', async () => {
    await create();
    await click(q('[data-action="new-post"]'));

    await click(q('[data-testid="post-save"]'));
    expect(api.save).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('Überschrift');

    await type('[data-testid="post-title"]', 'Oktoberfest');
    await click(q('[data-testid="post-save"]'));
    expect(api.save).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('Text');

    await fillNew();
    await type('[data-testid="post-scope"]', 'week', 'change');
    await type('[data-testid="post-date"]', '2026-12-08');
    await click(q('[data-testid="post-save"]'));

    expect(api.save).toHaveBeenCalledWith(expect.objectContaining({ id: null, title: 'Oktoberfest', scope: 'week', date: '2026-12-08', important: false }));
    expect(api.publish).not.toHaveBeenCalled();
    expect(q('[data-testid="status"]')!.textContent).toContain('gespeichert');
  });

  it('asks "Wirklich an alle freigeben?" before it releases and only then does it', async () => {
    await create();

    await click(all('[data-testid="my-post"]')[0].querySelector<HTMLElement>('[data-action="release-ask"]'));
    expect(q('wghn-confirm-bar')!.textContent).toContain('Wirklich an alle freigeben?');
    expect(api.publish).not.toHaveBeenCalled();

    await click(q('[data-action="cancel-release"]'));
    expect(q('wghn-confirm-bar')).toBeNull();
    expect(api.publish).not.toHaveBeenCalled();

    await click(all('[data-testid="my-post"]')[0].querySelector<HTMLElement>('[data-action="release-ask"]'));
    await click(q('[data-action="release"]'));
    expect(api.publish).toHaveBeenCalledWith('d1', false);
    expect(q('[data-testid="status"]')!.textContent).toContain('für alle freigegeben');
    expect(q('wghn-confirm-bar')).toBeNull();
  });

  it('can notify everybody, which is on by default for an important post', async () => {
    api.mine.mockResolvedValue([post({ id: 'imp', status: 'draft', important: true, canEdit: true })]);
    await create();

    await click(q('[data-action="release-ask"]'));
    expect(q<HTMLInputElement>('[data-testid="notify"]')!.checked).toBe(true);
    await click(q('[data-action="release"]'));
    expect(api.publish).toHaveBeenCalledWith('imp', true);
    expect(q('[data-testid="status"]')!.textContent).toContain('benachrichtigt');
  });

  it('saves and releases a new post in two steps with the same question', async () => {
    await create();
    await fillNew();

    await click(q('[data-testid="post-save-release"]'));
    expect(api.save).toHaveBeenCalledTimes(1);
    expect(api.publish).not.toHaveBeenCalled(); // the question first
    expect(q('wghn-confirm-bar')!.textContent).toContain('Wirklich an alle freigeben?');

    await click(q('[data-testid="notify"]'));
    await click(q('[data-action="release"]'));
    expect(api.publish).toHaveBeenCalledWith('new', true);
  });

  it('pulls a released post back and deletes after asking', async () => {
    await create();

    await click(all('[data-testid="my-post"]')[1].querySelector<HTMLElement>('[data-action="withdraw"]'));
    expect(api.withdraw).toHaveBeenCalledWith('l1');

    await click(all('[data-testid="my-post"]')[0].querySelector<HTMLElement>('[data-action="delete-ask"]'));
    expect(api.remove).not.toHaveBeenCalled();
    await click(q('[data-action="delete"]'));
    expect(api.remove).toHaveBeenCalledWith('d1');
  });

  it('edits a post: its values are in the form', async () => {
    api.mine.mockResolvedValue([post({ id: 'w', title: 'Aktion XYZ', scope: 'week', periodStart: '2026-12-07', important: true, status: 'draft', canEdit: true })]);
    await create();

    await click(q('[data-action="edit"]'));

    expect(q<HTMLInputElement>('[data-testid="post-title"]')!.value).toBe('Aktion XYZ');
    expect(q<HTMLSelectElement>('[data-testid="post-scope"]')!.value).toBe('week');
    expect(q<HTMLInputElement>('[data-testid="post-date"]')!.value).toBe('2026-12-07');
    expect(q<HTMLInputElement>('[data-testid="post-important"]')!.checked).toBe(true);
    await click(q('[data-testid="post-save"]'));
    expect(api.save).toHaveBeenCalledWith(expect.objectContaining({ id: 'w' }));
  });

  it('shows the author of each post to the manager and says so when there are no posts', async () => {
    await create(grant('news:write', 'news:manage'));
    expect(all('[data-testid="my-post"]')[0].textContent).toContain('von Anna Admin');

    api.mine.mockResolvedValue([]);
    TestBed.resetTestingModule();
    await create();
    expect(q('[data-testid="no-posts"]')).not.toBeNull();
  });
});
