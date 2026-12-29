import { Component, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { SectionDraft, StoreCheckApi, Template, formatDate } from './store-check.api';

type ItemDraft = SectionDraft['items'][number];

/**
 * "Filialcheck-Prüfpunkte" under "Verwalten" (decision 70): sections and points of the checklist. Saving makes a new version that counts for checks started from then on;
 * a point that is reworded keeps its key, so the statistics stay comparable. The service checks everything again.
 */
@Component({
  selector: 'app-store-check-manage',
  imports: [...PAGE_UI],
  template: `
    <p class="m-0 mb-1 text-xs font-semibold uppercase tracking-widest text-on-surface-variant">Verwalten</p>
    <wghn-page-head title="Filialcheck-Prüfpunkte" />
    <p class="m-0 mb-4 text-on-surface-variant">
      Änderungen gelten für Filialchecks, die nach dem Speichern begonnen werden. Laufende Entwürfe und abgeschlossene Checks bleiben, wie sie sind.
    </p>
    <wghn-action-messages [state]="action" />

    @if (template(); as t) {
      <p class="m-0 mb-3 text-sm text-on-surface-variant" data-testid="version">
        @if (t.version === 0) {
          Ursprünglicher Stand, noch nicht geändert.
        } @else {
          Version {{ t.version }}, gespeichert am {{ date(t.changedAt) }}{{ t.changedBy ? ' von ' + t.changedBy : '' }}.
        }
      </p>

      @for (s of sections(); track $index; let si = $index) {
        <details class="mb-3 rounded-2xl border border-outline-variant bg-surface-container-lowest px-5 py-3" [open]="!s.key" data-testid="section">
          <summary class="cursor-pointer text-lg font-medium">{{ si + 1 }}. {{ s.title || 'Neuer Abschnitt' }} <span class="text-sm text-on-surface-variant">{{ s.items.length }} Punkte</span></summary>

          <div class="my-3 grid gap-3 md:grid-cols-2">
            <label class="block font-medium">
              Überschrift
              <input class="mt-1 w-full rounded-xl border border-outline-variant bg-surface px-3 py-2" maxlength="120" data-testid="title" [value]="s.title" (input)="patch(si, { title: value($event) })" />
            </label>
            <label class="block font-medium">
              Gilt für
              <select class="mt-1 w-full rounded-xl border border-outline-variant bg-surface px-3 py-2" data-testid="scope" (change)="patch(si, { scope: $any(value($event)) })">
                @for (o of scopes; track o.value) {
                  <option [value]="o.value" [selected]="s.scope === o.value">{{ o.label }}</option>
                }
              </select>
            </label>
            <label class="block font-medium md:col-span-2">
              Hinweis (freiwillig)
              <input class="mt-1 w-full rounded-xl border border-outline-variant bg-surface px-3 py-2" maxlength="300" [value]="s.hint ?? ''" (input)="patch(si, { hint: value($event) || null })" />
            </label>
          </div>

          @for (i of s.items; track $index; let ii = $index) {
            <div class="flex flex-wrap items-center gap-2 border-t border-outline-variant py-2" data-testid="item">
              <input class="min-w-64 flex-1 rounded-xl border border-outline-variant bg-surface px-3 py-2" maxlength="300" [attr.aria-label]="'Prüfpunkt ' + (ii + 1)" data-testid="item-text" [value]="i.text" (input)="patchItem(si, ii, { text: value($event) })" />
              <label class="text-sm"><input type="checkbox" [checked]="i.photo" (change)="patchItem(si, ii, { photo: $any($event.target).checked })" /> Foto</label>
              <button mat-icon-button type="button" aria-label="Punkt nach oben" [disabled]="ii === 0" (click)="moveItem(si, ii, -1)"><mat-icon>arrow_upward</mat-icon></button>
              <button mat-icon-button type="button" aria-label="Punkt nach unten" [disabled]="ii === s.items.length - 1" (click)="moveItem(si, ii, 1)"><mat-icon>arrow_downward</mat-icon></button>
              <button mat-icon-button type="button" aria-label="Punkt entfernen" data-action="remove-item" (click)="removeItem(si, ii)"><mat-icon>delete</mat-icon></button>
            </div>
          }

          <div class="mt-2 flex flex-wrap gap-2">
            <button mat-stroked-button type="button" data-action="add-item" (click)="addItem(si)">Prüfpunkt hinzufügen</button>
            <button mat-button type="button" [disabled]="si === 0" (click)="moveSection(si, -1)">Abschnitt nach oben</button>
            <button mat-button type="button" [disabled]="si === sections().length - 1" (click)="moveSection(si, 1)">Abschnitt nach unten</button>
            <button mat-button type="button" data-action="remove-section" (click)="removeSection(si)">Abschnitt entfernen</button>
          </div>
        </details>
      }

      <div class="flex flex-wrap items-center gap-2">
        <button mat-stroked-button type="button" data-action="add-section" (click)="addSection()">Abschnitt hinzufügen</button>
        <button mat-flat-button type="button" data-action="save" [disabled]="action.busy() || !dirty()" (click)="save()">Speichern</button>
        <button mat-button type="button" data-action="discard" [disabled]="action.busy() || !dirty()" (click)="load()">Änderungen verwerfen</button>
      </div>
    } @else if (!action.error()) {
      <wghn-loading />
    }
  `,
})
export class StoreCheckManagePage {
  private readonly api = inject(StoreCheckApi);

  protected readonly action = new ActionState();
  protected readonly template = signal<Template | null>(null);
  protected readonly sections = signal<SectionDraft[]>([]);
  protected readonly dirty = signal(false);
  protected readonly scopes = [
    { value: 'all', label: 'Alle Filialen' },
    { value: 'shop', label: 'Kiosk und kombinierte Filiale' },
    { value: 'vaping', label: 'Samurai Vaping' },
  ];

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    await this.action.run(async () => this.show(await this.api.template()));
  }

  protected async save(): Promise<void> {
    await this.action.run(
      async () => this.show(await this.api.saveTemplate(this.template()!.version, this.sections())),
      'Die Prüfpunkte sind gespeichert.',
    );
  }

  private show(template: Template): void {
    this.template.set(template);
    this.sections.set(
      template.sections.map((s) => ({ ...s, scope: s.scope.toLowerCase() as SectionDraft['scope'], items: s.items.map((i) => ({ ...i })) })),
    );
    this.dirty.set(false);
  }

  protected date(value: string | null): string {
    return formatDate(value);
  }

  protected value(event: Event): string {
    return (event.target as HTMLInputElement).value;
  }

  private update(change: (sections: SectionDraft[]) => SectionDraft[]): void {
    this.sections.update(change);
    this.dirty.set(true);
  }

  protected patch(index: number, patch: Partial<SectionDraft>): void {
    this.update((all) => all.map((s, i) => (i === index ? { ...s, ...patch } : s)));
  }

  private items(index: number, change: (items: ItemDraft[]) => ItemDraft[]): void {
    this.patch(index, { items: change(this.sections()[index].items) });
  }

  protected patchItem(section: number, item: number, patch: Partial<ItemDraft>): void {
    this.items(section, (all) => all.map((x, i) => (i === item ? { ...x, ...patch } : x)));
  }

  protected addItem(section: number): void {
    this.items(section, (all) => [...all, { key: null, text: '', photo: false }]);
  }

  protected removeItem(section: number, item: number): void {
    this.items(section, (all) => all.filter((_, i) => i !== item));
  }

  protected moveItem(section: number, item: number, by: number): void {
    this.items(section, (all) => moved(all, item, by));
  }

  protected addSection(): void {
    this.update((all) => [...all, { key: null, title: '', scope: 'all', hint: null, items: [{ key: null, text: '', photo: false }] }]);
  }

  protected removeSection(index: number): void {
    this.update((all) => all.filter((_, i) => i !== index));
  }

  protected moveSection(index: number, by: number): void {
    this.update((all) => moved(all, index, by));
  }
}

function moved<T>(list: T[], index: number, by: number): T[] {
  const copy = [...list];
  [copy[index], copy[index + by]] = [copy[index + by], copy[index]];
  return copy;
}
