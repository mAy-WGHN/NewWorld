import { Component, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { MAX_NAME_LENGTH, StoreRegister, StoreRegisterApi, StoreRegisterKind, StoreRegisterList, kindName, nameProblem } from './store-register.api';

/**
 * "Filialen" (Verwalten, decision 66): which registers and which key box a store has. BC does not deliver this, so the Head Office maintains it here. The seal check
 * ("Kassenregister"), the change money count and the money count run per register (the key box has only a seal). Entries are never deleted, only deactivated. The screen only
 * guides, the service checks every request (privilege `storeregister:manage`, limited to stores).
 */
@Component({
  selector: 'app-store-registers',
  imports: [...PAGE_UI],
  template: `
    <p class="m-0 mb-1 text-xs font-semibold uppercase tracking-widest text-on-surface-variant">Verwaltung</p>
    <wghn-page-head title="Filialen" />
    <p class="m-0 mb-5 text-on-surface-variant">
      Welche Kassen und welchen Schlüsselbehälter eine Filiale hat. Das liefert BC nicht, deshalb pflegen wir es hier. Siegel, Wechselgeld und Geldzählung richten sich danach.
    </p>

    <wghn-action-messages [state]="action" />

    @if (data(); as d) {
      @if (d.stores.length === 0) {
        <p class="m-0 text-on-surface-variant" data-testid="no-stores">Für dich ist keine Filiale freigegeben.</p>
      } @else {
        <mat-form-field class="mb-4 w-full max-w-md">
          <mat-label>Filiale</mat-label>
          <select matNativeControl data-testid="store" [value]="storeId()" (change)="chooseStore($event)">
            <option value="" disabled [selected]="!storeId()">Filiale wählen</option>
            @for (s of d.stores; track s.id) {
              <option [value]="s.id" [selected]="s.id === storeId()">{{ s.number }} {{ s.name }}</option>
            }
          </select>
        </mat-form-field>
      }

      @if (storeId()) {
        <section class="mb-6 rounded-2xl border border-outline-variant bg-surface-container-lowest px-5 py-5" aria-labelledby="entries-title">
          <h2 id="entries-title" class="m-0 mb-3 text-xl font-semibold">Kassen und Schlüsselbehälter</h2>
          @if (entries().length === 0) {
            <p class="m-0 text-on-surface-variant" data-testid="empty">Für diese Filiale ist noch nichts gepflegt.</p>
          } @else {
            <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="entries">
              @for (e of entries(); track e.id) {
                <li class="flex flex-wrap items-center justify-between gap-3 rounded-xl border border-outline-variant px-4 py-2" data-testid="entry" [attr.data-active]="e.active" [attr.data-kind]="e.kind">
                  @if (editing() === e.id) {
                    <form class="flex flex-wrap items-center gap-2" data-testid="rename-form" (submit)="$event.preventDefault(); saveRename(e)">
                      <mat-form-field class="min-w-56">
                        <mat-label>Name</mat-label>
                        <input matInput required [attr.maxlength]="maxLength" data-testid="rename-name" [value]="editName()" (input)="setEditName($event)" />
                      </mat-form-field>
                      <button mat-flat-button type="submit" data-testid="rename-save" [disabled]="busy()">Speichern</button>
                      <button mat-stroked-button type="button" data-testid="rename-cancel" (click)="editing.set(null)">Abbrechen</button>
                    </form>
                  } @else {
                    <span>
                      <strong data-testid="entry-name">{{ e.name }}</strong>
                      <small class="ml-2 text-on-surface-variant" data-testid="entry-kind">{{ kindName(e.kind) }}</small>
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
                      <button mat-stroked-button type="button" data-action="toggle" [disabled]="busy()" (click)="toggle(e)">{{ e.active ? 'Deaktivieren' : 'Aktivieren' }}</button>
                    </span>
                  }
                </li>
              }
            </ul>
          }
        </section>

        <form class="rounded-2xl border border-outline-variant bg-surface-container-low px-5 py-4" data-testid="create-form" (submit)="$event.preventDefault(); create()">
          <h2 class="m-0 mb-3 text-lg font-medium">Hinzufügen</h2>
          <div class="flex flex-wrap items-end gap-3">
            <mat-form-field class="min-w-56">
              <mat-label>Name</mat-label>
              <input matInput required [attr.maxlength]="maxLength" data-testid="new-name" [value]="newName()" (input)="setNewName($event)" />
            </mat-form-field>
            <mat-form-field class="min-w-48">
              <mat-label>Art</mat-label>
              <select matNativeControl data-testid="new-kind" [value]="newKind()" (change)="setNewKind($event)">
                <option value="register" [selected]="newKind() === 'register'">Kasse</option>
                @if (!hasActiveKeybox()) {
                  <option value="keybox" [selected]="newKind() === 'keybox'">Schlüsselbehälter</option>
                }
              </select>
            </mat-form-field>
            <button mat-flat-button type="submit" class="mb-5" data-testid="create-save" [disabled]="busy()">Hinzufügen</button>
          </div>
          @if (hasActiveKeybox()) {
            <p class="m-0 text-sm text-on-surface-variant" data-testid="keybox-hint">Diese Filiale hat schon einen aktiven Schlüsselbehälter; es kann nur einen geben.</p>
          }
        </form>
      }
    } @else if (!action.error()) {
      <wghn-loading />
    }
  `,
})
export class StoreRegistersPage {
  private readonly api = inject(StoreRegisterApi);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly data = signal<StoreRegisterList | null>(null);
  protected readonly storeId = signal('');
  protected readonly editing = signal<string | null>(null);
  protected readonly editName = signal('');
  protected readonly newName = signal('');
  protected readonly newKind = signal<StoreRegisterKind>('register');

  protected readonly maxLength = MAX_NAME_LENGTH;
  protected readonly kindName = kindName;
  /** The entries of the chosen store: key box first, then the registers by name. */
  protected readonly entries = computed(() =>
    (this.data()?.items ?? [])
      .filter((i) => i.storeId === this.storeId())
      .sort((a, b) => (a.kind === b.kind ? a.name.localeCompare(b.name, 'de', { numeric: true }) : a.kind === 'keybox' ? -1 : 1)),
  );
  protected readonly hasActiveKeybox = computed(() => this.entries().some((e) => e.kind === 'keybox' && e.active));

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    await this.action.run(async () => {
      const data = await this.api.list();
      this.data.set(data);
      if (data.stores.length === 1) {
        this.storeId.set(data.stores[0].id);
      }
    });
  }

  protected chooseStore(event: Event): void {
    this.storeId.set((event.target as HTMLSelectElement).value);
    this.editing.set(null);
    this.newKind.set('register');
    this.action.clear();
  }

  protected setNewName(event: Event): void {
    this.newName.set((event.target as HTMLInputElement).value);
  }

  protected setEditName(event: Event): void {
    this.editName.set((event.target as HTMLInputElement).value);
  }

  protected setNewKind(event: Event): void {
    this.newKind.set((event.target as HTMLSelectElement).value as StoreRegisterKind);
  }

  protected async create(): Promise<void> {
    const problem = nameProblem(this.newName());
    if (problem) {
      this.action.error.set(problem);
      return;
    }
    const name = this.newName().trim();
    const kind = this.hasActiveKeybox() ? 'register' : this.newKind();
    await this.action.run(async () => {
      await this.api.create(this.storeId(), name, kind);
      this.newName.set('');
      this.newKind.set('register');
      this.data.set(await this.api.list());
    }, `„${name}“ wurde hinzugefügt.`);
  }

  protected startRename(entry: StoreRegister): void {
    this.action.clear();
    this.editName.set(entry.name);
    this.editing.set(entry.id);
  }

  protected async saveRename(entry: StoreRegister): Promise<void> {
    const problem = nameProblem(this.editName());
    if (problem) {
      this.action.error.set(problem);
      return;
    }
    const name = this.editName().trim();
    if (name === entry.name) {
      this.editing.set(null);
      return;
    }
    await this.action.run(async () => {
      await this.api.update(entry.id, { name });
      this.editing.set(null);
      this.data.set(await this.api.list());
    }, `„${entry.name}“ heißt jetzt „${name}“.`);
  }

  protected async toggle(entry: StoreRegister): Promise<void> {
    const active = !entry.active;
    await this.action.run(
      async () => {
        await this.api.update(entry.id, { active });
        this.data.set(await this.api.list());
      },
      active ? `„${entry.name}“ ist wieder aktiv.` : `„${entry.name}“ ist deaktiviert und wird nicht mehr abgefragt.`,
    );
  }
}
