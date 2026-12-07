import { Component, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { AdminModule, ClosingApi, EMBEDDED_SIGNATURE, ClosingModuleKind, EmbeddedType, ManageStore, SaveModule } from './closing.api';

interface Draft {
  id: string | null;
  name: string;
  kind: ClosingModuleKind;
  embeddedKey: string;
  items: { id: string | null; title: string; hint: string }[];
  storeIds: string[];
}

/** What is wrong with a module before the service says it (the same rules), or null. */
export function moduleProblem(draft: Pick<Draft, 'name' | 'kind' | 'embeddedKey' | 'items'>): string | null {
  if (!draft.name.trim()) {
    return 'Bitte einen Namen angeben.';
  }
  if (draft.kind === 'Embedded') {
    return draft.embeddedKey ? null : 'Bitte das eingebettete Formular wählen.';
  }
  if (draft.items.length === 0) {
    return 'Bitte mindestens einen Punkt angeben.';
  }
  return draft.items.some((i) => !i.title.trim()) ? 'Jeder Punkt braucht einen Titel.' : null;
}

/**
 * "Ladenschluss-Module" (Verwalten, Head Office): the modules of the closing wizard (checklists with points, or an embedded form such as the change money count), their order,
 * and for which stores each is shown. Every module shown for a store is mandatory there. Runs keep their own copy from the start, so changes never touch a closing under way.
 */
@Component({
  selector: 'app-closing-manage',
  imports: [...PAGE_UI],
  template: `
    <wghn-page-head title="Ladenschluss-Module" />
    <p class="m-0 mb-5 text-on-surface-variant">
      Die Schritte des Ladenschlusses in Modulen: Checklisten oder eingebettete Formulare. Du blendest ein Modul je Filiale ein oder aus; was eingeblendet ist, ist für die Filiale Pflicht.
    </p>

    <wghn-action-messages [state]="action" />

    @if (draft(); as d) {
      <form class="mb-8 max-w-3xl rounded-2xl border border-outline-variant bg-surface-container-low px-5 py-4" data-testid="editor" (submit)="$event.preventDefault(); save()">
        <h2 class="m-0 mb-3 text-lg font-medium">{{ d.id ? 'Modul bearbeiten' : 'Neues Modul' }}</h2>

        <mat-form-field class="w-full max-w-md">
          <mat-label>Name</mat-label>
          <input matInput maxlength="100" data-testid="name" [value]="d.name" (input)="setName($event)" />
        </mat-form-field>

        <mat-form-field class="w-full max-w-md">
          <mat-label>Art</mat-label>
          <select matNativeControl data-testid="kind" [value]="d.kind" (change)="setKind($event)">
            <option value="Checklist" [selected]="d.kind === 'Checklist'">Checkliste (Punkte zum Abhaken)</option>
            <option value="Embedded" [selected]="d.kind === 'Embedded'">Eingebettetes Formular</option>
          </select>
        </mat-form-field>

        @if (d.kind === 'Embedded') {
          <mat-form-field class="w-full max-w-md">
            <mat-label>Formular</mat-label>
            <select matNativeControl data-testid="embedded" [value]="d.embeddedKey" (change)="setEmbedded($event)">
              <option value="" disabled [selected]="!d.embeddedKey">Formular wählen</option>
              @for (t of types(); track t.key) {
                <option [value]="t.key" [selected]="t.key === d.embeddedKey">{{ t.label }}</option>
              }
            </select>
          </mat-form-field>
          @if (d.embeddedKey === signatureKey) {
            <p class="m-0 mb-3 text-sm text-on-surface-variant" data-testid="signature-hint">
              Die Person, die den Ladenschluss macht, unterschreibt mit Maus oder Finger. Dieser Schritt kommt <strong>immer zuletzt</strong>, egal wo er in der Liste steht, und erst, wenn alle anderen Schritte erledigt sind.
              Unter „Filialen“ stellst du ein, für welche Filialen er gilt.
            </p>
          }
        } @else {
          <div class="mb-3 flex flex-col gap-2" data-testid="points">
            @for (item of d.items; track $index; let i = $index) {
              <div class="flex flex-wrap items-start gap-2" data-testid="point">
                <mat-form-field class="min-w-[14rem] flex-1">
                  <mat-label>Punkt {{ i + 1 }}</mat-label>
                  <input matInput maxlength="200" data-field="title" [value]="item.title" (input)="setItem(i, 'title', $event)" />
                </mat-form-field>
                <mat-form-field class="min-w-[14rem] flex-1">
                  <mat-label>Hinweis (freiwillig)</mat-label>
                  <input matInput maxlength="500" data-field="hint" [value]="item.hint" (input)="setItem(i, 'hint', $event)" />
                </mat-form-field>
                <button mat-button type="button" data-action="remove-point" (click)="removeItem(i)">Entfernen</button>
              </div>
            }
            <div><button mat-stroked-button type="button" data-action="add-point" (click)="addItem()">Punkt hinzufügen</button></div>
          </div>
        }

        <fieldset class="mb-3 border-0 p-0">
          <legend class="mb-1 font-medium">Für diese Filialen eingeblendet (Pflicht)</legend>
          <div class="mb-2 flex gap-2">
            <button mat-button type="button" data-action="all-stores" (click)="selectAll()">Alle</button>
            <button mat-button type="button" data-action="no-stores" (click)="selectNone()">Keine</button>
          </div>
          <div class="grid gap-1 sm:grid-cols-2" data-testid="stores">
            @for (s of stores(); track s.id) {
              <label class="flex items-center gap-2">
                <input type="checkbox" [checked]="d.storeIds.includes(s.id)" [attr.data-store]="s.id" (change)="toggleStore(s.id, $event)" />
                {{ s.number }} {{ s.name }}
              </label>
            }
          </div>
        </fieldset>

        <div class="flex gap-2">
          <button mat-flat-button type="submit" data-action="save" [disabled]="busy()">Speichern</button>
          <button mat-button type="button" data-action="cancel" (click)="cancel()">Abbrechen</button>
        </div>
      </form>
    } @else {
      <div class="mb-4"><button mat-flat-button type="button" data-action="new" (click)="create()">Neues Modul</button></div>
    }

    @if (modules(); as list) {
      @if (list.length === 0) {
        <p class="m-0 text-on-surface-variant" data-testid="empty">Es gibt noch kein Modul.</p>
      } @else {
        <p class="m-0 mb-3 text-sm text-on-surface-variant" data-testid="order-hint">Die Nummer zeigt die Reihenfolge im Ladenschluss: Modul 1 wird als erster Schritt angezeigt.</p>
      }
      <div class="flex max-w-3xl flex-col gap-2.5" role="list">
        @for (m of list; track m.id; let i = $index) {
          <wghn-row-card data-testid="module">
            <div class="flex flex-wrap items-start justify-between gap-3">
              <div class="flex min-w-0 items-start gap-3">
                <span class="flex size-8 shrink-0 items-center justify-center rounded-full bg-primary text-sm font-semibold text-on-primary" data-testid="module-number" [attr.title]="i === 0 ? 'Wird als erster Schritt angezeigt' : 'Schritt ' + (i + 1)">{{ i + 1 }}</span>
                <div class="min-w-0">
                <strong>{{ m.name }}</strong>
                <small class="block text-on-surface-variant">
                  {{ m.kind === 'Embedded' ? 'Formular: ' + m.embeddedLabel : m.items.length + (m.items.length === 1 ? ' Punkt' : ' Punkte') }}{{ m.embeddedKey === signatureKey ? ' · kommt immer zuletzt' : '' }} ·
                  {{ m.storeIds.length }} {{ m.storeIds.length === 1 ? 'Filiale' : 'Filialen' }}
                </small>
                </div>
              </div>
              <div class="flex flex-wrap items-center gap-1">
                <button mat-button type="button" data-action="up" [disabled]="busy() || i === 0 || m.embeddedKey === signatureKey" (click)="move(i, -1)">Hoch</button>
                <button mat-button type="button" data-action="down" [disabled]="busy() || i === list.length - 1 || m.embeddedKey === signatureKey" (click)="move(i, 1)">Runter</button>
                <button mat-stroked-button type="button" data-action="edit" (click)="edit(m)">Bearbeiten</button>
                <button mat-button type="button" data-action="ask-delete" (click)="asking.set(m.id)">Löschen</button>
              </div>
            </div>
            @if (asking() === m.id) {
              <wghn-confirm-bar [busy]="busy()" (confirmed)="remove(m.id)" (cancelled)="asking.set(null)">
                Das Modul wird gelöscht und verschwindet in allen Filialen. Wirklich löschen?
              </wghn-confirm-bar>
            }
          </wghn-row-card>
        }
      </div>
    } @else {
      <wghn-loading />
    }
  `,
})
export class ClosingManagePage {
  private readonly api = inject(ClosingApi);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly modules = signal<AdminModule[] | null>(null);
  protected readonly types = signal<EmbeddedType[]>([]);
  protected readonly signatureKey = EMBEDDED_SIGNATURE;
  protected readonly stores = signal<ManageStore[]>([]);
  protected readonly draft = signal<Draft | null>(null);
  protected readonly asking = signal<string | null>(null);

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    await this.action.run(async () => {
      const [modules, types, stores] = await Promise.all([this.api.modules(), this.api.embeddedTypes(), this.api.manageStores()]);
      this.modules.set(modules);
      this.types.set(types);
      this.stores.set(stores);
    });
  }

  protected create(): void {
    this.action.clear();
    this.draft.set({ id: null, name: '', kind: 'Checklist', embeddedKey: '', items: [{ id: null, title: '', hint: '' }], storeIds: [] });
  }

  protected edit(m: AdminModule): void {
    this.action.clear();
    this.draft.set({
      id: m.id,
      name: m.name,
      kind: m.kind,
      embeddedKey: m.embeddedKey ?? '',
      items: m.items.map((i) => ({ id: i.id, title: i.title, hint: i.hint ?? '' })),
      storeIds: [...m.storeIds],
    });
  }

  protected cancel(): void {
    this.draft.set(null);
  }

  private patch(change: Partial<Draft>): void {
    this.draft.update((d) => (d ? { ...d, ...change } : d));
  }

  protected setName(event: Event): void {
    this.patch({ name: (event.target as HTMLInputElement).value });
  }

  protected setKind(event: Event): void {
    this.patch({ kind: (event.target as HTMLSelectElement).value === 'Embedded' ? 'Embedded' : 'Checklist' });
  }

  protected setEmbedded(event: Event): void {
    this.patch({ embeddedKey: (event.target as HTMLSelectElement).value });
  }

  protected addItem(): void {
    this.patch({ items: [...(this.draft()?.items ?? []), { id: null, title: '', hint: '' }] });
  }

  protected removeItem(index: number): void {
    this.patch({ items: (this.draft()?.items ?? []).filter((_, i) => i !== index) });
  }

  protected setItem(index: number, field: 'title' | 'hint', event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.patch({ items: (this.draft()?.items ?? []).map((item, i) => (i === index ? { ...item, [field]: value } : item)) });
  }

  protected toggleStore(id: string, event: Event): void {
    const on = (event.target as HTMLInputElement).checked;
    const current = this.draft()?.storeIds ?? [];
    this.patch({ storeIds: on ? [...new Set([...current, id])] : current.filter((s) => s !== id) });
  }

  protected selectAll(): void {
    this.patch({ storeIds: this.stores().map((s) => s.id) });
  }

  protected selectNone(): void {
    this.patch({ storeIds: [] });
  }

  protected async save(): Promise<void> {
    const d = this.draft();
    if (!d) {
      return;
    }
    const problem = moduleProblem(d);
    if (problem) {
      this.action.error.set(problem);
      return;
    }
    const body: SaveModule = {
      name: d.name.trim(),
      kind: d.kind,
      embeddedKey: d.kind === 'Embedded' ? d.embeddedKey : null,
      items: d.kind === 'Checklist' ? d.items.map((i) => ({ id: i.id, title: i.title.trim(), hint: i.hint.trim() || null })) : [],
    };
    const done = await this.action.run(async () => {
      const saved = d.id ? await this.api.updateModule(d.id, body) : await this.api.createModule(body);
      await this.api.setStores(saved.id, d.storeIds);
      this.modules.set(await this.api.modules());
      this.draft.set(null);
    }, 'Das Modul ist gespeichert.');
    if (!done) {
      this.modules.set(await this.api.modules().catch(() => this.modules()));
    }
  }

  protected async remove(id: string): Promise<void> {
    const done = await this.action.run(async () => {
      await this.api.deleteModule(id);
      this.modules.set(await this.api.modules());
      this.asking.set(null);
    }, 'Das Modul ist gelöscht.');
    if (done && this.draft()?.id === id) {
      this.draft.set(null);
    }
  }

  protected async move(index: number, by: -1 | 1): Promise<void> {
    const ids = (this.modules() ?? []).map((m) => m.id);
    const target = index + by;
    if (target < 0 || target >= ids.length) {
      return;
    }
    [ids[index], ids[target]] = [ids[target], ids[index]];
    await this.action.run(async () => this.modules.set(await this.api.setOrder(ids)));
  }
}
