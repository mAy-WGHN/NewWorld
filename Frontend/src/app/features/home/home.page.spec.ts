import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { PrivilegeSet } from '../../core/auth/privileges';
import { NotificationsService } from '../../core/notifications.service';
import { ProfileService } from '../../core/profile.service';
import { Absence } from '../absences/absence-models';
import { AbsencesApi } from '../absences/absences.api';
import { NewsApi, NewsPeriod, NewsPost } from '../news/news.api';
import { OfficeHoursApi, Upcoming } from '../office-hours/office-hours.api';
import { HomeApi } from './home.api';
import { HomePage } from './home.page';

const grant = (...keys: string[]) => new PrivilegeSet(keys.map((key) => ({ key, unrestricted: true, storeIds: [], employeeIds: [] })));

const vacation: Absence = { id: 'v1', employeeId: 'e1', type: 'Vacation', status: 'Approved', from: '2099-04-24', to: '2099-04-28', certificateStatus: null, certifiedThrough: null };
const sickWithoutAu: Absence = { id: 's1', employeeId: 'e1', type: 'Sickness', status: 'Reported', from: '2099-01-02', to: null, certificateStatus: 'Missing', certifiedThrough: null };

describe('HomePage', () => {
  let fixture: ComponentFixture<HomePage>;
  let root: HTMLElement;
  const privileges = signal(grant());
  const firstName = signal<string | null>('Mehmet');
  const unread = signal<number | null>(0);
  let absences: ReturnType<typeof vi.fn>;
  let pending: ReturnType<typeof vi.fn>;
  let upcoming: ReturnType<typeof vi.fn>;
  let newsPeriod: ReturnType<typeof vi.fn>;
  let newsApi: { period: ReturnType<typeof vi.fn>; markRead?: ReturnType<typeof vi.fn> };

  async function create(): Promise<void> {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: { privileges } },
        { provide: ProfileService, useValue: { firstName } },
        { provide: NotificationsService, useValue: { unread } },
        { provide: AbsencesApi, useValue: { list: absences } },
        { provide: HomeApi, useValue: { pendingApprovals: pending } },
        { provide: OfficeHoursApi, useValue: { upcoming } },
        { provide: NewsApi, useValue: newsApi },
      ],
    });
    fixture = TestBed.createComponent(HomePage);
    root = fixture.nativeElement as HTMLElement;
    for (let i = 0; i < 4; i++) {
      await fixture.whenStable();
      await new Promise((r) => setTimeout(r));
    }
  }

  const text = () => root.textContent ?? '';
  const q = (selector: string) => root.querySelector(selector);
  const links = () => [...root.querySelectorAll('a')].map((a) => a.textContent?.trim());

  beforeEach(() => {
    privileges.set(grant('absence:read-own', 'absence:create-own'));
    firstName.set('Mehmet');
    unread.set(0);
    absences = vi.fn().mockResolvedValue([]);
    pending = vi.fn().mockResolvedValue(0);
    upcoming = vi.fn().mockResolvedValue([]);
    newsPeriod = vi.fn().mockResolvedValue({ scope: 'day', start: '2026-12-01', end: '2026-12-01', begun: true, posts: [] } satisfies NewsPeriod);
    newsApi = { period: newsPeriod };
  });

  it('greets the person by first name', async () => {
    await create();

    expect(q('h1')!.textContent).toContain('Hallo Mehmet!');
  });

  it('greets without a name if none is known', async () => {
    firstName.set(null);
    await create();

    expect(q('h1')!.textContent?.trim()).toMatch(/^Hallo!/);
  });

  it('shows the four areas of the portal', async () => {
    await create();

    for (const title of ['Erledigen', 'Finden', 'Lernen', 'Mein Bereich']) {
      expect(text()).toContain(title);
    }
  });

  it('shows the extra areas for leaders only when one of their links is open to the person', async () => {
    await create();
    expect(text()).not.toContain('Team und Personal');
    expect(text()).not.toContain('Filialbetrieb');
    TestBed.resetTestingModule();

    privileges.set(grant('absence:approve', 'cashregister:read'));
    await create();
    expect(text()).toContain('Team und Personal');
    expect(links()).toContain('Genehmigungen');
    expect(text()).toContain('Filialbetrieb');
    expect(links()).toContain('Kassenregister');
  });

  it('offers quick links only for what the person may open', async () => {
    await create();

    expect(links()).toContain('Krankmeldungen');
    expect(root.querySelector('a[href="/my-sick-notes"]')!.textContent).toContain('Krankmeldungen');
    expect(links()).toContain('Urlaub beantragen');
    expect(root.querySelector('a[href="/my-vacation"]')!.textContent).toContain('Urlaub beantragen');
    expect(links()).toContain('Meine Abwesenheiten');
    expect(links()).toContain('FAQ');
    expect(links()).not.toContain('Genehmigungen');
    expect(links()).not.toContain('Arbeitszeitkonto');
  });

  it('offers Berichtsheft and Kassenregister only with their privileges', async () => {
    await create();
    expect(links()).not.toContain('Berichtsheft');
    expect(links()).not.toContain('Kassenregister');
    TestBed.resetTestingModule();

    privileges.set(grant('logbook:review', 'cashregister:read'));
    await create();
    expect(root.querySelector('a[href="/logbook"]')!.textContent).toContain('Berichtsheft');
    expect(root.querySelector('a[href="/cash-registers"]')!.textContent).toContain('Kassenregister');
  });

  it('offers "Störung melden" to everybody, also without any privilege', async () => {
    privileges.set(grant());
    await create();

    expect(links()).toContain('Störung melden');
    expect(root.querySelector('a[href="/report-issue"]')).not.toBeNull();
  });

  it('says plainly that an area is not built yet instead of showing empty links', async () => {
    await create();

    expect(text()).toContain('Schulungen und Zertifikate folgen');
    expect(text()).toContain('Anleitungen und Angebote folgen');
  });

  it('says everything is done when no task is open', async () => {
    await create();

    expect(text()).toContain('Alles erledigt');
  });

  it('lists what needs attention: missing AU, requests to decide, unread messages', async () => {
    privileges.set(grant('absence:read-own', 'absence:approve', 'notification:read-own'));
    absences.mockResolvedValue([sickWithoutAu]);
    pending.mockResolvedValue(2);
    unread.set(3);
    await create();

    expect(text()).toContain('Für 1 Krankmeldung fehlt die AU');
    expect(text()).toContain('2 Urlaubsanträge warten auf deine Entscheidung');
    expect(text()).toContain('3 ungelesene Mitteilungen');
    expect(text()).not.toContain('Alles erledigt');
  });

  it('shows the next vacation as an appointment', async () => {
    absences.mockResolvedValue([vacation]);
    await create();

    const appointment = q('[data-testid="appointment"]')!;
    expect(appointment.textContent).toContain('APR');
    expect(appointment.textContent).toContain('24');
    expect(appointment.textContent).toContain('Urlaub');
    expect(appointment.textContent).toContain('24.04.2099 – 28.04.2099');
  });

  it('lists a confirmed office hour for the person who asked and for the one who confirmed it, sorted with the vacation', async () => {
    const asked: Upcoming = { id: 'u1', start: '2099-04-10T11:00:00Z', end: '2099-04-10T11:20:00Z', departmentName: 'Personal', topicName: 'Urlaub', role: 'requester', otherName: 'Anna Admin', callbackNumber: '0821 1', outlookLink: 'x' };
    const confirmed: Upcoming = { ...asked, id: 'u2', start: '2099-04-30T11:00:00Z', end: '2099-04-30T11:20:00Z', role: 'confirmer', otherName: 'Erika Mustermann', callbackNumber: '0821 2' };
    absences.mockResolvedValue([vacation]);
    upcoming.mockResolvedValue([confirmed, asked]);
    await create();

    const items = [...root.querySelectorAll('[data-testid="appointment"]')];
    expect(items.map((i) => i.textContent)).toEqual([
      expect.stringContaining('Sprechstunde Personal: Urlaub'),
      expect.stringContaining('Urlaub'),
      expect.stringContaining('Sprechstunde Personal: Urlaub'),
    ]);
    expect(items[0].textContent).toContain('Bestätigt von Anna Admin, du wirst angerufen');
    expect(items[0].textContent).toContain('telefonisch');
    expect(items[2].textContent).toContain('Du hast bestätigt: Erika Mustermann, Rückruf unter 0821 2');
  });

  it('says so when there are no appointments', async () => {
    await create();

    expect(text()).toContain('Keine anstehenden Termine');
  });

  it('does not ask for absences or approvals without the privilege', async () => {
    privileges.set(grant());
    await create();

    expect(absences).not.toHaveBeenCalled();
    expect(pending).not.toHaveBeenCalled();
  });

  it('is honest about figures that do not exist yet and shows no news block to somebody who may not read the courier', async () => {
    await create();

    expect(q('[data-testid="figures"]')!.textContent).toContain('folgen');
    expect(q('[data-testid="news"]')).toBeNull();
  });

  const post = (patch: Partial<NewsPost>): NewsPost => ({
    id: 'n',
    title: 'Beitrag',
    content: null,
    scope: 'day',
    periodStart: '2026-12-01',
    periodEnd: '2026-12-01',
    important: false,
    status: 'published',
    authorName: 'Anna',
    publishedAt: '2026-12-01T08:00:00Z',
    updatedAt: '2026-12-01T08:00:00Z',
    read: true,
    canEdit: false,
    ...patch,
  });

  const doc = (text: string) => ({ type: 'doc', content: [{ type: 'paragraph', content: [{ type: 'text', text }] }] });

  function feed(day: NewsPost[], week: NewsPost[] = [], month: NewsPost[] = []): void {
    privileges.set(grant('news:read-own'));
    newsPeriod.mockImplementation(async (scope: string) => ({ scope, start: '2026-12-01', end: '2026-12-01', begun: true, posts: scope === 'day' ? day : scope === 'week' ? week : month }));
  }

  async function settle(): Promise<void> {
    for (let i = 0; i < 4; i++) {
      await fixture.whenStable();
      await new Promise((r) => setTimeout(r));
    }
  }

  it('shows important posts in full in the feed, in signal red, before the ordinary ones, and asks the three periods', async () => {
    feed(
      [post({ id: 'a', title: 'Alt', read: true }), post({ id: 'b', title: 'Outlook gestört', important: true, read: false, content: doc('Wir arbeiten an der Lösung.') })],
      [post({ id: 'd', title: 'Oktoberfest', scope: 'week', read: false, content: doc('Nächste Woche ist Oktoberfest, bitte Dienstplan beachten.') })],
      [post({ id: 'e', title: 'Aktion XYZ', scope: 'month', important: true, read: true, content: doc('Die Aktion läuft den ganzen Monat.') })],
    );
    await create();

    const important = [...root.querySelectorAll('[data-testid="news-important"]')];
    expect(important).toHaveLength(2);
    expect(important[0].textContent).toContain('Outlook gestört');
    expect(important[0].textContent).toContain('Wir arbeiten an der Lösung.'); // the content itself, not only the title
    expect(important[0].getAttribute('data-read')).toBe('false');
    expect(important[0].classList.contains('border-error')).toBe(true);
    expect(important[0].querySelector('[data-testid="news-new"]')).not.toBeNull();
    expect(important[1].textContent).toContain('Die Aktion läuft den ganzen Monat.'); // read ones stay in full, without the signal
    expect(important[1].querySelector('[data-testid="news-new"]')).toBeNull();
    expect(important[1].querySelector('[data-action="acknowledge"]')).toBeNull();

    const items = [...root.querySelectorAll('[data-testid="news-item"]')];
    expect(items.map((i) => i.querySelector('strong')!.textContent)).toEqual(['Alt', 'Oktoberfest']); // the day segment first, then the week
    expect(items[1].getAttribute('data-read')).toBe('false');
    expect(items[1].querySelector('[data-testid="news-new"]')).not.toBeNull();
    expect(items[1].querySelector('[data-testid="news-excerpt"]')!.textContent).toContain('Nächste Woche ist Oktoberfest');
    expect(items[1].querySelector('[data-testid="news-more"]')!.getAttribute('href')).toBe('/news');
    expect(q('[data-testid="news-all"]')!.getAttribute('href')).toBe('/news');
    for (const scope of ['day', 'week', 'month']) {
      expect(newsPeriod).toHaveBeenCalledWith(scope, expect.any(String));
    }
  });

  it('puts the important posts and the reminders above the tiles and the ordinary posts in segments at the side', async () => {
    absences.mockResolvedValue([sickWithoutAu]);
    feed(
      [post({ id: 'b', title: 'Outlook gestört', important: true, read: false, content: doc('Störung.') }), post({ id: 'a', title: 'Tagesnews', read: false, content: doc('Heute neu.') })],
      [post({ id: 'd', title: 'Oktoberfest', scope: 'week', read: false, content: doc('Nächste Woche.') })],
      [post({ id: 'm', title: 'Aktion XYZ', scope: 'month', read: true, content: doc('Ab nächster Woche.') })],
    );
    privileges.set(grant('news:read-own', 'absence:read-own'));
    await create();

    const top = q('[data-testid="top"]')!;
    const firstTile = q('mat-card[appearance="raised"]')!;
    expect(top.compareDocumentPosition(firstTile) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy(); // the top comes before the tiles
    expect(top.querySelector('[data-testid="news-important"]')!.textContent).toContain('Outlook gestört');
    expect(top.querySelector('[data-testid="reminder"]')!.textContent).toContain('AU'); // the missing certificate is a reminder
    expect(top.querySelector('[data-testid="news-item"]')).toBeNull(); // ordinary posts are not up here

    const aside = q('aside')!;
    const segments = [...aside.querySelectorAll('[data-testid="news-segment"]')];
    expect(segments.map((x) => x.getAttribute('data-scope'))).toEqual(['day', 'week', 'month']);
    expect(segments[0].textContent).toContain('Tageskurier');
    expect(segments[0].textContent).toContain('Tagesnews');
    expect(segments[0].textContent).not.toContain('Outlook gestört');
    expect(segments[1].textContent).toContain('Wochenkurier');
    expect(segments[2].textContent).toContain('Monatskurier');
    expect(segments[2].querySelector('[data-testid="news-new"]')).toBeNull(); // read
    expect(aside.textContent).not.toContain('AU'); // the reminder is not repeated in the task list
  });

  it('leaves out the top when there is nothing important and no segment without posts', async () => {
    feed([post({ id: 'a', title: 'Tagesnews', read: true })]);
    await create();

    expect(q('[data-testid="top"]')).toBeNull();
    expect([...root.querySelectorAll('[data-testid="news-segment"]')].map((x) => x.getAttribute('data-scope'))).toEqual(['day']);
  });

  it('cuts the text of an ordinary post and shows all of an important one', async () => {
    const long = 'Lorem ipsum dolor sit amet. '.repeat(20);
    feed([post({ id: 'n', title: 'Lang', content: doc(long), read: false }), post({ id: 'i', title: 'Wichtig lang', important: true, read: false, content: doc(long) })]);
    await create();

    const excerpt = q('[data-testid="news-excerpt"]')!.textContent!;
    expect(excerpt.length).toBeLessThanOrEqual(180);
    expect(excerpt.endsWith('…')).toBe(true);
    expect(q('[data-testid="news-important"]')!.textContent!.replace(/\s+/g, ' ')).toContain(long.trim()); // nothing cut
  });

  it('lets the person acknowledge an important post: it is marked read, stays in the feed and loses the signal', async () => {
    feed([post({ id: 'b', title: 'Outlook gestört', important: true, read: false, content: doc('Störung.') })]);
    const markRead = vi.fn().mockResolvedValue(undefined);
    newsApi.markRead = markRead;
    await create();

    (q('[data-action="acknowledge"]') as HTMLButtonElement).click();
    await settle();

    expect(markRead).toHaveBeenCalledWith(['b']);
    const card = q('[data-testid="news-important"]')!;
    expect(card.getAttribute('data-read')).toBe('true');
    expect(card.textContent).toContain('Störung.');
    expect(card.querySelector('[data-testid="news-new"]')).toBeNull();
    expect(card.querySelector('[data-action="acknowledge"]')).toBeNull();
  });

  it('keeps an important post unread if marking it fails, so that it can be tried again', async () => {
    feed([post({ id: 'b', title: 'Outlook gestört', important: true, read: false })]);
    newsApi.markRead = vi.fn().mockRejectedValue(new Error('down'));
    await create();

    (q('[data-action="acknowledge"]') as HTMLButtonElement).click();
    await settle();

    expect(q('[data-testid="news-important"]')!.getAttribute('data-read')).toBe('false');
    expect(q('[data-action="acknowledge"]')).not.toBeNull();
  });

  it('says there is no news today and does not ask for the courier without the right', async () => {
    privileges.set(grant('news:read-own'));
    await create();
    expect(q('[data-testid="news-empty"]')!.textContent).toContain('keine Neuigkeiten');

    newsPeriod.mockClear();
    privileges.set(grant());
    TestBed.resetTestingModule();
    await create();
    expect(newsPeriod).not.toHaveBeenCalled();
  });

  it('still works if the services do not answer', async () => {
    privileges.set(grant('absence:read-own', 'absence:approve'));
    absences.mockRejectedValue(new Error('down'));
    pending.mockRejectedValue(new Error('down'));
    await create();

    expect(q('h1')).not.toBeNull();
    expect(text()).toContain('Alles erledigt');
  });
});
