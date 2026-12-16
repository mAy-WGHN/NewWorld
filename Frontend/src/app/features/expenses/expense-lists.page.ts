import { Component, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { ExpenseApi, ExpenseCostCenter, ExpenseListKind, ExpenseLists, ExpenseOption, MAX_COST_CENTER_LENGTH, MAX_NAME_LENGTH, costCenterProblem, optionNameProblem } from './expense.api';

/**
 * "Spesen-Listen" (Verwalten, privilege `expense:manage-lists`): the kinds of expense and the currencies offered in the Spesenabrechnung, and the cost center kept for each person who may enter expenses (seen only by the accounting in the statistic, never by the person). Entries are only deactivated,
 * never deleted, because earlier expenses refer to them. The screen only guides, the service checks every request.
 */
@Component({
  selector: 'app-expense-lists',
  imports: [...PAGE_UI],
  template: `
    <p class="m-0 mb-1 text-xs font-semibold uppercase tracking-widest text-on-surface-variant">Verwaltung</p>
    <wghn-page-head title="Spesen-Listen" />
    <p class="m-0 mb-5 text-on-surface-variant">
      Was in der Spesenabrechnung zur Auswahl steht: die Arten der Ausgabe (zum Beispiel Taxi, Übernachtung, Bewirtung) und die Währungen. Ein deaktivierter Eintrag kann nicht mehr gewählt werden, bleibt aber bei alten Ausgaben stehen.
    </p>

    <wghn-action-messages [state]="action" />

    @if (lists(); as l) {
      <div class="grid gap-6 md:grid-cols-2">
        @for (section of sections; track section.kind) {
          <section class="rounded-2xl border border-outline-variant bg-surface-container-lowest px-5 py-5" [attr.aria-labelledby]="section.kind + '-title'" [attr.data-kind]="section.kind">
            <h2 [id]="section.kind + '-title'" class="m-0 mb-3 text-xl font-semibold">{{ section.title }}</h2>

            @if (entries(l, section.kind).length === 0) {
              <p class="m-0 mb-3 text-on-surface-variant" data-testid="empty">Noch nichts angelegt.</p>
            } @else {
              <ul class="m-0 mb-4 flex list-none flex-col gap-2 p-0" data-testid="entries">
                @for (e of entries(l, section.kind); track e.id) {
                  <li class="flex flex-wrap items-center justify-between gap-3 rounded-xl border border-outline-variant px-4 py-2" data-testid="entry" [attr.data-active]="e.active">
                    @if (editing() === e.id) {
                      <form class="flex flex-wrap items-center gap-2" data-testid="rename-form" (submit)="$event.preventDefault(); saveRename(section.kind, e)">
                        <mat-form-field class="min-w-40">
                          <mat-label>Name</mat-label>
                          <input matInput required [attr.maxlength]="maxLength" data-testid="rename-name" [value]="editName()" (input)="editName.set($any($event.target).value)" />
                        </mat-form-field>
                        <button mat-flat-button type="submit" data-testid="rename-save" [disabled]="busy()">Speichern</button>
                        <button mat-stroked-button type="button" data-testid="rename-cancel" (click)="editing.set(null)">Abbrechen</button>
                      </form>
                    } @else {
                      <span>
                        <strong data-testid="entry-name">{{ e.name }}</strong>
                        <span
                          class="ml-2 inline-block whitespace-nowrap rounded-full px-3 py-0.5 text-sm"
                          [class.bg-primary-container]="e.active"
                          [class.bg-surface-container]="!e.active"
                          data-testid="entry-status"
                          >{{ e.active ? 'Aktiv' : 'Deaktiviert' }}</span
                        >
                      </span>
                      <span class="flex flex-wrap gap-2">
                        <button mat-stroked-button type="button" data-action="rename" [disabled]="busy()" (click)="startRename(e)">Umbenennen</button>
                        <button mat-stroked-button type="button" data-action="toggle" [disabled]="busy()" (click)="toggle(section.kind, e)">{{ e.active ? 'Deaktivieren' : 'Aktivieren' }}</button>
                      </span>
                    }
                  </li>
                }
              </ul>
            }

            <form class="flex flex-wrap items-center gap-2" data-testid="add-form" (submit)="$event.preventDefault(); add(section.kind)">
              <mat-form-field class="min-w-40">
                <mat-label>{{ section.newLabel }}</mat-label>
                <input matInput required [attr.maxlength]="maxLength" data-testid="add-name" [value]="newName(section.kind)" (input)="setNewName(section.kind, $any($event.target).value)" />
              </mat-form-field>
              <button mat-flat-button type="submit" data-testid="add-submit" [disabled]="busy()">Anlegen</button>
            </form>
          </section>
        }
      </div>

      <section class="mt-6 rounded-2xl border border-outline-variant bg-surface-container-lowest px-5 py-5" aria-labelledby="cost-centers-title" data-testid="cost-centers">
        <h2 id="cost-centers-title" class="m-0 mb-1 text-xl font-semibold">Kostenstellen</h2>
        <p class="m-0 mb-3 text-on-surface-variant">
          Die Kostenstelle je Person, die Spesen erfassen darf (freier Text, höchstens {{ costCenterLength }} Zeichen). Sie steht nur in der Statistik, im PDF und im Excel der Finanzbuchhaltung, die Person selbst sieht sie nicht.
        </p>
        @if (costCenters().length === 0) {
          <p class="m-0 text-on-surface-variant" data-testid="cost-centers-empty">Noch niemand darf Spesen erfassen. Das Recht dazu vergibst du in „Rollen und Rechte“.</p>
        } @else {
          <ul class="m-0 flex list-none flex-col gap-2 p-0">
            @for (p of costCenters(); track p.employeeId) {
              <li class="flex flex-wrap items-center justify-between gap-3 rounded-xl border border-outline-variant px-4 py-2" data-testid="cost-center-row" [attr.data-employee]="p.employeeId">
                <span>
                  <strong data-testid="cost-center-name">{{ p.name }}</strong>
                  <span class="ml-2 text-on-surface-variant">{{ p.personnelNumber }}</span>
                </span>
                <form class="flex flex-wrap items-center gap-2" (submit)="$event.preventDefault(); saveCostCenter(p)">
                  <mat-form-field class="w-40">
                    <mat-label>Kostenstelle</mat-label>
                    <input matInput [attr.maxlength]="costCenterLength" data-testid="cost-center-input" [value]="costCenterValue(p)" (input)="setCostCenter(p, $any($event.target).value)" />
                  </mat-form-field>
                  <button mat-flat-button type="submit" data-testid="cost-center-save" [disabled]="busy()">Speichern</button>
                </form>
              </li>
            }
          </ul>
        }
      </section>
    }
  `,
})
export class ExpenseListsPage {
  private readonly api = inject(ExpenseApi);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly maxLength = MAX_NAME_LENGTH;
  protected readonly costCenterLength = MAX_COST_CENTER_LENGTH;
  protected readonly costCenters = signal<ExpenseCostCenter[]>([]);
  private readonly costCenterEdits = signal<Record<string, string>>({});
  protected readonly lists = signal<ExpenseLists | null>(null);
  protected readonly editing = signal<string | null>(null);
  protected readonly editName = signal('');
  private readonly names = signal<Record<ExpenseListKind, string>>({ categories: '', currencies: '' });

  protected readonly sections: { kind: ExpenseListKind; title: string; newLabel: string }[] = [
    { kind: 'categories', title: 'Arten der Ausgabe', newLabel: 'Neue Art, z. B. Taxi' },
    { kind: 'currencies', title: 'Währungen', newLabel: 'Neue Währung, z. B. CHF' },
  ];

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    await this.action.run(async () => {
      this.lists.set(await this.api.lists());
      this.costCenters.set(await this.api.costCenters());
    });
  }

  protected costCenterValue(person: ExpenseCostCenter): string {
    return this.costCenterEdits()[person.employeeId] ?? person.costCenter ?? '';
  }

  protected setCostCenter(person: ExpenseCostCenter, value: string): void {
    this.costCenterEdits.update((e) => ({ ...e, [person.employeeId]: value }));
  }

  protected async saveCostCenter(person: ExpenseCostCenter): Promise<void> {
    const value = this.costCenterValue(person);
    const problem = costCenterProblem(value);
    if (problem) {
      this.action.clear();
      this.action.error.set(problem);
      return;
    }
    const done = await this.action.run(async () => {
      const saved = await this.api.setCostCenter(person.employeeId, value);
      this.costCenters.update((all) => all.map((p) => (p.employeeId === saved.employeeId ? saved : p)));
    });
    if (done) {
      this.costCenterEdits.update((e) => {
        const { [person.employeeId]: _removed, ...rest } = e;
        return rest;
      });
      this.action.status.set(value.trim() ? `Kostenstelle für ${person.name} gespeichert.` : `Kostenstelle von ${person.name} entfernt.`);
    }
  }

  protected entries(lists: ExpenseLists, kind: ExpenseListKind): ExpenseOption[] {
    return lists[kind];
  }

  protected newName(kind: ExpenseListKind): string {
    return this.names()[kind];
  }

  protected setNewName(kind: ExpenseListKind, value: string): void {
    this.names.update((n) => ({ ...n, [kind]: value }));
  }

  protected async add(kind: ExpenseListKind): Promise<void> {
    const name = this.names()[kind];
    const problem = optionNameProblem(name);
    if (problem) {
      this.action.clear();
      this.action.error.set(problem);
      return;
    }
    const done = await this.action.run(async () => {
      await this.api.createOption(kind, name);
      this.lists.set(await this.api.lists());
    });
    if (done) {
      this.setNewName(kind, '');
      this.action.status.set(`„${name.trim()}“ ist angelegt.`);
    }
  }

  protected startRename(option: ExpenseOption): void {
    this.action.clear();
    this.editing.set(option.id);
    this.editName.set(option.name);
  }

  protected async saveRename(kind: ExpenseListKind, option: ExpenseOption): Promise<void> {
    const problem = optionNameProblem(this.editName());
    if (problem) {
      this.action.clear();
      this.action.error.set(problem);
      return;
    }
    const done = await this.action.run(async () => {
      await this.api.updateOption(kind, option.id, { name: this.editName() });
      this.lists.set(await this.api.lists());
    });
    if (done) {
      this.editing.set(null);
      this.action.status.set('Der Name ist geändert.');
    }
  }

  protected async toggle(kind: ExpenseListKind, option: ExpenseOption): Promise<void> {
    const active = !option.active;
    const done = await this.action.run(async () => {
      await this.api.updateOption(kind, option.id, { active });
      this.lists.set(await this.api.lists());
    });
    if (done) {
      this.action.status.set(active ? `„${option.name}“ ist wieder aktiv.` : `„${option.name}“ ist deaktiviert und kann nicht mehr gewählt werden.`);
    }
  }
}
