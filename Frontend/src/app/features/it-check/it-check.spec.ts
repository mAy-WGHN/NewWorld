import { ComponentFixture, TestBed } from '@angular/core/testing';
import { buildTasks } from '../home/home-logic';
import {
  ItCheck,
  ItCheckApi,
  MyItCheck,
  Overview,
  Row,
  confirmationProblem,
  currentMonth,
  formatDate,
  imageProblem,
  monthName,
  needsAttention,
  shiftMonth,
} from './it-check.api';
import { ItCheckManagePage } from './it-check-manage.page';
import { ItCheckPage } from './it-check.page';

describe('IT check helpers', () => {
  it('knows when something needs the attention of the IT', () => {
    expect(needsAttention('clean', 'uptodate')).toBe(false);
    expect(needsAttention('threatfound', 'uptodate')).toBe(true);
    expect(needsAttention('clean', 'problems')).toBe(true);
  });

  it('checks a confirmation like the service: both screenshots, a note when something was found', () => {
    expect(confirmationProblem('clean', 'uptodate', '', true, true)).toBeNull();
    expect(confirmationProblem('clean', 'uptodate', '', false, true)).toContain('Virenscans');
    expect(confirmationProblem('clean', 'uptodate', '', true, false)).toContain('Updates');
    expect(confirmationProblem('threatfound', 'uptodate', '  ', true, true)).toContain('beschreiben');
    expect(confirmationProblem('clean', 'problems', '', true, true)).toContain('beschreiben');
    expect(confirmationProblem('threatfound', 'problems', 'Trojaner', true, true)).toBeNull();
    expect(confirmationProblem('clean', 'uptodate', 'x'.repeat(1001), true, true)).toContain('zu lang');
  });

  it('accepts only pictures up to five megabytes', () => {
    expect(imageProblem({ type: 'image/png', size: 1000 })).toBeNull();
    expect(imageProblem({ type: 'image/jpeg', size: 5 * 1024 * 1024 })).toBeNull();
    expect(imageProblem({ type: 'image/webp', size: 5 * 1024 * 1024 + 1 })).toContain('zu groß');
    expect(imageProblem({ type: 'application/pdf', size: 10 })).toContain('PNG');
    expect(imageProblem({ type: 'image/gif', size: 10 })).toContain('PNG');
  });

  it('writes and moves months, also over the change of the year', () => {
    expect(monthName('2026-03')).toBe('März 2026');
    expect(shiftMonth('2026-12', 1)).toBe('2027-01');
    expect(shiftMonth('2027-01', -1)).toBe('2026-12');
    expect(shiftMonth('2028-02', 1)).toBe('2028-03');
    expect(currentMonth(new Date(2026, 9, 23))).toBe('2026-10');
    expect(formatDate('2026-10-03T08:00:00Z')).toBe('03.10.2026');
    expect(formatDate(null)).toBe('');
  });
});

describe('the reminder of the start page', () => {
  const input = { pendingApprovals: null, missingCertificates: 0, unread: null };

  it('says the check is missing, red when it is overdue, and says nothing when it is done or unknown', () => {
    const open = buildTasks({ ...input, itCheck: { status: 'open', monthName: 'Oktober 2026' } });
    expect(open[0]).toMatchObject({ id: 'itcheck', tone: 'info', title: 'Sicherheitscheck für Oktober 2026 fehlt', link: '/it-check' });

    const overdue = buildTasks({ ...input, itCheck: { status: 'overdue', monthName: 'Oktober 2026' } });
    expect(overdue[0]).toMatchObject({ id: 'itcheck', tone: 'danger', title: 'Sicherheitscheck für Oktober 2026 ist überfällig' });

    expect(buildTasks({ ...input, itCheck: { status: 'done', monthName: 'Oktober 2026' } })[0].id).toBe('done');
    expect(buildTasks(input)[0].id).toBe('done');
  });
});

async function settle(fixture: ComponentFixture<unknown>): Promise<void> {
  for (let i = 0; i < 4; i++) {
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r));
  }
}

const check = (patch: Partial<ItCheck> = {}): ItCheck => ({
  id: 'k1',
  month: '2026-10',
  scan: 'clean',
  updates: 'uptodate',
  note: null,
  submittedAt: '2026-10-05T09:00:00Z',
  scanImageId: 'i1',
  updatesImageId: 'i2',
  needsAttention: false,
  review: 'none',
  reviewNote: null,
  reviewedAt: null,
  editedByItAt: null,
  ...patch,
});

const mine = (patch: Partial<MyItCheck> = {}): MyItCheck => ({
  month: '2026-10',
  monthName: 'Oktober 2026',
  dueOn: '2026-10-10',
  overdue: false,
  status: 'open',
  check: null,
  history: [],
  remindersEnabled: true,
  ...patch,
});

describe('ItCheckPage', () => {
  type Api = Record<'mine' | 'uploadScreenshot' | 'confirm' | 'image', ReturnType<typeof vi.fn>>;
  let api: Api;
  let fixture: ComponentFixture<ItCheckPage>;
  let root: HTMLElement;

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const all = (s: string) => [...root.querySelectorAll<HTMLElement>(s)];
  const click = async (e: HTMLElement | null) => {
    e!.click();
    await settle(fixture);
  };
  const file = (name = 'scan.png', type = 'image/png', size = 100) => new File([new Uint8Array(size)], name, { type });
  const pick = async (which: 'scan' | 'updates', f: File) => {
    fixture.debugElement.queryAll((d) => d.name === 'wghn-file-drop')[which === 'scan' ? 0 : 1].triggerEventHandler('chosen', f);
    await settle(fixture);
  };

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: ItCheckApi, useValue: api }] });
    fixture = TestBed.createComponent(ItCheckPage);
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  }

  beforeEach(() => {
    let n = 0;
    api = {
      mine: vi.fn().mockResolvedValue(mine()),
      uploadScreenshot: vi.fn().mockImplementation(async () => `new-${++n}`),
      confirm: vi.fn().mockResolvedValue(check()),
      image: vi.fn().mockResolvedValue(new Blob(['x'])),
    };
  });

  it('shows the month with the due date and the form with "all fine" selected from the start', async () => {
    await create();

    expect(q('[data-testid="status-banner"]')!.textContent).toContain('Oktober 2026');
    expect(q('[data-testid="status-banner"]')!.textContent).toContain('Bitte bis zum 10.10.2026');
    expect(q<HTMLInputElement>('[data-testid="scan-clean"]')!.checked).toBe(true);
    expect(q<HTMLInputElement>('[data-testid="scan-threatfound"]')!.checked).toBe(false);
    expect(q<HTMLInputElement>('[data-testid="updates-uptodate"]')!.checked).toBe(true);
    expect(q<HTMLInputElement>('[data-testid="updates-problems"]')!.checked).toBe(false);
    // radio buttons (single choice), one group each
    expect(all('[data-testid="scan-group"] input').every((i) => (i as HTMLInputElement).type === 'radio')).toBe(true);
    expect(all('[data-testid="updates-group"] input').every((i) => (i as HTMLInputElement).type === 'radio')).toBe(true);
    expect(q('[data-testid="note"]')).not.toBeNull();
    expect(q('[data-testid="attention-hint"]')).toBeNull();
  });

  it('marks an overdue month in red', async () => {
    api.mine.mockResolvedValue(mine({ status: 'overdue', overdue: true }));
    await create();

    expect(q('[data-testid="status-banner"]')!.getAttribute('data-status')).toBe('overdue');
    expect(q('[data-testid="status-banner"]')!.textContent).toContain('Überfällig seit 10.10.2026');
  });

  it('needs both screenshots and sends the default answers when everything is fine', async () => {
    await create();

    await click(q('[data-testid="submit"]'));
    expect(api.confirm).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('Virenscans');

    await pick('scan', file('scan.png'));
    await click(q('[data-testid="submit"]'));
    expect(q('[data-testid="error"]')!.textContent).toContain('Updates');

    await pick('updates', file('updates.png'));
    await click(q('[data-testid="submit"]'));

    expect(api.uploadScreenshot).toHaveBeenCalledTimes(2);
    expect(api.confirm).toHaveBeenCalledWith({ scan: 'clean', updates: 'uptodate', note: '', scanImageId: 'new-1', updatesImageId: 'new-2' });
    expect(q('[data-testid="status"]')!.textContent).toContain('Danke');
  });

  it('asks for a note when something needs attention, tells that the IT will look at it and sends it', async () => {
    api.confirm.mockResolvedValue(check({ scan: 'threatfound', needsAttention: true, review: 'open', note: 'Trojaner' }));
    await create();
    await pick('scan', file());
    await pick('updates', file('u.png'));

    await click(q('[data-testid="scan-threatfound"]'));
    expect(q('[data-testid="attention-hint"]')!.textContent).toContain('IT');
    expect(root.textContent).toContain('Was ist aufgefallen? (Pflicht)');
    await click(q('[data-testid="submit"]'));
    expect(api.confirm).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('beschreiben');

    const note = q<HTMLTextAreaElement>('[data-testid="note"]')!;
    note.value = 'Trojaner gefunden, Gerät vom Netz';
    note.dispatchEvent(new Event('input'));
    await settle(fixture);
    await click(q('[data-testid="updates-problems"]'));
    await click(q('[data-testid="submit"]'));

    expect(api.confirm).toHaveBeenCalledWith(expect.objectContaining({ scan: 'threatfound', updates: 'problems', note: 'Trojaner gefunden, Gerät vom Netz' }));
    expect(q('[data-testid="status"]')!.textContent).toContain('Die IT wurde informiert');
  });

  it('does not accept anything but a picture as a screenshot', async () => {
    await create();

    await pick('scan', file('scan.pdf', 'application/pdf'));
    expect(q('[data-testid="error"]')!.textContent).toContain('PNG');
    await pick('scan', file('big.png', 'image/png', 5 * 1024 * 1024 + 1));
    expect(q('[data-testid="error"]')!.textContent).toContain('zu groß');
    expect(api.uploadScreenshot).not.toHaveBeenCalled();
  });

  it('shows what was confirmed, opens the screenshots and corrects it keeping the stored screenshots', async () => {
    URL.createObjectURL = vi.fn().mockReturnValue('blob:x');
    URL.revokeObjectURL = vi.fn();
    const open = vi.spyOn(window, 'open').mockReturnValue(null);
    api.mine.mockResolvedValue(mine({ status: 'done', check: check({ scan: 'threatfound', note: 'Fund', needsAttention: true, review: 'open' }) }));
    await create();

    expect(q('[data-testid="check-form"]')).toBeNull();
    expect(q('[data-testid="summary-scan"]')!.textContent).toContain('Bedrohung gefunden');
    expect(q('[data-testid="summary-note"]')!.textContent).toContain('Fund');
    expect(q('[data-testid="summary-review"]')!.textContent).toContain('IT kümmert sich');
    await click(q('[data-action="view-scan"]'));
    expect(api.image).toHaveBeenCalledWith('i1');
    expect(open).toHaveBeenCalled();
    open.mockRestore();

    await click(q('[data-action="correct"]'));
    expect(q<HTMLInputElement>('[data-testid="scan-threatfound"]')!.checked).toBe(true); // starts with what was confirmed
    expect(q('[data-testid="scan-kept"]')).not.toBeNull();
    const note = q<HTMLTextAreaElement>('[data-testid="note"]')!;
    note.value = 'Entfernt';
    note.dispatchEvent(new Event('input'));
    await settle(fixture);
    await click(q('[data-testid="scan-clean"]'));
    await click(q('[data-testid="submit"]'));

    expect(api.uploadScreenshot).not.toHaveBeenCalled(); // no new file: the stored ones stay
    expect(api.confirm).toHaveBeenCalledWith(expect.objectContaining({ scan: 'clean', scanImageId: 'i1', updatesImageId: 'i2' }));
  });

  it('tells the person that the IT adjusted the entry', async () => {
    api.mine.mockResolvedValue(mine({ status: 'done', check: check({ editedByItAt: '2026-10-07T10:00:00Z' }) }));
    await create();

    expect(q('[data-testid="summary-edited"]')!.textContent).toContain('Von der IT angepasst am 07.10.2026');
  });

  it('lists the earlier months', async () => {
    api.mine.mockResolvedValue(
      mine({ history: [{ month: '2026-09', monthName: 'September 2026', scan: 'threatfound', updates: 'uptodate', submittedAt: '2026-09-04T10:00:00Z', needsAttention: true, review: 'resolved' }] }),
    );
    await create();

    const row = q('[data-testid="history-row"]')!;
    expect(row.textContent).toContain('September 2026');
    expect(row.textContent).toContain('Bestätigt am 04.09.2026');
    expect(row.textContent).toContain('von der IT erledigt');
  });

  it('shows what the service refuses', async () => {
    api.confirm.mockRejectedValue(new Error('down'));
    await create();
    await pick('scan', file());
    await pick('updates', file('u.png'));

    await click(q('[data-testid="submit"]'));

    expect(q('[data-testid="error"]')).not.toBeNull();
  });
});

const row = (patch: Partial<Row> = {}): Row => ({
  employeeId: 'e1',
  name: 'Erika Mustermann',
  personnelNumber: '10042',
  state: 'done',
  checkId: 'k1',
  scan: 'clean',
  updates: 'uptodate',
  note: null,
  submittedAt: '2026-10-05T09:00:00Z',
  scanImageId: 'i1',
  updatesImageId: 'i2',
  review: 'none',
  reviewNote: null,
  ...patch,
});

const overview = (rows: Row[]): Overview => ({
  month: '2026-10',
  monthName: 'Oktober 2026',
  dueOn: '2026-10-10',
  overdue: true,
  counts: { participants: rows.length, done: rows.filter((r) => r.checkId).length, open: rows.filter((r) => !r.checkId).length, overdue: 0, attention: rows.filter((r) => r.state === 'attention').length, resolved: 0 },
  rows,
});

describe('ItCheckManagePage', () => {
  type Api = Record<'overview' | 'settings' | 'saveSettings' | 'review' | 'flag' | 'edit' | 'image' | 'report', ReturnType<typeof vi.fn>>;
  let api: Api;
  let fixture: ComponentFixture<ItCheckManagePage>;
  let root: HTMLElement;

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const all = (s: string) => [...root.querySelectorAll<HTMLElement>(s)];
  const click = async (e: HTMLElement | null) => {
    e!.click();
    await settle(fixture);
  };
  const type = async (s: string, value: string) => {
    const e = q<HTMLInputElement | HTMLTextAreaElement>(s)!;
    e.value = value;
    e.dispatchEvent(new Event('input'));
    await settle(fixture);
  };

  const rows = [
    row({ employeeId: 'e1', name: 'Ben Beispiel', state: 'attention', scan: 'threatfound', review: 'open', note: 'Trojaner' }),
    row({ employeeId: 'e2', name: 'Erika Mustermann' }),
    row({ employeeId: 'e3', name: 'Ingo IT', state: 'overdue', checkId: null, scan: null, updates: null, submittedAt: null, scanImageId: null, updatesImageId: null }),
  ];

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: ItCheckApi, useValue: api }] });
    fixture = TestBed.createComponent(ItCheckManagePage);
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  }

  beforeEach(() => {
    api = {
      overview: vi.fn().mockResolvedValue(overview(rows)),
      settings: vi.fn().mockResolvedValue({ enabled: false, reminderDay: 1, dueDay: 10 }),
      saveSettings: vi.fn().mockImplementation(async (s) => s),
      review: vi.fn().mockResolvedValue(check()),
      flag: vi.fn().mockResolvedValue(check({ review: 'open' })),
      edit: vi.fn().mockResolvedValue(check()),
      image: vi.fn().mockResolvedValue(new Blob(['x'])),
      report: vi.fn().mockResolvedValue(new Blob(['%PDF-'])),
    };
  });

  it('lists everybody with the state and the counts for the month', async () => {
    await create();

    expect(api.overview).toHaveBeenCalledWith(currentMonth());
    const states = all('[data-testid="row"]').map((r) => r.getAttribute('data-state'));
    expect(states).toEqual(['attention', 'done', 'overdue']);
    expect(all('[data-testid="row-state"]').map((s) => s.textContent!.trim())).toEqual(['Braucht Aufmerksamkeit', 'Bestätigt', 'Überfällig']);
    expect(q('[data-testid="counts"]')!.textContent).toContain('3');
    expect(root.textContent).toContain('Noch nicht bestätigt');
  });

  it('filters for what needs attention and for who is still open', async () => {
    await create();

    await click(q('[data-filter="attention"]'));
    expect(all('[data-testid="row"]').map((r) => r.getAttribute('data-state'))).toEqual(['attention']);
    await click(q('[data-filter="open"]'));
    expect(all('[data-testid="row"]').map((r) => r.getAttribute('data-state'))).toEqual(['overdue']);
    await click(q('[data-filter="all"]'));
    expect(all('[data-testid="row"]')).toHaveLength(3);
  });

  it('opens a row with the note and the screenshots and marks an attention as done with a note', async () => {
    URL.createObjectURL = vi.fn().mockReturnValue('blob:x');
    URL.revokeObjectURL = vi.fn();
    const open = vi.spyOn(window, 'open').mockReturnValue(null);
    await create();

    await click(all('[data-testid="row"]')[0].querySelector<HTMLElement>('[data-action="select"]'));
    expect(q('[data-testid="detail-note"]')!.textContent).toContain('Trojaner');
    await click(q('[data-action="view-updates"]'));
    expect(api.image).toHaveBeenCalledWith('i2');
    open.mockRestore();

    api.overview.mockResolvedValue(overview([row({ employeeId: 'e1', name: 'Ben Beispiel', state: 'resolved', review: 'resolved', reviewNote: 'Neu aufgesetzt' }), rows[1], rows[2]]));
    await type('[data-testid="review-note"]', 'Gerät neu aufgesetzt');
    await click(q('[data-action="resolve"]'));

    expect(api.review).toHaveBeenCalledWith('k1', 'Gerät neu aufgesetzt');
    expect(q('[data-testid="status"]')!.textContent).toContain('Ben Beispiel');
    expect(all('[data-testid="row"]')[0].getAttribute('data-state')).toBe('resolved');
  });

  it('lets the IT flag an entry that looked fine after looking at the screenshots, with a note', async () => {
    await create();
    await click(all('[data-testid="row"]')[1].querySelector<HTMLElement>('[data-action="select"]')); // Erika: all fine

    await click(q('[data-action="flag"]'));
    expect(api.flag).not.toHaveBeenCalled(); // a note is needed
    expect(q('[data-testid="error"]')!.textContent).toContain('beschreiben');

    api.overview.mockResolvedValue(overview([rows[0], row({ employeeId: 'e2', name: 'Erika Mustermann', state: 'attention', review: 'open', reviewNote: 'Warnung auf dem Screenshot' }), rows[2]]));
    await type('[data-testid="flag-note"]', 'Warnung auf dem Screenshot');
    await click(q('[data-action="flag"]'));

    expect(api.flag).toHaveBeenCalledWith('k1', 'Warnung auf dem Screenshot');
    expect(q('[data-testid="status"]')!.textContent).toContain('Erika Mustermann braucht Aufmerksamkeit');
    expect(all('[data-testid="row"]')[1].getAttribute('data-state')).toBe('attention');
  });

  it('offers to flag a handled entry again and does not offer it for an entry that is open already', async () => {
    api.overview.mockResolvedValue(overview([row({ employeeId: 'e1', name: 'Ben Beispiel', state: 'resolved', review: 'resolved', reviewNote: 'Neu aufgesetzt' }), row({ employeeId: 'e7', checkId: 'k7', name: 'Rita Revisorin', state: 'attention', review: 'open', scan: 'threatfound' })]));
    await create();

    await click(all('[data-testid="row"]')[0].querySelector<HTMLElement>('[data-action="select"]'));
    expect(q('[data-testid="resolved-info"]')).not.toBeNull();
    expect(q('[data-action="flag"]')!.textContent).toContain('Erneut');

    await click(all('[data-testid="row"]')[1].querySelector<HTMLElement>('[data-action="select"]')); // attention, open
    expect(q('[data-testid="flag-box"]')).toBeNull();
    expect(q('[data-action="resolve"]')).not.toBeNull();
  });

  it('edits an entry in any direction: a false alarm becomes handled and all fine, and the results can be changed', async () => {
    await create();
    await click(all('[data-testid="row"]')[0].querySelector<HTMLElement>('[data-action="select"]')); // Ben: threat found, open

    await click(q('[data-action="edit"]'));
    expect(q<HTMLInputElement>('[data-testid="edit-scan-threatfound"]')!.checked).toBe(true); // starts with what is stored
    expect(q<HTMLInputElement>('[data-testid="edit-review-open"]')!.checked).toBe(true);
    expect(q('[data-testid="flag-box"]')).toBeNull(); // the quick actions give way to the form

    await click(q('[data-testid="edit-scan-clean"]'));
    await click(q('[data-testid="edit-review-resolved"]'));
    await type('[data-testid="edit-review-note"]', 'Fehlalarm');
    await click(q('[data-testid="edit-save"]'));

    expect(api.edit).toHaveBeenCalledWith('k1', { scan: 'clean', updates: 'uptodate', note: 'Trojaner', review: 'resolved', reviewNote: 'Fehlalarm' });
    expect(q('[data-testid="status"]')!.textContent).toContain('Ben Beispiel');
    expect(q('[data-testid="edit-form"]')).toBeNull();
  });

  it('does not save an edit that the service would refuse: a threat cannot be "no handling needed", and opening needs a note', async () => {
    await create();
    await click(all('[data-testid="row"]')[1].querySelector<HTMLElement>('[data-action="select"]')); // Erika: all fine
    await click(q('[data-action="edit"]'));

    await click(q('[data-testid="edit-updates-problems"]')); // a problem, the state is still "no handling needed"
    await click(q('[data-testid="edit-save"]'));
    expect(api.edit).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('braucht Aufmerksamkeit');

    await click(q('[data-testid="edit-updates-uptodate"]'));
    await click(q('[data-testid="edit-review-open"]'));
    await click(q('[data-testid="edit-save"]'));
    expect(api.edit).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('beschreiben');

    await type('[data-testid="edit-review-note"]', 'Warnung im Screenshot');
    await click(q('[data-testid="edit-save"]'));
    expect(api.edit).toHaveBeenCalledWith('k1', { scan: 'clean', updates: 'uptodate', note: '', review: 'open', reviewNote: 'Warnung im Screenshot' });
  });

  it('cancels an edit without saving', async () => {
    await create();
    await click(all('[data-testid="row"]')[1].querySelector<HTMLElement>('[data-action="select"]'));
    await click(q('[data-action="edit"]'));

    await click(q('[data-action="cancel-edit"]'));

    expect(q('[data-testid="edit-form"]')).toBeNull();
    expect(api.edit).not.toHaveBeenCalled();
  });

  it('has nothing to resolve for a row that does not need attention', async () => {
    await create();

    await click(all('[data-testid="row"]')[1].querySelector<HTMLElement>('[data-action="select"]'));

    expect(q('[data-action="resolve"]')).toBeNull();
    expect(q('[data-testid="review-note"]')).toBeNull();
  });

  it('goes back through the months but not into the future', async () => {
    await create();
    expect(q<HTMLButtonElement>('[data-action="next"]')!.disabled).toBe(true);

    await click(q('[data-action="previous"]'));

    expect(api.overview).toHaveBeenLastCalledWith(shiftMonth(currentMonth(), -1));
    expect(q('[data-testid="month-title"]')!.textContent).toBe(monthName(shiftMonth(currentMonth(), -1)));
    expect(q<HTMLButtonElement>('[data-action="next"]')!.disabled).toBe(false);
  });

  it('downloads the monthly report as a PDF', async () => {
    URL.createObjectURL = vi.fn().mockReturnValue('blob:pdf');
    URL.revokeObjectURL = vi.fn();
    await create();

    await click(q('[data-action="report"]'));

    expect(api.report).toHaveBeenCalledWith(currentMonth());
    expect(URL.createObjectURL).toHaveBeenCalled();
  });

  it('says the reminders are off and lets the IT switch them on with the days', async () => {
    await create();
    expect(q('[data-testid="settings-summary"]')!.textContent).toContain('Ausgeschaltet');

    await click(q('[data-action="toggle-settings"]'));
    await click(q('[data-testid="enabled"]'));
    await type('[data-testid="reminder-day"]', '2');
    await type('[data-testid="due-day"]', '12');
    await click(q('[data-testid="save-settings"]'));

    expect(api.saveSettings).toHaveBeenCalledWith({ enabled: true, reminderDay: 2, dueDay: 12 });
    expect(q('[data-testid="status"]')!.textContent).toContain('Erinnerungen laufen');
    expect(q('[data-testid="settings-summary"]')!.textContent).toContain('Eingeschaltet');
  });

  it('says where the right comes from when nobody takes part and shows what the service refuses', async () => {
    api.overview.mockResolvedValue(overview([]));
    await create();
    expect(q('[data-testid="no-rows"]')!.textContent).toContain('itcheck:submit');

    api.overview.mockRejectedValue(new Error('down'));
    TestBed.resetTestingModule();
    await create();
    expect(q('[data-testid="error"]')).not.toBeNull();
  });
});
