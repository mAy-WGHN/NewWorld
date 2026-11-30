import { Component, computed, inject, signal } from '@angular/core';
import { AuthService } from '../../core/auth/auth.service';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { PersonSource, WghnPerson, WghnPersonPicker } from '../../shared/wghn/wghn-person-picker';
import {
  ChecklistApi,
  ChecklistDetail,
  ChecklistGroup,
  ChecklistKind,
  ChecklistOverview,
  ChecklistRole,
  TemplateDraft,
  TemplateItem,
  formatDate,
  formatDateTime,
  kindLabel,
  offsetText,
} from './checklist.api';

type Tab = 'overview' | 'template' | 'groups' | 'settings';

const emptyDraft = (kind: ChecklistKind): TemplateDraft => ({ id: null, kind, title: '', description: '', responsible: 'storemanager', groupId: '', dueOffsetDays: 0 });

/**
 * "On-/Offboarding": the lists of the new and the leaving colleagues with their progress (for those who see lists), and the templates, the groups of the
 * responsible people and the start date of the automatic lists (for those who maintain them). The screen only guides; the service decides and limits everything
 * to what the person may.
 */
@Component({
  selector: 'app-checklists',
  imports: [...PAGE_UI, WghnPersonPicker],
  templateUrl: './checklists.page.html',
})
export class ChecklistsPage {
  private readonly api = inject(ChecklistApi);
  private readonly auth = inject(AuthService);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;

  protected readonly canRead = computed(() => this.auth.privileges().has('checklist:read-all'));
  protected readonly canManage = computed(() => this.auth.privileges().has('checklist:manage-templates'));
  protected readonly tabs = computed(() => [
    ...(this.canRead() ? [{ id: 'overview' as Tab, label: 'Übersicht' }] : []),
    ...(this.canManage() ? [{ id: 'template' as Tab, label: 'Vorlagen' }, { id: 'groups' as Tab, label: 'Gruppen' }, { id: 'settings' as Tab, label: 'Einstellungen' }] : []),
  ]);
  protected readonly tab = signal<Tab>('overview');

  /** The people the picker offers: the service limits them to the reach of the person. */
  protected readonly people: PersonSource = {
    search: async (query) =>
      (await this.api.people(query)).map<WghnPerson>((p) => ({ employeeId: p.employeeId, name: p.name, personnelNumber: p.personnelNumber, homeStoreId: p.homeStoreId, exitDate: null })),
    byIds: async () => [],
  };

  // ---------------------------------------------------------------- overview
  protected readonly lists = signal<ChecklistOverview[] | null>(null);
  protected readonly filter = signal<'all' | 'team' | 'overdue' | 'open'>('all');
  protected readonly shown = computed(() =>
    (this.lists() ?? []).filter((l) => {
      switch (this.filter()) {
        case 'team':
          return l.teamOpen > 0;
        case 'overdue':
          return l.overdue > 0;
        case 'open':
          return l.done < l.total;
        default:
          return true;
      }
    }),
  );
  /** How many open points of the lists belong to the own team (the groups and roles of the person, the store manager role). */
  protected readonly teamTotal = computed(() => (this.lists() ?? []).reduce((sum, l) => sum + l.teamOpen, 0));
  /** In the open list only the points of the own team, or all of them. */
  protected readonly onlyTeam = signal(false);
  protected readonly detailItems = computed(() => (this.detail()?.items ?? []).filter((i) => !this.onlyTeam() || i.mine));
  protected readonly detail = signal<ChecklistDetail | null>(null);
  protected readonly startPerson = signal<WghnPerson | null>(null);
  protected readonly startKind = signal<ChecklistKind>('onboarding');

  // ---------------------------------------------------------------- template
  protected readonly template = signal<TemplateItem[] | null>(null);
  protected readonly draft = signal<TemplateDraft | null>(null);
  protected readonly confirmDelete = signal<string | null>(null);

  // ---------------------------------------------------------------- groups
  protected readonly groups = signal<ChecklistGroup[] | null>(null);
  protected readonly roles = signal<ChecklistRole[]>([]);
  protected readonly groupDraft = signal<{ id: string | null; name: string; isActive: boolean; roleName: string | null; members: { id: string; name: string }[]; roleMembers: { id: string; name: string }[] } | null>(null);

  // ---------------------------------------------------------------- settings
  protected readonly autoFrom = signal('');

  protected readonly kinds: ChecklistKind[] = ['onboarding', 'offboarding'];
  protected readonly kindLabel = kindLabel;
  protected readonly formatDate = formatDate;
  protected readonly formatDateTime = formatDateTime;
  protected readonly offsetText = offsetText;

  constructor() {
    const first = this.tabs()[0];
    if (first) {
      void this.open(first.id);
    }
  }

  protected async open(tab: Tab): Promise<void> {
    this.tab.set(tab);
    this.action.clear();
    await this.action.run(async () => {
      if (tab === 'overview') {
        this.lists.set(await this.api.overview());
      } else if (tab === 'template') {
        this.groups.set(await this.api.groups());
        this.template.set(await this.api.template());
      } else if (tab === 'groups') {
        this.groups.set(await this.api.groups());
        this.roles.set(await this.api.roles());
      } else {
        this.autoFrom.set((await this.api.settings()).autoFrom ?? '');
      }
    });
  }

  // ---------------------------------------------------------------- overview actions
  protected setFilter(event: Event): void {
    this.filter.set((event.target as HTMLSelectElement).value as 'all' | 'team' | 'overdue' | 'open');
  }

  protected async showDetail(list: ChecklistOverview): Promise<void> {
    await this.action.run(async () => this.detail.set(await this.api.detail(list.id)));
  }

  protected async complete(itemId: string): Promise<void> {
    const open = this.detail();
    if (!open) {
      return;
    }
    await this.action.run(async () => {
      await this.api.complete(itemId, '');
      this.detail.set(await this.api.detail(open.id));
      this.lists.set(await this.api.overview());
    });
  }

  protected async reopen(itemId: string): Promise<void> {
    const open = this.detail();
    if (!open) {
      return;
    }
    await this.action.run(async () => {
      await this.api.reopen(itemId);
      this.detail.set(await this.api.detail(open.id));
      this.lists.set(await this.api.overview());
    });
  }

  protected setKind(event: Event): void {
    this.startKind.set((event.target as HTMLSelectElement).value === 'offboarding' ? 'offboarding' : 'onboarding');
  }

  protected async start(): Promise<void> {
    const person = this.startPerson();
    if (!person) {
      this.action.error.set('Bitte zuerst eine Person wählen.');
      return;
    }
    const done = await this.action.run(async () => {
      const created = await this.api.start(person.employeeId, this.startKind());
      this.lists.set(await this.api.overview());
      this.detail.set(await this.api.detail(created.id));
    }, `Die Liste für ${person.name} ist angelegt.`);
    if (done) {
      this.startPerson.set(null);
    }
  }

  // ---------------------------------------------------------------- template actions
  protected pointsOf(kind: ChecklistKind): TemplateItem[] {
    return (this.template() ?? []).filter((i) => i.kind === kind);
  }

  protected newPoint(kind: ChecklistKind): void {
    this.draft.set(emptyDraft(kind));
  }

  protected editPoint(i: TemplateItem): void {
    this.draft.set({ id: i.id, kind: i.kind, title: i.title, description: i.description ?? '', responsible: i.responsible, groupId: i.groupId ?? '', dueOffsetDays: i.dueOffsetDays });
  }

  protected setDraft(field: 'title' | 'description', event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.draft.update((d) => (d ? { ...d, [field]: value } : d));
  }

  protected setResponsible(event: Event): void {
    const value = (event.target as HTMLSelectElement).value;
    this.draft.update((d) => (d ? { ...d, responsible: value === 'group' ? 'group' : 'storemanager' } : d));
  }

  protected setGroup(event: Event): void {
    const groupId = (event.target as HTMLSelectElement).value;
    this.draft.update((d) => (d ? { ...d, groupId } : d));
  }

  protected setOffset(event: Event): void {
    const value = Number((event.target as HTMLInputElement).value);
    this.draft.update((d) => (d ? { ...d, dueOffsetDays: Number.isFinite(value) ? Math.trunc(value) : 0 } : d));
  }

  protected async savePoint(): Promise<void> {
    const draft = this.draft();
    if (!draft) {
      return;
    }
    if (!draft.title.trim()) {
      this.action.error.set('Bitte einen Titel eintragen.');
      return;
    }
    if (draft.responsible === 'group' && !draft.groupId) {
      this.action.error.set('Bitte die Gruppe wählen, die den Punkt erledigt.');
      return;
    }
    const done = await this.action.run(async () => {
      await this.api.saveTemplateItem(draft);
      this.template.set(await this.api.template());
    }, 'Der Punkt ist gespeichert. Bestehende Listen ändern sich dadurch nicht.');
    if (done) {
      this.draft.set(null);
    }
  }

  protected async removePoint(item: TemplateItem): Promise<void> {
    if (this.confirmDelete() !== item.id) {
      this.confirmDelete.set(item.id);
      return;
    }
    this.confirmDelete.set(null);
    await this.action.run(async () => {
      await this.api.deleteTemplateItem(item.id);
      this.template.set(await this.api.template());
    }, 'Der Punkt ist entfernt. Bestehende Listen behalten ihn.');
  }

  // ---------------------------------------------------------------- group actions
  protected newGroup(): void {
    this.groupDraft.set({ id: null, name: '', isActive: true, roleName: null, members: [], roleMembers: [] });
  }

  /** A group named like the role: everybody who has the role belongs to it. */
  protected newGroupFromRole(event: Event): void {
    const select = event.target as HTMLSelectElement;
    const role = this.roles().find((r) => r.name === select.value);
    select.value = '';
    if (role) {
      this.groupDraft.set({ id: null, name: role.name, isActive: true, roleName: role.name, members: [], roleMembers: [] });
    }
  }

  protected setGroupRole(event: Event): void {
    const value = (event.target as HTMLSelectElement).value;
    this.groupDraft.update((d) => (d ? { ...d, roleName: value || null } : d));
  }

  protected roleCount(name: string | null): number {
    return this.roles().find((r) => r.name === name)?.members ?? 0;
  }

  protected editGroup(g: ChecklistGroup): void {
    this.groupDraft.set({ id: g.id, name: g.name, isActive: g.isActive, roleName: g.roleName, members: [...g.members], roleMembers: [...g.roleMembers] });
  }

  protected setGroupName(event: Event): void {
    const name = (event.target as HTMLInputElement).value;
    this.groupDraft.update((d) => (d ? { ...d, name } : d));
  }

  protected setGroupActive(event: Event): void {
    const isActive = (event.target as HTMLInputElement).checked;
    this.groupDraft.update((d) => (d ? { ...d, isActive } : d));
  }

  protected addMember(person: WghnPerson | null): void {
    if (!person) {
      return;
    }
    this.groupDraft.update((d) => (d && !d.members.some((m) => m.id === person.employeeId) ? { ...d, members: [...d.members, { id: person.employeeId, name: person.name }] } : d));
  }

  protected removeMember(id: string): void {
    this.groupDraft.update((d) => (d ? { ...d, members: d.members.filter((m) => m.id !== id) } : d));
  }

  protected async saveGroup(): Promise<void> {
    const draft = this.groupDraft();
    if (!draft) {
      return;
    }
    if (!draft.name.trim()) {
      this.action.error.set('Bitte einen Namen für die Gruppe eintragen.');
      return;
    }
    const done = await this.action.run(async () => {
      await this.api.saveGroup(draft.id, draft.name, draft.isActive, draft.members.map((m) => m.id), draft.roleName);
      this.groups.set(await this.api.groups());
    }, 'Die Gruppe ist gespeichert.');
    if (done) {
      this.groupDraft.set(null);
    }
  }

  // ---------------------------------------------------------------- settings actions
  protected setAutoFrom(event: Event): void {
    this.autoFrom.set((event.target as HTMLInputElement).value);
  }

  protected async saveSettings(): Promise<void> {
    await this.action.run(async () => {
      const saved = await this.api.saveSettings(this.autoFrom() || null);
      this.autoFrom.set(saved.autoFrom ?? '');
    }, this.autoFrom() ? 'Gespeichert: ab diesem Datum entstehen die Listen automatisch.' : 'Gespeichert: es entstehen keine Listen automatisch.');
  }
}
