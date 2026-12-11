import { Component, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { ExpenseApi, ExpenseListKind, ExpenseLists, ExpenseOption, MAX_NAME_LENGTH, optionNameProblem } from './expense.api';

/**
 * "Spesen-Listen" (Verwalten, privilege `expense:manage-lists`): the kinds of expense and the currencies offered in the Spesenabrechnung. Entries are only deactivated,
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
    }
  `,
})
export class ExpenseListsPage {
  private readonly api = inject(ExpenseApi);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly maxLength = MAX_NAME_LENGTH;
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
    await this.action.run(async () => this.lists.set(await this.api.lists()));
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
