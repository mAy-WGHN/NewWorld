import { Component, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { PersonSource, WghnPerson, WghnPersonPicker } from '../../shared/wghn/wghn-person-picker';
import { AdminDepartment, AdminRole, AdminTopic, OfficeHoursApi } from './office-hours.api';

/**
 * "Sprechstunden-Abteilungen": the administration creates the departments that offer office hours, links each to a **role** (everybody with the role is the team)
 * and sets the topics with the people who answer them (without people the whole team answers). The service decides; the page only guides.
 */
@Component({
  selector: 'app-office-hours-admin',
  imports: [...PAGE_UI, WghnPersonPicker],
  template: `
    <p class="m-0 mb-1 text-xs font-semibold uppercase tracking-widest text-on-surface-variant">Verwaltung</p>
    <wghn-page-head title="Sprechstunden-Abteilungen" />
    <p class="m-0 mb-5 text-on-surface-variant">
      Eine Abteilung gehört zu einer Rolle: Wer die Rolle hat, ist im Team und darf Sprechstunden anbieten, Anfragen beantworten und „Außer Haus“ gehen. Themenbereiche kann ein Teil des Teams
      beantworten, zum Beispiel nur zwei Personen den Datenschutz.
    </p>
    <wghn-action-messages [state]="action" />

    <form class="mb-6 flex flex-wrap items-end gap-3 rounded-2xl border border-outline-variant bg-surface-container-low px-5 py-4" data-testid="department-form" (submit)="$event.preventDefault(); saveDepartment()">
      <h2 class="m-0 w-full text-lg font-medium">{{ draft().id ? 'Abteilung bearbeiten' : 'Abteilung anlegen' }}</h2>
      <label class="flex flex-col gap-1 font-medium">
        Name
        <input class="rounded-xl border border-outline-variant bg-surface px-3 py-2" maxlength="100" data-testid="department-name" [value]="draft().name" (input)="setName($event)" />
      </label>
      <label class="flex flex-col gap-1 font-medium">
        Rolle
        <select class="rounded-xl border border-outline-variant bg-surface px-3 py-2" data-testid="department-role" (change)="setRole($event)">
          <option value="" [selected]="!draft().roleName">Rolle wählen</option>
          @for (r of roles(); track r.name) {
            <option [value]="r.name" [selected]="draft().roleName === r.name">{{ r.name }} ({{ r.members }})</option>
          }
        </select>
      </label>
      <label class="mb-2 flex items-center gap-2">
        <input type="checkbox" data-testid="department-active" [checked]="draft().isActive" (change)="setActive($event)" />
        Aktiv
      </label>
      <button mat-flat-button type="submit" data-testid="department-save" [disabled]="busy()">Speichern</button>
      @if (draft().id) {
        <button mat-stroked-button type="button" (click)="newDepartment()">Abbrechen</button>
      }
    </form>

    @if (departments(); as list) {
      @if (list.length === 0) {
        <p class="m-0 text-on-surface-variant" data-testid="no-departments">Noch keine Abteilung.</p>
      }
      @for (d of list; track d.id) {
        <section class="mb-5 rounded-2xl border border-outline-variant bg-surface-container-lowest px-5 py-4" data-testid="department">
          <div class="mb-3 flex flex-wrap items-center justify-between gap-3">
            <div>
              <h2 class="m-0 text-xl font-semibold" [class.opacity-60]="!d.isActive">{{ d.name }}</h2>
              <small class="text-on-surface-variant">Rolle „{{ d.roleName }}“ · {{ d.teamSize }} Personen im Team{{ d.isActive ? '' : ' · nicht aktiv' }}</small>
            </div>
            <button mat-stroked-button type="button" data-action="edit-department" [disabled]="busy()" (click)="editDepartment(d)">Bearbeiten</button>
          </div>
          <div class="flex flex-col gap-2" role="list">
            @for (t of d.topics; track t.id) {
              <wghn-row-card data-testid="topic">
                <div class="flex flex-wrap items-center justify-between gap-3">
                  <div>
                    <strong [class.opacity-60]="!t.isActive">{{ t.name }}</strong>
                    <small class="block text-on-surface-variant" data-testid="topic-persons">
                      {{ t.persons.length === 0 ? 'Beantwortet vom ganzen Team' : 'Beantwortet von ' + personNames(t) }}{{ t.isActive ? '' : ' · nicht aktiv' }}
                    </small>
                  </div>
                  <button mat-stroked-button type="button" data-action="edit-topic" [disabled]="busy()" (click)="editTopic(d, t)">Bearbeiten</button>
                </div>
              </wghn-row-card>
            }
          </div>
          <button mat-button class="mt-2" type="button" data-action="new-topic" [disabled]="busy()" (click)="newTopic(d)">+ Themenbereich</button>
        </section>
      }
    } @else {
      <wghn-loading />
    }

    @if (topicDraft(); as t) {
      <form class="rounded-2xl border border-outline-variant bg-surface-container-low px-5 py-4" data-testid="topic-form" (submit)="$event.preventDefault(); saveTopic()">
        <h2 class="m-0 mb-3 text-lg font-medium">{{ t.id ? 'Themenbereich bearbeiten' : 'Themenbereich anlegen' }}</h2>
        <div class="mb-3 flex flex-wrap items-end gap-3">
          <label class="flex flex-col gap-1 font-medium">
            Name
            <input class="rounded-xl border border-outline-variant bg-surface px-3 py-2" maxlength="100" data-testid="topic-name" [value]="t.name" (input)="setTopicName($event)" />
          </label>
          <label class="mb-2 flex items-center gap-2">
            <input type="checkbox" data-testid="topic-active" [checked]="t.isActive" (change)="setTopicActive($event)" />
            Aktiv
          </label>
        </div>
        <span class="font-medium">Wer beantwortet das Thema (ohne Auswahl das ganze Team)</span>
        <div class="my-2 flex flex-wrap gap-2" data-testid="topic-members">
          @for (p of t.persons; track p.id) {
            <span class="inline-flex items-center gap-1 rounded-full bg-surface-container px-3 py-1" data-testid="topic-member">
              {{ p.name }}
              <button type="button" class="bg-transparent px-1" [attr.aria-label]="p.name + ' entfernen'" data-action="remove-person" (click)="removePerson(p.id)">✕</button>
            </span>
          }
        </div>
        <wghn-person-picker label="Person hinzufügen" inputId="topic-person" [source]="people" [selectedId]="null" (picked)="addPerson($event)" />
        <div class="mt-3 flex gap-2">
          <button mat-flat-button type="submit" data-testid="topic-save" [disabled]="busy()">Speichern</button>
          <button mat-stroked-button type="button" (click)="topicDraft.set(null)">Abbrechen</button>
        </div>
      </form>
    }
  `,
})
export class OfficeHoursAdminPage {
  private readonly api = inject(OfficeHoursApi);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;

  protected readonly departments = signal<AdminDepartment[] | null>(null);
  protected readonly roles = signal<AdminRole[]>([]);
  protected readonly draft = signal<{ id: string | null; name: string; roleName: string; isActive: boolean }>({ id: null, name: '', roleName: '', isActive: true });
  protected readonly topicDraft = signal<{ departmentId: string; id: string | null; name: string; isActive: boolean; persons: { id: string; name: string }[] } | null>(null);

  /** The people the picker offers (name search in the copy of the employees of the portal). */
  protected readonly people: PersonSource = {
    search: async (query) => (await this.api.people(query)).map<WghnPerson>((p) => ({ employeeId: p.employeeId, name: p.name, personnelNumber: p.personnelNumber })),
    byIds: async () => [],
  };

  constructor() {
    void this.action.run(async () => {
      this.roles.set(await this.api.adminRoles());
      this.departments.set(await this.api.adminDepartments());
    });
  }

  protected personNames(topic: AdminTopic): string {
    return topic.persons.map((p) => p.name).join(', ');
  }

  // ---------------------------------------------------------------- department
  protected newDepartment(): void {
    this.draft.set({ id: null, name: '', roleName: '', isActive: true });
  }

  protected editDepartment(d: AdminDepartment): void {
    this.draft.set({ id: d.id, name: d.name, roleName: d.roleName, isActive: d.isActive });
  }

  protected setName(event: Event): void {
    const name = (event.target as HTMLInputElement).value;
    this.draft.update((d) => ({ ...d, name }));
  }

  protected setRole(event: Event): void {
    const roleName = (event.target as HTMLSelectElement).value;
    this.draft.update((d) => ({ ...d, roleName }));
  }

  protected setActive(event: Event): void {
    const isActive = (event.target as HTMLInputElement).checked;
    this.draft.update((d) => ({ ...d, isActive }));
  }

  protected async saveDepartment(): Promise<void> {
    const draft = this.draft();
    if (!draft.name.trim() || !draft.roleName) {
      this.action.error.set('Bitte einen Namen eintragen und eine Rolle wählen.');
      return;
    }
    const done = await this.action.run(async () => {
      await this.api.saveDepartment(draft.id, draft.name, draft.roleName, draft.isActive);
      this.departments.set(await this.api.adminDepartments());
    }, 'Die Abteilung ist gespeichert.');
    if (done) {
      this.newDepartment();
    }
  }

  // ---------------------------------------------------------------- topics
  protected newTopic(d: AdminDepartment): void {
    this.topicDraft.set({ departmentId: d.id, id: null, name: '', isActive: true, persons: [] });
  }

  protected editTopic(d: AdminDepartment, t: AdminTopic): void {
    this.topicDraft.set({ departmentId: d.id, id: t.id, name: t.name, isActive: t.isActive, persons: [...t.persons] });
  }

  protected setTopicName(event: Event): void {
    const name = (event.target as HTMLInputElement).value;
    this.topicDraft.update((t) => (t ? { ...t, name } : t));
  }

  protected setTopicActive(event: Event): void {
    const isActive = (event.target as HTMLInputElement).checked;
    this.topicDraft.update((t) => (t ? { ...t, isActive } : t));
  }

  protected addPerson(person: WghnPerson | null): void {
    if (person) {
      this.topicDraft.update((t) => (t && !t.persons.some((p) => p.id === person.employeeId) ? { ...t, persons: [...t.persons, { id: person.employeeId, name: person.name }] } : t));
    }
  }

  protected removePerson(id: string): void {
    this.topicDraft.update((t) => (t ? { ...t, persons: t.persons.filter((p) => p.id !== id) } : t));
  }

  protected async saveTopic(): Promise<void> {
    const draft = this.topicDraft();
    if (!draft) {
      return;
    }
    if (!draft.name.trim()) {
      this.action.error.set('Bitte einen Namen für den Themenbereich eintragen.');
      return;
    }
    const done = await this.action.run(async () => {
      await this.api.saveTopic(draft.departmentId, draft.id, draft.name, draft.isActive, draft.persons.map((p) => p.id));
      this.departments.set(await this.api.adminDepartments());
    }, 'Der Themenbereich ist gespeichert.');
    if (done) {
      this.topicDraft.set(null);
    }
  }
}
