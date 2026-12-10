import { DatePipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { AuthService } from '../../core/auth/auth.service';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { KeyPersonPicker } from '../store-registers/person-picker';
import { KeyHandoverAnimation } from './key-handover-animation';
import { StoreKey, StoreKeyApi, StoreKeyIncoming, StoreKeyMine, StoreKeyPersonHit, StoreKeyTransfer, transferText } from '../store-registers/store-key.api';

/**
 * "Schlüssel" (Mein Bereich, decision 67): the digital counterpart of the physical keys of a store. Whoever holds a key hands it over here together with the
 * physical key; the person who gets it has to confirm, only then the key changes hands (until then the holder stays responsible). Who holds which key of a
 * store is shown to those with the privilege `storekey:read`, with the history. The screen only guides, the service checks every request.
 */
@Component({
  selector: 'app-store-keys',
  imports: [...PAGE_UI, KeyPersonPicker, KeyHandoverAnimation, DatePipe],
  template: `
    <p class="m-0 mb-1 text-xs font-semibold uppercase tracking-widest text-on-surface-variant">Mein Bereich</p>
    <wghn-page-head title="Schlüssel" />
    <p class="m-0 mb-5 text-on-surface-variant">
      Der digitale Schlüssel zeigt, wer den echten Schlüssel zur Filiale gerade hat. Wer einen Schlüssel weitergibt, übergibt hier auch den digitalen; die Person, die ihn bekommt,
      bestätigt den Erhalt. So ist immer klar, wer gefragt werden muss.
    </p>

    <wghn-action-messages [state]="action" />

    @if (handoverAnimation()) {
      <app-key-handover-animation (closed)="handoverAnimation.set(false)" />
    }

    @if (mine(); as m) {
      @if (m.incoming.length > 0) {
        <section class="mb-6 rounded-2xl border border-outline-variant bg-attention px-5 py-4" aria-labelledby="incoming-title">
          <h2 id="incoming-title" class="m-0 mb-3 text-xl font-semibold">Zu bestätigen</h2>
          <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="incoming">
            @for (i of m.incoming; track i.transferId) {
              <li class="flex flex-wrap items-center justify-between gap-3 rounded-xl bg-surface px-4 py-2" data-testid="incoming-item">
                <span>
                  <strong data-testid="incoming-key">{{ i.keyName }}</strong> ({{ i.storeNumber }} {{ i.storeName }}) wird dir von
                  <strong>{{ i.fromName ?? 'einer gelöschten Person' }}</strong> übergeben.
                </span>
                <span class="flex flex-wrap gap-2">
                  <button mat-flat-button type="button" data-action="accept" [disabled]="busy()" (click)="accept(i)">Schlüssel erhalten</button>
                  <button mat-stroked-button type="button" data-action="decline" [disabled]="busy()" (click)="decline(i)">Ablehnen</button>
                </span>
              </li>
            }
          </ul>
          <p class="m-0 mt-2 text-sm">Bitte nur bestätigen, wenn du den echten Schlüssel wirklich in der Hand hast.</p>
        </section>
      }

      @if (canHandOver()) {
        <section class="mb-6 rounded-2xl border border-outline-variant bg-surface-container-lowest px-5 py-5" aria-labelledby="mine-title">
          <h2 id="mine-title" class="m-0 mb-3 text-xl font-semibold">Meine Schlüssel</h2>
          @if (m.held.length === 0) {
            <p class="m-0 text-on-surface-variant" data-testid="none-held">Du hast keinen digitalen Schlüssel.</p>
          } @else {
            <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="held">
              @for (k of m.held; track k.id) {
                <li class="flex flex-col gap-2 rounded-xl border border-outline-variant px-4 py-3" data-testid="held-item">
                  <div class="flex flex-wrap items-center justify-between gap-3">
                    <span>
                      <strong data-testid="held-name">{{ k.name }}</strong> <small class="text-on-surface-variant">{{ k.storeNumber }} {{ k.storeName }}</small>
                      @if (k.holderSince) {
                        <small class="ml-2 text-on-surface-variant">seit {{ k.holderSince | date: 'dd.MM.yyyy' }}</small>
                      }
                    </span>
                    @if (k.pending; as p) {
                      <span class="flex flex-wrap items-center gap-2">
                        <span class="rounded-full bg-attention px-3 py-0.5 text-sm" data-testid="held-pending">Übergabe an {{ p.toName ?? 'eine gelöschte Person' }} wartet auf Bestätigung</span>
                        <button mat-stroked-button type="button" data-action="cancel" [disabled]="busy()" (click)="cancel(k, p.id)">Zurücknehmen</button>
                      </span>
                    } @else {
                      <button mat-stroked-button type="button" data-action="hand-over" [disabled]="busy()" (click)="startHandOver(k)">Übergeben</button>
                    }
                  </div>

                  @if (handingOver() === k.id) {
                    <div data-testid="hand-over-box">
                      @if (recipient(); as r) {
                        <wghn-confirm-bar variant="box" confirmLabel="Übergeben" confirmAction="confirm-hand-over" cancelLabel="Abbrechen" cancelAction="cancel-hand-over" [busy]="busy()" (confirmed)="handOver(k, r)" (cancelled)="stopHandOver()">
                          „{{ k.name }}“ an <strong data-testid="recipient-name">{{ r.name }}</strong> übergeben? Gib auch den echten Schlüssel weiter. Bis {{ r.name }} den Erhalt bestätigt, bleibst du verantwortlich.
                        </wghn-confirm-bar>
                      } @else {
                        <app-key-person-picker label="An wen übergibst du den Schlüssel?" (picked)="recipient.set($event)" />
                        <button mat-button type="button" data-action="cancel-hand-over" (click)="stopHandOver()">Abbrechen</button>
                      }
                    </div>
                  }
                </li>
              }
            </ul>
          }
        </section>
      }
    } @else if (canHandOver() && !action.error()) {
      <wghn-loading />
    }

    @if (canHandOver() && !canRead()) {
      <section class="mb-6 rounded-2xl border border-outline-variant bg-surface-container-lowest px-5 py-5" aria-labelledby="own-store-title">
        <h2 id="own-store-title" class="m-0 mb-3 text-xl font-semibold">Schlüssel meiner Filiale</h2>
        @if (ownStore(); as keys) {
          @if (keys.length === 0) {
            <p class="m-0 text-on-surface-variant" data-testid="own-none">Für deine Filiale sind keine digitalen Schlüssel gepflegt.</p>
          } @else {
            <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="own-store">
              @for (k of keys; track k.id) {
                <li class="rounded-xl border border-outline-variant px-4 py-2" data-testid="own-item">
                  <strong>{{ k.name }}</strong> <small class="text-on-surface-variant">{{ k.storeNumber }} {{ k.storeName }}</small>
                  <p class="m-0 text-sm" data-testid="own-holder">
                    @if (k.holder; as h) {
                      Hat <strong>{{ h.name }}</strong>@if (k.holderSince) { seit {{ k.holderSince | date: 'dd.MM.yyyy' }} }
                    } @else {
                      <span class="text-on-surface-variant">Niemand hat diesen Schlüssel eingetragen.</span>
                    }
                  </p>
                </li>
              }
            </ul>
          }
        } @else if (!action.error()) {
          <wghn-loading />
        }
      </section>
    }

    @if (canRead()) {
      <section class="mb-6 rounded-2xl border border-outline-variant bg-surface-container-lowest px-5 py-5" aria-labelledby="all-title">
        <h2 id="all-title" class="m-0 mb-3 text-xl font-semibold">Alle Schlüssel</h2>
        @if (all(); as keys) {
          @if (stores().length > 1) {
            <mat-form-field class="mb-3 w-full max-w-md">
              <mat-label>Filiale</mat-label>
              <select matNativeControl data-testid="store-filter" [value]="storeFilter()" (change)="chooseStore($event)">
                <option value="" [selected]="!storeFilter()">Alle Filialen</option>
                @for (s of stores(); track s.id) {
                  <option [value]="s.id" [selected]="s.id === storeFilter()">{{ s.number }} {{ s.name }}</option>
                }
              </select>
            </mat-form-field>
          }
          @if (shown().length === 0) {
            <p class="m-0 text-on-surface-variant" data-testid="no-keys">Keine Schlüssel gepflegt.</p>
          } @else {
            <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="all">
              @for (k of shown(); track k.id) {
                <li class="flex flex-col gap-2 rounded-xl border border-outline-variant px-4 py-2" data-testid="all-item" [attr.data-active]="k.active">
                  <div class="flex flex-wrap items-center justify-between gap-3">
                    <span>
                      <strong data-testid="all-name">{{ k.name }}</strong> <small class="text-on-surface-variant">{{ k.storeNumber }} {{ k.storeName }}</small>
                      @if (!k.active) {
                        <small class="ml-2 text-on-surface-variant">deaktiviert</small>
                      }
                    </span>
                    <button mat-stroked-button type="button" data-action="history" (click)="toggleHistory(k)">{{ historyOf() === k.id ? 'Verlauf ausblenden' : 'Verlauf' }}</button>
                  </div>
                  <p class="m-0 text-sm" data-testid="all-holder">
                    @if (k.holder; as h) {
                      Hat <strong>{{ h.name }}</strong>
                      @if (k.holderSince) {
                        seit {{ k.holderSince | date: 'dd.MM.yyyy' }}
                      }
                      @if (h.left) {
                        <span class="ml-2 rounded-full bg-attention px-2 py-0.5" data-testid="all-left">ausgeschieden: Schlüssel zurückholen</span>
                      }
                    } @else {
                      <span class="text-on-surface-variant">Niemand hat diesen Schlüssel eingetragen.</span>
                    }
                    @if (k.pending; as p) {
                      <span class="ml-2 text-on-surface-variant" data-testid="all-pending">Übergabe an {{ p.toName ?? 'eine gelöschte Person' }} wartet auf Bestätigung.</span>
                    }
                  </p>
                  @if (historyOf() === k.id) {
                    <ul class="m-0 list-none border-t border-outline-variant p-0 pt-2 text-sm" data-testid="history">
                      @for (t of history(); track t.id) {
                        <li class="py-0.5"><span class="text-on-surface-variant">{{ t.requestedAt | date: 'dd.MM.yyyy HH:mm' }}</span> {{ text(t) }}</li>
                      } @empty {
                        <li class="text-on-surface-variant">Noch keine Einträge.</li>
                      }
                    </ul>
                  }
                </li>
              }
            </ul>
          }
        } @else if (!action.error()) {
          <wghn-loading />
        }
      </section>
    }
  `,
})
export class StoreKeysPage {
  private readonly api = inject(StoreKeyApi);
  private readonly auth = inject(AuthService);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly canHandOver = computed(() => this.auth.privileges().has('storekey:handover-own'));
  protected readonly canRead = computed(() => this.auth.privileges().has('storekey:read'));

  protected readonly mine = signal<StoreKeyMine | null>(null);
  protected readonly all = signal<StoreKey[] | null>(null);
  protected readonly ownStore = signal<StoreKey[] | null>(null);
  protected readonly handingOver = signal<string | null>(null);
  /** The pop-up animation after a handover was started. */
  protected readonly handoverAnimation = signal(false);
  protected readonly recipient = signal<StoreKeyPersonHit | null>(null);
  protected readonly storeFilter = signal('');
  protected readonly historyOf = signal<string | null>(null);
  protected readonly history = signal<StoreKeyTransfer[]>([]);
  protected readonly text = transferText;

  /** The stores the readable keys belong to, by number. */
  protected readonly stores = computed(() => {
    const seen = new Map<string, { id: string; number: string; name: string }>();
    for (const k of this.all() ?? []) {
      seen.set(k.storeId, { id: k.storeId, number: k.storeNumber, name: k.storeName });
    }
    return [...seen.values()].sort((a, b) => a.number.localeCompare(b.number));
  });
  protected readonly shown = computed(() => (this.all() ?? []).filter((k) => !this.storeFilter() || k.storeId === this.storeFilter()));

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    await this.action.run(async () => {
      if (this.canHandOver()) {
        this.mine.set(await this.api.mine());
      }
      if (this.canRead()) {
        this.all.set(await this.api.list());
      } else if (this.canHandOver()) {
        this.ownStore.set(await this.api.ownStore());
      }
    });
  }

  private async reload(): Promise<void> {
    if (this.canHandOver()) {
      this.mine.set(await this.api.mine());
    }
    if (!this.canRead() && this.canHandOver()) {
      this.ownStore.set(await this.api.ownStore());
    }
    if (this.canRead()) {
      this.all.set(await this.api.list());
      if (this.historyOf()) {
        this.history.set(await this.api.history(this.historyOf()!));
      }
    }
  }

  protected startHandOver(key: StoreKey): void {
    this.action.clear();
    this.recipient.set(null);
    this.handingOver.set(key.id);
  }

  protected stopHandOver(): void {
    this.handingOver.set(null);
    this.recipient.set(null);
  }

  protected async handOver(key: StoreKey, to: StoreKeyPersonHit): Promise<void> {
    const done = await this.action.run(async () => {
      await this.api.handOver(key.id, to.id);
      await this.reload();
    }, `Die Übergabe von „${key.name}“ an ${to.name} ist angestoßen. Sie wirkt, sobald ${to.name} den Erhalt bestätigt.`);
    if (done) {
      this.stopHandOver();
      this.handoverAnimation.set(true);
    }
  }

  protected async cancel(key: StoreKey, transferId: string): Promise<void> {
    await this.action.run(async () => {
      await this.api.cancel(transferId);
      await this.reload();
    }, `Die Übergabe von „${key.name}“ ist zurückgenommen, der Schlüssel bleibt bei dir.`);
  }

  protected async accept(item: StoreKeyIncoming): Promise<void> {
    await this.action.run(async () => {
      await this.api.accept(item.transferId);
      await this.reload();
    }, `Du hast „${item.keyName}“ erhalten. Ab jetzt bist du dafür verantwortlich.`);
  }

  protected async decline(item: StoreKeyIncoming): Promise<void> {
    await this.action.run(async () => {
      await this.api.decline(item.transferId);
      await this.reload();
    }, `Du hast die Übergabe von „${item.keyName}“ abgelehnt. Der Schlüssel bleibt bei ${item.fromName ?? 'der bisherigen Person'}.`);
  }

  protected chooseStore(event: Event): void {
    this.storeFilter.set((event.target as HTMLSelectElement).value);
    this.historyOf.set(null);
  }

  protected async toggleHistory(key: StoreKey): Promise<void> {
    if (this.historyOf() === key.id) {
      this.historyOf.set(null);
      return;
    }
    await this.action.run(async () => {
      this.history.set(await this.api.history(key.id));
      this.historyOf.set(key.id);
    });
  }
}
