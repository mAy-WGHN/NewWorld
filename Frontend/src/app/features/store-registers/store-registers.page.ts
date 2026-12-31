import { DatePipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { KeyPersonPicker } from './person-picker';
import { StoreKey, StoreKeyApi, StoreKeyPersonHit } from './store-key.api';
import { MAX_CODE_LENGTH, MAX_NAME_LENGTH, StoreRegister, StoreRegisterApi, StoreRegisterKind, StoreRegisterList, kindName, nameProblem } from './store-register.api';

/**
 * "Filialen" (Verwalten, decision 66): which registers and which key box a store has. BC does not deliver this, so the Head Office maintains it here. The seal check
 * ("Kassenregister"), the change money count and the money count run per register (the key box has only a seal). Entries are never deleted, only deactivated. The screen only
 * guides, the service checks every request (privilege `storeregister:manage`, limited to stores).
 */
@Component({
  selector: 'app-store-registers',
  imports: [...PAGE_UI, KeyPersonPicker, DatePipe],
  template: `
    <p class="m-0 mb-1 text-xs font-semibold uppercase tracking-widest text-on-surface-variant">Verwaltung</p>
    <wghn-page-head title="Filialen" />
    <p class="m-0 mb-5 text-on-surface-variant">
      Welche Kassen, welchen Schlüsselbehälter und welche digitalen Schlüssel eine Filiale hat. Das liefert BC nicht, deshalb pflegen wir es hier. Siegel, Wechselgeld und Geldzählung richten sich danach; ein digitaler Schlüssel zeigt, wer den echten Schlüssel gerade hat.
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

      @if (d.stores.length) {
        <details class="mb-6 rounded-2xl border border-outline-variant bg-surface-container-lowest px-5 py-4" data-testid="codes">
          <summary class="cursor-pointer text-xl font-semibold">
            Filialkürzel <span class="text-sm font-normal text-on-surface-variant" data-testid="codes-count">{{ codesMaintained() }} von {{ d.stores.length }} gepflegt</span>
          </summary>
          <p class="mt-2 mb-3 text-sm text-on-surface-variant">
            Das Kürzel, unter dem BC die Filiale als Arbeitsort führt, zum Beispiel „HO“. BC sagt nicht, zu welcher Filiale es gehört; hier einmal eingetragen, zeigt das Portal den Namen der Filiale.
          </p>
          <form (submit)="$event.preventDefault(); saveCodes()">
            <ul class="m-0 flex max-w-2xl list-none flex-col p-0">
              @for (s of d.stores; track s.id) {
                <li class="border-0 border-b border-solid border-outline-variant">
                  <label class="flex items-center justify-between gap-4 py-1.5">
                    <span
                      ><strong class="mr-2 inline-block min-w-12 tabular-nums">{{ s.number }}</strong
                      >{{ s.name }}</span
                    >
                    <input
                      class="w-32 rounded-md border border-solid border-outline bg-surface px-2 py-1.5 text-base uppercase text-on-surface"
                      autocomplete="off"
                      [attr.maxlength]="maxCodeLength"
                      [attr.aria-label]="'Kürzel von ' + s.number + ' ' + s.name"
                      [attr.data-testid]="'code-' + s.id"
                      [value]="codeEdits().get(s.id) ?? s.code ?? ''"
                      (input)="setCode(s.id, $event)"
                    />
                  </label>
                </li>
              }
            </ul>
            <button mat-flat-button type="submit" class="mt-4" data-testid="codes-save" [disabled]="busy() || changedCodes().length === 0">Kürzel speichern</button>
          </form>
        </details>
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

        <section class="mb-6 rounded-2xl border border-outline-variant bg-surface-container-lowest px-5 py-5" aria-labelledby="keys-title">
          <h2 id="keys-title" class="m-0 mb-1 text-xl font-semibold">Digitale Schlüssel</h2>
          <p class="m-0 mb-3 text-sm text-on-surface-variant">
            Jeder Schlüssel zum Auf- und Absperren der Filiale. Wer ihn hat, gibt ihn im Portal mit dem echten Schlüssel weiter; die Person, die ihn bekommt, bestätigt den Erhalt.
          </p>
          @if (keys().length === 0) {
            <p class="m-0 text-on-surface-variant" data-testid="no-keys">Für diese Filiale ist noch kein Schlüssel gepflegt.</p>
          } @else {
            <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="keys">
              @for (k of keys(); track k.id) {
                <li class="flex flex-col gap-2 rounded-xl border border-outline-variant px-4 py-2" data-testid="key" [attr.data-active]="k.active">
                  @if (editingKey() === k.id) {
                    <form class="flex flex-wrap items-center gap-2" data-testid="key-rename-form" (submit)="$event.preventDefault(); saveKeyRename(k)">
                      <mat-form-field class="min-w-56">
                        <mat-label>Name</mat-label>
                        <input matInput required [attr.maxlength]="maxLength" data-testid="key-rename-name" [value]="editName()" (input)="setEditName($event)" />
                      </mat-form-field>
                      <button mat-flat-button type="submit" data-testid="key-rename-save" [disabled]="busy()">Speichern</button>
                      <button mat-stroked-button type="button" data-testid="key-rename-cancel" (click)="editingKey.set(null)">Abbrechen</button>
                    </form>
                  } @else {
                    <div class="flex flex-wrap items-center justify-between gap-3">
                      <span>
                        <strong data-testid="key-name">{{ k.name }}</strong>
                        <span
                          class="ml-2 inline-block whitespace-nowrap rounded-full px-3 py-0.5 text-sm"
                          [class.bg-primary-container]="k.active"
                          [class.bg-surface-container]="!k.active"
                          data-testid="key-status"
                          >{{ k.active ? 'Aktiv' : 'Deaktiviert' }}</span
                        >
                      </span>
                      <span class="flex flex-wrap gap-2">
                        <button mat-stroked-button type="button" data-action="key-rename" [disabled]="busy()" (click)="startKeyRename(k)">Umbenennen</button>
                        @if (k.active) {
                          <button mat-stroked-button type="button" data-action="key-assign" [disabled]="busy()" (click)="assigning.set(assigning() === k.id ? null : k.id)">Besitzer festlegen</button>
                        }
                        <button mat-stroked-button type="button" data-action="key-toggle" [disabled]="busy()" (click)="toggleKey(k)">{{ k.active ? 'Deaktivieren' : 'Aktivieren' }}</button>
                      </span>
                    </div>
                    <p class="m-0 text-sm" data-testid="key-holder">
                      @if (k.holder; as h) {
                        <span
                          >Hat <strong>{{ h.name }}</strong
                          >@if (k.holderSince) {
                            seit {{ k.holderSince | date: 'dd.MM.yyyy' }}
                          }</span
                        >
                        @if (h.left) {
                          <span class="ml-2 rounded-full bg-attention px-2 py-0.5" data-testid="key-left">ausgeschieden: Schlüssel zurückholen</span>
                        }
                      } @else {
                        <span class="text-on-surface-variant">Niemand hat diesen Schlüssel eingetragen.</span>
                      }
                      @if (k.pending; as p) {
                        <span class="ml-2 text-on-surface-variant" data-testid="key-pending">Übergabe an {{ p.toName ?? 'eine gelöschte Person' }} wartet auf Bestätigung.</span>
                      }
                    </p>
                    @if (assigning() === k.id) {
                      <div data-testid="key-assign-box">
                        <app-key-person-picker label="Neuer Besitzer" [includeMe]="true" (picked)="assignKey(k, $event)" />
                        <p class="m-0 text-sm text-on-surface-variant">
                          Das gilt sofort und ersetzt eine wartende Übergabe. Für die normale Weitergabe nutzt der Besitzer die Seite „Schlüssel“.
                        </p>
                      </div>
                    }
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
                <option value="key" [selected]="newKind() === 'key'">Digitaler Schlüssel</option>
              </select>
            </mat-form-field>
            <button mat-flat-button type="submit" class="mb-5" data-testid="create-save" [disabled]="busy()">Hinzufügen</button>
          </div>
          @if (newKind() === 'key') {
            <div data-testid="new-key-holder">
              @if (newHolder(); as h) {
                <p class="m-0 mb-2 text-sm">
                  Besitzer: <strong data-testid="new-holder-name">{{ h.name }}</strong>
                  <button mat-button type="button" data-action="clear-holder" (click)="newHolder.set(null)">Entfernen</button>
                </p>
              } @else {
                <app-key-person-picker label="Besitzer (freiwillig)" [includeMe]="true" (picked)="newHolder.set($event)" />
              }
            </div>
          }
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
  private readonly keyApi = inject(StoreKeyApi);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly data = signal<StoreRegisterList | null>(null);
  protected readonly storeId = signal('');
  protected readonly editing = signal<string | null>(null);
  protected readonly editName = signal('');
  protected readonly newName = signal('');
  protected readonly newKind = signal<StoreRegisterKind | 'key'>('register');
  protected readonly newHolder = signal<StoreKeyPersonHit | null>(null);
  protected readonly editingKey = signal<string | null>(null);
  protected readonly assigning = signal<string | null>(null);

  /** What was typed into the list of short codes and is not saved yet, by store. */
  protected readonly codeEdits = signal<ReadonlyMap<string, string>>(new Map());
  protected readonly codesMaintained = computed(() => this.data()?.stores.filter((s) => s.code).length ?? 0);
  protected readonly changedCodes = computed(() =>
    (this.data()?.stores ?? [])
      .map((s) => ({ storeId: s.id, before: s.code ?? '', code: (this.codeEdits().get(s.id) ?? s.code ?? '').trim().toUpperCase() }))
      .filter((c) => c.code !== c.before)
      .map(({ storeId, code }) => ({ storeId, code })),
  );

  protected readonly maxCodeLength = MAX_CODE_LENGTH;
  protected readonly maxLength = MAX_NAME_LENGTH;
  protected readonly kindName = kindName;
  /** The entries of the chosen store: key box first, then the registers by name. */
  protected readonly entries = computed(() =>
    (this.data()?.items ?? [])
      .filter((i) => i.storeId === this.storeId())
      .sort((a, b) => (a.kind === b.kind ? a.name.localeCompare(b.name, 'de', { numeric: true }) : a.kind === 'keybox' ? -1 : 1)),
  );
  /** The digital keys of the chosen store by name. */
  protected readonly keys = computed(() =>
    (this.data()?.keys ?? []).filter((k) => k.storeId === this.storeId()).sort((a, b) => a.name.localeCompare(b.name, 'de', { numeric: true })),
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
    this.editingKey.set(null);
    this.assigning.set(null);
    this.newHolder.set(null);
    this.newKind.set('register');
    this.action.clear();
  }

  protected setCode(storeId: string, event: Event): void {
    this.codeEdits.set(new Map(this.codeEdits()).set(storeId, (event.target as HTMLInputElement).value));
  }

  protected async saveCodes(): Promise<void> {
    const items = this.changedCodes();
    if (items.length === 0) {
      return;
    }
    await this.action.run(async () => {
      await this.api.saveCodes(items);
      this.data.set(await this.api.list());
      this.codeEdits.set(new Map());
    }, 'Die Kürzel sind gespeichert.');
  }

  protected setNewName(event: Event): void {
    this.newName.set((event.target as HTMLInputElement).value);
  }

  protected setEditName(event: Event): void {
    this.editName.set((event.target as HTMLInputElement).value);
  }

  protected setNewKind(event: Event): void {
    this.newKind.set((event.target as HTMLSelectElement).value as StoreRegisterKind | 'key');
  }

  protected async create(): Promise<void> {
    const problem = nameProblem(this.newName());
    if (problem) {
      this.action.error.set(problem);
      return;
    }
    const name = this.newName().trim();
    const chosen = this.newKind();
    const kind = chosen === 'keybox' && this.hasActiveKeybox() ? 'register' : chosen;
    await this.action.run(async () => {
      if (kind === 'key') {
        await this.keyApi.create(this.storeId(), name, this.newHolder()?.id);
      } else {
        await this.api.create(this.storeId(), name, kind);
      }
      this.newHolder.set(null);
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

  protected startKeyRename(key: StoreKey): void {
    this.action.clear();
    this.editName.set(key.name);
    this.editingKey.set(key.id);
  }

  protected async saveKeyRename(key: StoreKey): Promise<void> {
    const problem = nameProblem(this.editName());
    if (problem) {
      this.action.error.set(problem);
      return;
    }
    const name = this.editName().trim();
    if (name === key.name) {
      this.editingKey.set(null);
      return;
    }
    await this.action.run(async () => {
      await this.keyApi.update(key.id, { name });
      this.editingKey.set(null);
      this.data.set(await this.api.list());
    }, `„${key.name}“ heißt jetzt „${name}“.`);
  }

  protected async toggleKey(key: StoreKey): Promise<void> {
    const active = !key.active;
    await this.action.run(
      async () => {
        await this.keyApi.update(key.id, { active });
        this.assigning.set(null);
        this.data.set(await this.api.list());
      },
      active ? `„${key.name}“ ist wieder aktiv.` : `„${key.name}“ ist deaktiviert; eine wartende Übergabe wurde zurückgenommen.`,
    );
  }

  protected async assignKey(key: StoreKey, person: StoreKeyPersonHit): Promise<void> {
    await this.action.run(async () => {
      await this.keyApi.assign(key.id, person.id);
      this.assigning.set(null);
      this.data.set(await this.api.list());
    }, `${person.name} hat jetzt „${key.name}“.`);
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
