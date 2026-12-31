import { Component, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { PersonSource, WghnPerson, WghnPersonPicker } from '../../shared/wghn/wghn-person-picker';
import { MAX_MIXED_NAME, MixedRoster, MixedRosterApi, MixedRosterPerson, mixedRosterProblem } from './mixed-roster.api';

interface Draft {
  /** `null` for a new one. */
  id: string | null;
  name: string;
  people: MixedRosterPerson[];
}

/**
 * "Dienstplan verwalten" (Verwalten): the mixed rosters, their names and their people. The shifts stay in Business Central; here is only who is
 * shown together. The service checks every request (privilege `schedule:manage-mixed`).
 */
@Component({
  selector: 'app-roster-manage',
  imports: [...PAGE_UI, WghnPersonPicker],
  template: `
    <p class="m-0 mb-1 text-xs font-semibold uppercase tracking-widest text-on-surface-variant">Verwaltung</p>
    <wghn-page-head title="Dienstplan verwalten" />
    <h2 class="m-0 mb-1 text-xl font-semibold">Mischpläne</h2>
    <p class="m-0 mb-5 text-on-surface-variant">
      Ein Mischplan zeigt ausgewählte Personen aus beliebigen Filialen in einem gemeinsamen Dienstplan, zum Beispiel alle Springer. Die Schichten kommen weiter aus Business Central. Angesehen wird
      er unter „Dienstplan“.
    </p>

    <wghn-action-messages [state]="action" />

    @if (draft(); as d) {
      <form class="mb-6 rounded-2xl border border-outline-variant bg-surface-container-low px-5 py-5" data-testid="form" (submit)="$event.preventDefault(); save()">
        <h3 class="m-0 mb-3 text-lg font-medium">{{ d.id ? 'Mischplan bearbeiten' : 'Neuer Mischplan' }}</h3>
        <mat-form-field class="w-full max-w-md">
          <mat-label>Name</mat-label>
          <input matInput required placeholder="z. B. Springerplan" data-testid="name" [attr.maxlength]="maxName" [value]="d.name" (input)="setName($event)" />
        </mat-form-field>

        <h4 class="mt-2 mb-2 text-sm font-medium">Personen ({{ d.people.length }})</h4>
        @if (d.people.length === 0) {
          <p class="m-0 mb-3 text-sm text-on-surface-variant" data-testid="no-people">Noch niemand ausgewählt.</p>
        }
        <ul class="m-0 mb-3 flex max-w-2xl list-none flex-col p-0">
          @for (p of d.people; track p.employeeId) {
            <li class="flex items-center justify-between gap-3 border-0 border-b border-solid border-outline-variant py-1.5" data-testid="member">
              <span>
                <strong>{{ p.name }}</strong>
                <span class="ml-2 text-sm text-on-surface-variant">{{ p.personnelNumber }}</span>
                @if (p.exitDate) {
                  <span class="ml-2 text-[13px] text-error">{{ exitText(p) }}</span>
                }
              </span>
              <button mat-button type="button" data-action="remove-person" [attr.aria-label]="p.name + ' entfernen'" (click)="removePerson(p)">Entfernen</button>
            </li>
          }
        </ul>
        <!-- A new picker after every choice, ready for the next person. -->
        @for (round of [pickRound()]; track round) {
          <div class="mb-4 max-w-md">
            <wghn-person-picker label="Person hinzufügen" inputId="mixed-person" [source]="source" (picked)="addPerson($event)" />
          </div>
        }
        <div class="flex flex-wrap gap-2">
          <button mat-flat-button type="submit" data-testid="save" [disabled]="action.busy()">Speichern</button>
          <button mat-stroked-button type="button" data-testid="cancel" (click)="draft.set(null)">Abbrechen</button>
        </div>
      </form>
    } @else {
      <button mat-flat-button type="button" class="mb-4" data-testid="new" [disabled]="action.busy()" (click)="edit(null)">Neuer Mischplan</button>
    }

    @if (rosters(); as all) {
      @if (all.length === 0) {
        <p class="m-0 text-on-surface-variant" data-testid="empty">Es gibt noch keinen Mischplan.</p>
      }
      <div class="flex flex-col gap-2.5" role="list">
        @for (r of all; track r.id) {
          <wghn-row-card data-testid="roster" [attr.data-id]="r.id">
            <div class="flex flex-wrap items-center justify-between gap-3">
              <div class="min-w-0 flex-1">
                <strong>{{ r.name }}</strong>
                <div class="text-[13px] text-on-surface-variant" data-testid="summary">{{ summary(r) }}</div>
              </div>
              <span class="flex flex-wrap gap-2">
                <button mat-stroked-button type="button" data-action="edit" [disabled]="action.busy()" (click)="edit(r)">Bearbeiten</button>
                <button mat-stroked-button type="button" data-action="ask-delete" [disabled]="action.busy()" (click)="deleting.set(r.id)">Löschen</button>
              </span>
            </div>
            @if (deleting() === r.id) {
              <wghn-confirm-bar [busy]="action.busy()" (confirmed)="remove(r)" (cancelled)="deleting.set(null)">
                „{{ r.name }}“ löschen? Die Dienstpläne in Business Central bleiben unverändert.
              </wghn-confirm-bar>
            }
          </wghn-row-card>
        }
      </div>
    } @else if (!action.error()) {
      <wghn-loading />
    }
  `,
})
export class RosterManagePage {
  private readonly api = inject(MixedRosterApi);

  protected readonly action = new ActionState(mixedRosterProblem);
  protected readonly rosters = signal<MixedRoster[] | null>(null);
  protected readonly draft = signal<Draft | null>(null);
  protected readonly deleting = signal<string | null>(null);
  protected readonly pickRound = signal(0);
  protected readonly maxName = MAX_MIXED_NAME;
  protected readonly source: PersonSource = { search: (query) => this.api.searchPeople(query), byIds: () => Promise.resolve([]) };

  constructor() {
    void this.action.run(() => this.load());
  }

  private async load(): Promise<void> {
    this.rosters.set(await this.api.list());
  }

  protected summary(roster: MixedRoster): string {
    return roster.people.length ? `${roster.people.length} ${roster.people.length === 1 ? 'Person' : 'Personen'}: ${roster.people.map((p) => p.name).join(', ')}` : 'Noch niemand ausgewählt';
  }

  protected exitText(person: MixedRosterPerson): string {
    return `Austritt ${person.exitDate!.split('-').reverse().join('.')}`;
  }

  protected edit(roster: MixedRoster | null): void {
    this.action.clear();
    this.deleting.set(null);
    this.draft.set({ id: roster?.id ?? null, name: roster?.name ?? '', people: [...(roster?.people ?? [])] });
  }

  protected setName(event: Event): void {
    const name = (event.target as HTMLInputElement).value;
    this.draft.update((d) => d && { ...d, name });
  }

  protected addPerson(person: WghnPerson | null): void {
    if (!person) {
      return;
    }
    this.draft.update((d) =>
      !d || d.people.some((p) => p.employeeId === person.employeeId)
        ? d
        : { ...d, people: [...d.people, { employeeId: person.employeeId, name: person.name, personnelNumber: person.personnelNumber ?? null, exitDate: person.exitDate ?? null }] },
    );
    this.pickRound.update((n) => n + 1);
  }

  protected removePerson(person: MixedRosterPerson): void {
    this.draft.update((d) => d && { ...d, people: d.people.filter((p) => p.employeeId !== person.employeeId) });
  }

  protected async save(): Promise<void> {
    const draft = this.draft();
    if (!draft) {
      return;
    }
    const name = draft.name.trim();
    if (!name) {
      this.action.error.set(`Bitte einen Namen mit höchstens ${MAX_MIXED_NAME} Zeichen angeben.`);
      return;
    }
    await this.action.run(async () => {
      await this.api.save(draft.id, name, draft.people.map((p) => p.employeeId));
      this.draft.set(null);
      await this.load();
    }, `„${name}“ ist gespeichert.`);
  }

  protected async remove(roster: MixedRoster): Promise<void> {
    await this.action.run(async () => {
      await this.api.remove(roster.id);
      this.deleting.set(null);
      if (this.draft()?.id === roster.id) {
        this.draft.set(null);
      }
      await this.load();
    }, `„${roster.name}“ ist gelöscht.`);
  }
}
