import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AuthService } from '../../core/auth/auth.service';
import { PrivilegeSet } from '../../core/auth/privileges';
import { buildTasks } from '../home/home-logic';
import { ChecklistApi, ChecklistDetail, ChecklistGroup, ChecklistRole, ChecklistOverview, MyTask, TemplateItem, formatDate, kindLabel, offsetText } from './checklist.api';
import { ChecklistsPage } from './checklists.page';
import { TasksPage } from './tasks.page';

const grant = (...keys: string[]) => new PrivilegeSet(keys.map((key) => ({ key, unrestricted: true, storeIds: [], employeeIds: [] })));

const task = (patch: Partial<MyTask> = {}): MyTask => ({
  itemId: 'i1',
  checklistId: 'c1',
  employeeId: 'e1',
  personName: 'Erika Mustermann',
  kind: 'onboarding',
  title: 'Laptop bestellen',
  description: 'Modell laut Liste',
  dueOn: '2026-12-02',
  overdue: false,
  ...patch,
});

describe('checklist helpers', () => {
  it('words the due date relative to the entry or exit date', () => {
    expect(offsetText(-7, 'onboarding')).toBe('7 Tage vor dem Eintritt');
    expect(offsetText(1, 'onboarding')).toBe('1 Tag nach dem Eintritt');
    expect(offsetText(0, 'onboarding')).toBe('am Eintrittstag');
    expect(offsetText(0, 'offboarding')).toBe('am Austrittstag');
    expect(offsetText(14, 'offboarding')).toBe('14 Tage nach dem Austritt');
  });

  it('names the kinds and formats a date', () => {
    expect(kindLabel('onboarding')).toBe('Onboarding');
    expect(kindLabel('offboarding')).toBe('Offboarding');
    expect(formatDate('2026-11-30')).toBe('30.11.2026');
    expect(formatDate('kaputt')).toBe('kaputt');
  });

  it('tells on the start page that tasks are waiting', () => {
    expect(buildTasks({ pendingApprovals: 0, missingCertificates: 0, unread: 0, openTasks: 1 })[0]).toMatchObject({ id: 'tasks', link: '/tasks', title: '1 Aufgabe zu Eintritt oder Austritt wartet' });
    expect(buildTasks({ pendingApprovals: 0, missingCertificates: 0, unread: 0, openTasks: 3 })[0].title).toBe('3 Aufgaben zu Eintritt oder Austritt warten');
    expect(buildTasks({ pendingApprovals: 0, missingCertificates: 0, unread: 0, openTasks: 0 })[0].id).toBe('done');
  });
});

describe('TasksPage', () => {
  let api: Record<'myTasks' | 'complete', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<TasksPage>;
  let root: HTMLElement;

  async function settle(): Promise<void> {
    for (let i = 0; i < 4; i++) {
      await fixture.whenStable();
      await new Promise((r) => setTimeout(r));
    }
  }

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: ChecklistApi, useValue: api }] });
    fixture = TestBed.createComponent(TasksPage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const all = (s: string) => [...root.querySelectorAll<HTMLElement>(s)];
  const click = async (e: HTMLElement | null) => {
    e!.click();
    await settle();
  };

  beforeEach(() => {
    api = { myTasks: vi.fn().mockResolvedValue([task(), task({ itemId: 'i2', title: 'Schlüssel zurück', kind: 'offboarding', overdue: true })]), complete: vi.fn().mockResolvedValue(undefined) };
  });

  it('lists the tasks with the person, the kind, the due date and marks an overdue one', async () => {
    await create();

    const rows = all('[data-testid="task"]');
    expect(rows).toHaveLength(2);
    expect(rows[0].textContent).toContain('Laptop bestellen');
    expect(rows[0].textContent).toContain('Onboarding: Erika Mustermann');
    expect(rows[0].textContent).toContain('02.12.2026');
    expect(rows[0].textContent).toContain('Modell laut Liste');
    expect(rows[1].querySelector('[data-testid="overdue"]')).not.toBeNull();
    expect(rows[0].querySelector('[data-testid="overdue"]')).toBeNull();
  });

  it('says so when nothing is open', async () => {
    api.myTasks.mockResolvedValue([]);
    await create();

    expect(q('[data-testid="empty"]')).not.toBeNull();
  });

  it('ticks off a point with a note and reloads the list', async () => {
    await create();
    api.myTasks.mockResolvedValue([task({ itemId: 'i2', title: 'Schlüssel zurück' })]);

    await click(all('[data-testid="task"]')[0].querySelector<HTMLElement>('[data-action="complete"]'));
    const note = q<HTMLInputElement>('[data-testid="note"]')!;
    note.value = 'Bestellt';
    note.dispatchEvent(new Event('input'));
    await settle();
    await click(q('[data-action="confirm"]'));

    expect(api.complete).toHaveBeenCalledWith('i1', 'Bestellt');
    expect(all('[data-testid="task"]')).toHaveLength(1);
    expect(q('[data-testid="status"]')!.textContent).toContain('Laptop bestellen');
  });

  it('shows what the service refuses', async () => {
    api.complete.mockRejectedValue(new HttpErrorResponse({ status: 403, error: { success: false, message: 'Sie haben nicht die erforderliche Berechtigung für diese Aktion.', errors: [] } }));
    await create();
    await click(q('[data-action="complete"]'));
    await click(q('[data-action="confirm"]'));

    expect(q('[data-testid="error"]')!.textContent).toContain('Berechtigung');
  });
});

describe('ChecklistsPage', () => {
  let api: Record<'overview' | 'detail' | 'complete' | 'reopen' | 'start' | 'people' | 'roles' | 'groups' | 'saveGroup' | 'template' | 'saveTemplateItem' | 'deleteTemplateItem' | 'settings' | 'saveSettings', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<ChecklistsPage>;
  let root: HTMLElement;

  const overview: ChecklistOverview[] = [
    { id: 'c1', employeeId: 'e1', personName: 'Erika Mustermann', kind: 'onboarding', referenceDate: '2026-12-01', done: 1, total: 3, overdue: 1, teamOpen: 2 },
    { id: 'c2', employeeId: 'e2', personName: 'Ben Beispiel', kind: 'offboarding', referenceDate: '2026-12-31', done: 2, total: 2, overdue: 0, teamOpen: 0 },
  ];
  const detail: ChecklistDetail = {
    id: 'c1',
    employeeId: 'e1',
    personName: 'Erika Mustermann',
    kind: 'onboarding',
    referenceDate: '2026-12-01',
    items: [
      { id: 'i1', position: 0, title: 'Laptop bestellen', description: null, responsible: 'group', responsibleName: 'IT', dueOn: '2026-11-24', state: 'open', overdue: true, doneAt: null, doneByName: null, note: null, mine: true },
      { id: 'i2', position: 1, title: 'Einweisung', description: null, responsible: 'storemanager', responsibleName: 'Filialleitung', dueOn: '2026-12-01', state: 'done', overdue: false, doneAt: '2026-12-01T08:00:00Z', doneByName: 'Max Filialleiter', note: 'Erledigt', mine: false },
    ],
  };
  const group: ChecklistGroup = { id: 'g1', name: 'IT', isActive: true, roleName: null, members: [{ id: 'e9', name: 'Ingo IT' }], roleMembers: [] };
  const roles: ChecklistRole[] = [{ name: 'Bezirksleitung', members: 3 }, { name: 'Public User', members: 100 }];
  const point: TemplateItem = { id: 't1', kind: 'onboarding', position: 0, title: 'Laptop bestellen', description: null, responsible: 'group', groupId: 'g1', groupName: 'IT', dueOffsetDays: -7 };

  async function settle(): Promise<void> {
    for (let i = 0; i < 4; i++) {
      await fixture.whenStable();
      await new Promise((r) => setTimeout(r));
    }
  }

  async function create(...privileges: string[]): Promise<void> {
    TestBed.configureTestingModule({
      providers: [
        { provide: ChecklistApi, useValue: api },
        { provide: AuthService, useValue: { privileges: signal(grant(...privileges)) } },
      ],
    });
    fixture = TestBed.createComponent(ChecklistsPage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  }

  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const all = (s: string) => [...root.querySelectorAll<HTMLElement>(s)];
  const click = async (e: HTMLElement | null) => {
    e!.click();
    await settle();
  };
  const type = async (s: string, value: string, event = 'input') => {
    const e = q<HTMLInputElement | HTMLSelectElement>(s)!;
    e.value = value;
    e.dispatchEvent(new Event(event));
    await settle();
  };

  beforeEach(() => {
    api = {
      overview: vi.fn().mockResolvedValue(overview),
      detail: vi.fn().mockResolvedValue(detail),
      complete: vi.fn().mockResolvedValue(undefined),
      reopen: vi.fn().mockResolvedValue(undefined),
      start: vi.fn().mockResolvedValue({ id: 'c3' }),
      people: vi.fn().mockResolvedValue([{ employeeId: 'e1', name: 'Erika Mustermann', personnelNumber: '10001', homeStoreId: 's1', entryDate: '2026-12-01', exitDate: null }]),
      roles: vi.fn().mockResolvedValue(roles),
      groups: vi.fn().mockResolvedValue([group]),
      saveGroup: vi.fn().mockResolvedValue(group),
      template: vi.fn().mockResolvedValue([point]),
      saveTemplateItem: vi.fn().mockResolvedValue(point),
      deleteTemplateItem: vi.fn().mockResolvedValue(undefined),
      settings: vi.fn().mockResolvedValue({ autoFrom: null }),
      saveSettings: vi.fn().mockImplementation((autoFrom) => Promise.resolve({ autoFrom })),
    };
  });

  it('offers only the areas the privileges allow', async () => {
    await create('checklist:read-all');
    expect(all('[data-tab]').map((t) => t.dataset['tab'])).toEqual(['overview']);

    fixture.destroy();
    TestBed.resetTestingModule();
    await create('checklist:manage-templates');
    expect(all('[data-tab]').map((t) => t.dataset['tab'])).toEqual(['template', 'groups', 'settings']);
    expect(q('[data-kind="onboarding"]')).not.toBeNull(); // starts with the template
  });

  it('lists the lists with their progress and filters the ones with overdue points', async () => {
    await create('checklist:read-all');

    const rows = all('[data-testid="list-row"]');
    expect(rows).toHaveLength(2);
    expect(rows[0].textContent).toContain('1 von 3 erledigt');
    expect(rows[0].querySelector('[data-testid="overdue"]')!.textContent).toContain('1 überfällig');
    expect(rows[1].querySelector('[data-testid="overdue"]')).toBeNull();

    await type('[data-testid="filter"]', 'overdue', 'change');
    expect(all('[data-testid="list-row"]')).toHaveLength(1);
    await type('[data-testid="filter"]', 'open', 'change');
    expect(all('[data-testid="list-row"]')).toHaveLength(1); // the second one is finished
    expect(all('[data-testid="list-row"]')[0].textContent).toContain('Erika');
  });

  it('filters the lists with open points of the own team and still shows all of them', async () => {
    await create('checklist:read-all');
    const option = q<HTMLOptionElement>('[data-testid="filter"] option[value="team"]')!;
    expect(option.textContent).toContain('Offen für mein Team (2)');
    expect(all('[data-testid="list-row"]')[0].querySelector('[data-testid="team-open"]')!.textContent).toContain('2 für mein Team');
    expect(all('[data-testid="list-row"]')[1].querySelector('[data-testid="team-open"]')).toBeNull();

    await type('[data-testid="filter"]', 'team', 'change');
    expect(all('[data-testid="list-row"]')).toHaveLength(1);
    expect(all('[data-testid="list-row"]')[0].textContent).toContain('Erika');
    await type('[data-testid="filter"]', 'all', 'change');
    expect(all('[data-testid="list-row"]')).toHaveLength(2); // everybody's status stays visible
  });

  it('marks the points of the own team in an open list and can show only those', async () => {
    await create('checklist:read-all');
    await click(all('[data-testid="list-row"]')[0].querySelector<HTMLElement>('[data-action="detail"]'));

    expect(all('[data-testid="item"]')).toHaveLength(2);
    expect(all('[data-testid="mine"]')).toHaveLength(1);
    expect(all('[data-testid="item"]')[0].querySelector('[data-testid="mine"]')!.textContent).toContain('Mein Team');

    await click(q('[data-testid="only-team"]'));
    expect(all('[data-testid="item"]')).toHaveLength(1);
    await click(q('[data-testid="only-team"]'));
    expect(all('[data-testid="item"]')).toHaveLength(2);
  });

  it('opens a list, ticks off a point and reopens a done one', async () => {
    await create('checklist:read-all');
    await click(all('[data-testid="list-row"]')[0].querySelector<HTMLElement>('[data-action="detail"]'));

    const items = all('[data-testid="item"]');
    expect(items).toHaveLength(2);
    expect(items[0].querySelector('[data-testid="item-overdue"]')).not.toBeNull();
    expect(items[1].querySelector('[data-testid="note"]')!.textContent).toContain('Erledigt');
    expect(items[1].textContent).toContain('Max Filialleiter');
    expect(items[1].querySelector('[data-testid="done-info"]')!.textContent).toMatch(/erledigt von Max Filialleiter am \d{2}\.\d{2}\.\d{2}, \d{2}:\d{2}/);
    expect(items[0].querySelector('[data-testid="done-info"]')).toBeNull();

    await click(items[0].querySelector<HTMLElement>('[data-action="complete"]'));
    expect(api.complete).toHaveBeenCalledWith('i1', '');
    await click(all('[data-testid="item"]')[1].querySelector<HTMLElement>('[data-action="reopen"]'));
    expect(api.reopen).toHaveBeenCalledWith('i2');
  });

  it('wants a person before a list is started by hand', async () => {
    await create('checklist:read-all');

    await click(q('[data-testid="start-button"]'));

    expect(api.start).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('Person');
  });

  it('adds a point to the template with its group and due date and refuses one without a title', async () => {
    await create('checklist:manage-templates');
    await click(q('[data-kind="onboarding"] [data-action="new-point"]'));
    await click(q('[data-testid="point-save"]'));
    expect(api.saveTemplateItem).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('Titel');

    await type('[data-testid="point-title"]', 'Zugänge einrichten');
    await type('[data-testid="point-responsible"]', 'group', 'change');
    await click(q('[data-testid="point-save"]'));
    expect(api.saveTemplateItem).not.toHaveBeenCalled();
    expect(q('[data-testid="error"]')!.textContent).toContain('Gruppe');

    await type('[data-testid="point-group"]', 'g1', 'change');
    await type('[data-testid="point-offset"]', '-3');
    await click(q('[data-testid="point-save"]'));

    expect(api.saveTemplateItem).toHaveBeenCalledTimes(1);
    expect(api.saveTemplateItem.mock.calls[0][0]).toMatchObject({ id: null, kind: 'onboarding', title: 'Zugänge einrichten', responsible: 'group', groupId: 'g1', dueOffsetDays: -3 });
    expect(q('[data-testid="status"]')!.textContent).toContain('Bestehende Listen ändern sich dadurch nicht');
  });

  it('removes a point after asking', async () => {
    await create('checklist:manage-templates');
    const row = () => all('[data-testid="point"]')[0].querySelector<HTMLElement>('[data-action="remove-point"]');

    await click(row());
    expect(api.deleteTemplateItem).not.toHaveBeenCalled();
    expect(row()!.textContent).toContain('Wirklich');
    await click(row());

    expect(api.deleteTemplateItem).toHaveBeenCalledWith('t1');
  });

  it('creates a group with members and saves its changes', async () => {
    await create('checklist:manage-templates');
    await click(q('[data-tab="groups"]'));
    expect(all('[data-testid="group-row"]')).toHaveLength(1);

    await click(q('[data-action="edit-group"]'));
    expect(all('[data-testid="member"]')).toHaveLength(1);
    await click(q('[data-action="remove-member"]'));
    expect(all('[data-testid="member"]')).toHaveLength(0);
    await type('[data-testid="group-name"]', 'IT und Technik');
    await click(q('[data-testid="group-save"]'));

    expect(api.saveGroup).toHaveBeenCalledWith('g1', 'IT und Technik', true, [], null);
  });

  it('creates a group from a role: named like it, with everybody who has the role', async () => {
    api.groups.mockResolvedValue([group, { id: 'g2', name: 'Bezirksleitung', isActive: true, roleName: 'Bezirksleitung', members: [], roleMembers: [{ id: 'e5', name: 'Bernd Bezirksleitung' }] }]);
    await create('checklist:manage-templates');
    await click(q('[data-tab="groups"]'));
    expect(all('[data-testid="group-row"]')[1].textContent).toContain('folgt der Rolle Bezirksleitung');
    expect(all('[data-testid="group-row"]')[1].textContent).toContain('1 Mitglieder');

    await type('[data-testid="group-from-role"]', 'Bezirksleitung', 'change');
    expect(q<HTMLInputElement>('[data-testid="group-name"]')!.value).toBe('Bezirksleitung');
    expect(q('[data-testid="role-hint"]')!.textContent).toContain('Alle 3 Personen');
    await click(q('[data-testid="group-save"]'));

    expect(api.saveGroup).toHaveBeenCalledWith(null, 'Bezirksleitung', true, [], 'Bezirksleitung');
  });

  it('lets a group follow a role later and stop following it', async () => {
    await create('checklist:manage-templates');
    await click(q('[data-tab="groups"]'));
    await click(q('[data-action="edit-group"]'));
    expect(q('[data-testid="role-hint"]')).toBeNull();

    await type('[data-testid="group-role"]', 'Public User', 'change');
    expect(q('[data-testid="role-hint"]')!.textContent).toContain('Alle 100 Personen');
    await click(q('[data-testid="group-save"]'));
    expect(api.saveGroup).toHaveBeenLastCalledWith('g1', 'IT', true, ['e9'], 'Public User');

    await click(q('[data-action="edit-group"]'));
    await type('[data-testid="group-role"]', '', 'change');
    await click(q('[data-testid="group-save"]'));
    expect(api.saveGroup).toHaveBeenLastCalledWith('g1', 'IT', true, ['e9'], null);
  });

  it('sets the start of the automatic lists', async () => {
    await create('checklist:manage-templates');
    await click(q('[data-tab="settings"]'));

    await type('[data-testid="auto-from"]', '2026-12-01');
    await click(q('[data-testid="settings-save"]'));

    expect(api.saveSettings).toHaveBeenCalledWith('2026-12-01');
    expect(q('[data-testid="status"]')!.textContent).toContain('automatisch');
  });
});
