import { Component, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { StoreFolderAdmin, StoreFolderApi, StoreFolderList } from './store-folder.api';

/**
 * "Filialordner": the links to the OneDrive/SharePoint folders of the stores that the person may see (the own main store; leaders and special roles all). The link
 * opens the folder in a new tab; who may only look and who may edit is decided by the share setting in OneDrive. Those who maintain the links get a list of
 * the stores in their reach to enter, change or remove the link.
 */
@Component({
  selector: 'app-store-folders',
  imports: [...PAGE_UI],
  template: `
    <p class="m-0 mb-1 text-xs font-semibold uppercase tracking-widest text-on-surface-variant">Finden</p>
    <wghn-page-head title="Filialordner" />
    <p class="m-0 mb-5 text-on-surface-variant">Die Ordner der Filialen in OneDrive. Sie öffnen sich in einem neuen Tab.</p>
    <wghn-action-messages [state]="action" />

    @if (data(); as d) {
      @if (d.items.length === 0) {
        <p class="m-0 text-on-surface-variant" data-testid="empty">Für deine Filiale ist noch kein Ordner hinterlegt.</p>
      }
      <div class="grid grid-cols-[repeat(auto-fill,minmax(260px,1fr))] gap-3.5" role="list">
        @for (f of d.items; track f.storeId) {
          <wghn-row-card data-testid="folder">
            <div class="flex items-center justify-between gap-3">
              <div>
                <strong>{{ f.number }} {{ f.name }}</strong>
                @if (f.isOwn) {
                  <small class="block text-on-surface-variant" data-testid="own">Meine Filiale</small>
                }
              </div>
              <a mat-flat-button [href]="f.url" target="_blank" rel="noopener noreferrer" data-action="open">Ordner öffnen</a>
            </div>
          </wghn-row-card>
        }
      </div>

      @if (d.canManage) {
        <section class="mt-8 rounded-2xl border border-outline-variant bg-surface-container-low px-5 py-4" aria-labelledby="manage-title" data-testid="manage">
          <h2 id="manage-title" class="m-0 mb-1 text-lg font-medium">Links pflegen</h2>
          <p class="m-0 mb-3 text-sm text-on-surface-variant">
            Den Freigabelink des Ordners einfügen (OneDrive: Teilen, „Kann anzeigen“, Link kopieren). Wer den Ordner bearbeiten darf, bestimmt die Freigabe dort, nicht das Portal.
          </p>
          @for (s of stores(); track s.storeId) {
            <form class="mb-2 flex flex-wrap items-center gap-2" data-testid="manage-row" (submit)="$event.preventDefault(); save(s)">
              <span class="w-56 font-medium">{{ s.number }} {{ s.name }}</span>
              <input class="min-w-64 flex-1 rounded-xl border border-outline-variant bg-surface px-3 py-2" type="url" placeholder="https://…" [attr.aria-label]="'Link für ' + s.name" data-testid="url" [value]="draft()[s.storeId] ?? s.url ?? ''" (input)="setDraft(s.storeId, $event)" />
              <button mat-flat-button type="submit" data-action="save" [disabled]="busy()">Speichern</button>
              @if (s.url) {
                <button mat-stroked-button type="button" data-action="remove" [disabled]="busy()" (click)="remove(s)">Entfernen</button>
              }
            </form>
          }
        </section>
      }
    } @else {
      <wghn-loading />
    }
  `,
})
export class StoreFoldersPage {
  private readonly api = inject(StoreFolderApi);

  protected readonly data = signal<StoreFolderList | null>(null);
  protected readonly stores = signal<StoreFolderAdmin[]>([]);
  protected readonly draft = signal<Record<string, string>>({});
  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;

  constructor() {
    void this.action.run(() => this.reload());
  }

  protected setDraft(storeId: string, event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.draft.update((d) => ({ ...d, [storeId]: value }));
  }

  protected async save(store: StoreFolderAdmin): Promise<void> {
    const url = this.draft()[store.storeId] ?? store.url ?? '';
    if (!url.trim()) {
      this.action.error.set('Bitte den Freigabelink des Ordners eintragen.');
      return;
    }
    await this.action.run(async () => {
      await this.api.save(store.storeId, url);
      await this.reload();
    }, `Der Link für ${store.name} ist gespeichert.`);
  }

  protected async remove(store: StoreFolderAdmin): Promise<void> {
    await this.action.run(async () => {
      await this.api.remove(store.storeId);
      await this.reload();
    }, `Der Link für ${store.name} ist entfernt.`);
  }

  private async reload(): Promise<void> {
    const list = await this.api.list();
    this.data.set(list);
    this.stores.set(list.canManage ? await this.api.admin() : []);
    this.draft.set({});
  }
}
