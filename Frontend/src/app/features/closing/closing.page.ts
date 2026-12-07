import { Component, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { NO_REGISTERS_HINT, formatDay } from '../change-counts/change-count.api';
import { ChangeCountValues, ClosingChangeCountForm } from './closing-change-count.form';
import { LotteryStockForm } from '../lottery-stocks/lottery-stock.form';
import { WghnSignaturePad } from '../../shared/wghn/wghn-signature-pad';
import { MoneyCountForm } from '../money-counts/money-count.form';
import { ClosingApi, ClosingRegister, ClosingRun, ClosingStores, EMBEDDED_CHANGE_COUNT, EMBEDDED_LOTTERY_STOCK, EMBEDDED_MONEY_COUNT, EMBEDDED_SIGNATURE, firstOpenStep, openModules, progressText } from './closing.api';

/**
 * "Ladenschluss" (Erledigen): the wizard through the modules of a store. Every module that is shown is mandatory; the person goes step by step (a step is done when
 * its points are ticked or its form is filled in), the last step lists what is still open and completes the closing. The modules are the ones the Head Office set for the
 * store; the run keeps its own copy from the start. For now every signed-in person may carry out the closing of any open store (the own main store is preselected). The service
 * decides and checks everything; the page only guides.
 */
@Component({
  selector: 'app-closing',
  imports: [...PAGE_UI, ClosingChangeCountForm, LotteryStockForm, MoneyCountForm, WghnSignaturePad],
  template: `
    <p class="m-0 mb-1 text-xs font-semibold uppercase tracking-widest text-on-surface-variant">Erledigen</p>
    <wghn-page-head title="Ladenschluss" />
    <p class="m-0 mb-5 text-on-surface-variant">Schritt für Schritt durch den Ladenschluss deiner Filiale. Alle eingeblendeten Schritte sind Pflicht.</p>

    <wghn-action-messages [state]="action" />

    @if (run(); as r) {
      <section class="max-w-3xl" data-testid="wizard">
        <div class="mb-4 flex flex-wrap items-center justify-between gap-2">
          <div>
            <strong data-testid="store-title">{{ r.storeNumber }} {{ r.storeName }}</strong>
            <small class="block text-on-surface-variant" data-testid="progress">{{ progress() }} · {{ formatDay(r.day) }}</small>
          </div>
          <button mat-button type="button" data-action="leave" (click)="leave()">Andere Filiale</button>
        </div>

        <ol class="m-0 mb-5 flex list-none flex-wrap gap-2 p-0" data-testid="steps">
          @for (m of r.modules; track m.id; let i = $index) {
            <li>
              <button
                type="button"
                class="rounded-full px-3 py-1 text-sm"
                [class.bg-primary-container]="m.done"
                [class.bg-attention]="!m.done"
                [class.font-semibold]="step() === i"
                [attr.data-done]="m.done"
                [attr.aria-current]="step() === i ? 'step' : null"
                (click)="step.set(i)"
              >
                {{ m.done ? '✓' : i + 1 }} {{ m.name }}
              </button>
            </li>
          }
          <li>
            <button type="button" class="rounded-full bg-surface-container px-3 py-1 text-sm" [class.font-semibold]="isSummary()" data-testid="step-summary" (click)="step.set(r.modules.length)">
              Abschluss
            </button>
          </li>
        </ol>

        @if (currentModule(); as m) {
          <div class="rounded-2xl border border-outline-variant bg-surface-container-low px-5 py-4" data-testid="module" [attr.data-module]="m.name">
            <h2 class="m-0 mb-3 text-lg font-medium">{{ m.name }}</h2>

            @if (m.kind === 'Checklist') {
              <ul class="m-0 flex list-none flex-col gap-2 p-0">
                @for (item of m.items; track item.id) {
                  <li>
                    <label class="flex items-start gap-3">
                      <input
                        type="checkbox"
                        class="mt-1 h-5 w-5"
                        data-testid="item"
                        [checked]="item.checked"
                        [disabled]="busy() || r.completed"
                        (change)="tick(item.id, $event)"
                      />
                      <span>
                        {{ item.title }}
                        @if (item.hint) {
                          <small class="block text-on-surface-variant">{{ item.hint }}</small>
                        }
                      </span>
                    </label>
                  </li>
                }
              </ul>
            } @else if (m.embeddedKey === changeCountKey) {
              @if (m.registers.length === 0) {
                <p class="m-0 rounded-xl bg-attention px-3 py-2 text-sm" role="status" data-testid="no-registers">{{ noRegistersHint }}</p>
              }
              @for (reg of m.registers; track reg.id) {
                <section class="mb-4 rounded-xl border border-outline-variant bg-surface px-4 py-3" data-testid="register-block" [attr.data-register]="reg.id" [attr.aria-labelledby]="'reg-' + m.id + '-' + reg.id">
                  <div class="mb-2 flex flex-wrap items-center justify-between gap-2">
                    <h3 class="m-0 text-base font-medium" [id]="'reg-' + m.id + '-' + reg.id">{{ reg.name }}</h3>
                    <span class="rounded-full px-3 py-1 text-sm" [class.bg-primary-container]="reg.counted" [class.bg-attention]="!reg.counted" data-testid="register-state" [attr.data-counted]="reg.counted">{{ reg.counted ? 'gezählt' : 'offen' }}</span>
                  </div>
                  @if (reg.counted && !isCorrecting(m.id, reg.id)) {
                    <p class="m-0 mb-3" data-testid="count-done">Das Wechselgeld dieser Kasse ist heute gezählt.</p>
                    @if (!r.completed) {
                      <button mat-stroked-button type="button" data-action="correct" (click)="startCorrecting(m.id, reg.id)">Neu zählen (Korrektur)</button>
                    }
                  } @else if (!r.completed) {
                    <app-closing-change-count [counted]="reg.counted" [busy]="busy()" (submitted)="submitCount(reg, $event)" />
                  }
                </section>
              }
            } @else if (m.embeddedKey === lotteryStockKey) {
              @if (m.done && !correcting()) {
                <p class="m-0 mb-3" data-testid="lottery-done">Der Losbestand ist heute erfasst.</p>
                @if (!r.completed) {
                  <button mat-stroked-button type="button" data-action="correct" (click)="correcting.set(true)">Neu erfassen (Korrektur)</button>
                }
              } @else if (!r.completed) {
                <app-lottery-stock-form [counted]="m.done" [busy]="busy()" (submitted)="submitLottery($event)" />
              }
            } @else if (m.embeddedKey === moneyCountKey) {
              @if (m.registers.length === 0) {
                <p class="m-0 rounded-xl bg-attention px-3 py-2 text-sm" role="status" data-testid="no-registers">{{ noRegistersHint }}</p>
              }
              @for (reg of m.registers; track reg.id) {
                <section class="mb-4 rounded-xl border border-outline-variant bg-surface px-4 py-3" data-testid="register-block" [attr.data-register]="reg.id" [attr.aria-labelledby]="'reg-' + m.id + '-' + reg.id">
                  <div class="mb-2 flex flex-wrap items-center justify-between gap-2">
                    <h3 class="m-0 text-base font-medium" [id]="'reg-' + m.id + '-' + reg.id">{{ reg.name }}</h3>
                    <span class="rounded-full px-3 py-1 text-sm" [class.bg-primary-container]="reg.counted" [class.bg-attention]="!reg.counted" data-testid="register-state" [attr.data-counted]="reg.counted">{{ reg.counted ? 'gezählt' : 'offen' }}</span>
                  </div>
                  @if (reg.counted && !isCorrecting(m.id, reg.id)) {
                    <p class="m-0 mb-3" data-testid="money-done">Das Geld dieser Kasse ist heute gezählt.</p>
                    @if (!r.completed) {
                      <button mat-stroked-button type="button" data-action="correct" (click)="startCorrecting(m.id, reg.id)">Neu zählen (Korrektur)</button>
                    }
                  } @else if (!r.completed) {
                    <app-money-count-form [counted]="reg.counted" [busy]="busy()" (submitted)="submitMoney(reg, $event)" />
                  }
                </section>
              }
            } @else if (m.embeddedKey === signatureKey) {
              @if (m.done && !correcting()) {
                <p class="m-0 mb-3" data-testid="signature-done">Der Ladenschluss ist unterschrieben.</p>
                @if (!r.completed) {
                  <button mat-stroked-button type="button" data-action="correct" (click)="correcting.set(true)">Neu unterschreiben</button>
                }
              } @else if (!r.completed) {
                @if (!othersDone()) {
                  <p class="m-0 text-on-surface-variant" data-testid="sign-wait">Die Unterschrift kommt zuletzt. Bitte zuerst alle anderen Schritte erledigen.</p>
                } @else {
                  <p class="m-0 mb-3">Mit meiner Unterschrift bestätige ich, dass die Schritte des Ladenschlusses erledigt sind.</p>
                  <wghn-signature-pad [disabled]="busy()" (signed)="signature.set($event)" />
                  <button mat-flat-button type="button" class="mt-3" data-action="sign" [disabled]="busy() || !signature()" (click)="sign()">Unterschreiben</button>
                }
              }
            } @else {
              <p class="m-0 text-on-surface-variant" data-testid="unknown-form">Dieses Formular kennt diese Version des Portals nicht.</p>
            }
          </div>

          <div class="mt-4 flex flex-wrap justify-between gap-2">
            <button mat-stroked-button type="button" data-action="back" [disabled]="step() === 0" (click)="step.set(step() - 1)">Zurück</button>
            <button mat-flat-button type="button" data-action="next" [disabled]="!m.done" (click)="step.set(step() + 1)">Weiter</button>
          </div>
        } @else {
          <div class="rounded-2xl border border-outline-variant bg-surface-container-low px-5 py-4" data-testid="summary">
            <h2 class="m-0 mb-3 text-lg font-medium">Abschluss</h2>
            @if (r.completed) {
              <p class="m-0" data-testid="completed">Der Ladenschluss ist abgeschlossen.</p>
            } @else if (open().length > 0) {
              <p class="m-0 mb-2">Noch offen:</p>
              <ul class="m-0 mb-3 list-none p-0" data-testid="open-list">
                @for (m of open(); track m.id) {
                  <li class="mb-1">
                    <button mat-button type="button" data-action="goto" (click)="goTo(m.id)">{{ m.name }}</button>
                  </li>
                }
              </ul>
            } @else {
              <p class="m-0 mb-3">Alles ist erledigt. Du kannst den Ladenschluss jetzt abschließen.</p>
            }
            @if (!r.completed) {
              <button mat-flat-button type="button" data-action="complete" [disabled]="busy() || !r.canComplete" (click)="complete()">Ladenschluss abschließen</button>
            }
          </div>
          <div class="mt-4">
            <button mat-stroked-button type="button" data-action="back" [disabled]="r.modules.length === 0" (click)="step.set(r.modules.length - 1)">Zurück</button>
          </div>
        }
      </section>
    } @else if (stores(); as s) {
      <section class="max-w-3xl" data-testid="store-section">
        @if (s.stores.length === 0) {
          <p class="m-0 text-on-surface-variant" data-testid="no-stores">Es gibt keine offene Filiale.</p>
        } @else {
          <mat-form-field class="mb-2 w-full max-w-md">
            <mat-label>Filiale</mat-label>
            <select matNativeControl data-testid="store" [value]="storeId()" (change)="chooseStore($event)">
              <option value="" disabled [selected]="!storeId()">Filiale wählen</option>
              @for (st of s.stores; track st.id) {
                <option [value]="st.id" [selected]="st.id === storeId()">{{ st.number }} {{ st.name }}{{ label(st.state) }}</option>
              }
            </select>
          </mat-form-field>
          @if (chosen(); as c) {
            @if (!c.hasModules) {
              <p class="m-0 mb-3 rounded-xl bg-attention px-3 py-2 text-sm" data-testid="no-modules">Für diese Filiale sind keine Schritte für den Ladenschluss eingeblendet.</p>
            }
          }
          <div>
            <button mat-flat-button type="button" data-action="start" [disabled]="busy() || !chosen()?.hasModules" (click)="start()">
              {{ chosen()?.state === 'open' ? 'Fortsetzen' : chosen()?.state === 'done' ? 'Ansehen' : 'Ladenschluss starten' }}
            </button>
          </div>
        }
      </section>
    } @else {
      <wghn-loading />
    }
  `,
})
export class ClosingPage {
  private readonly api = inject(ClosingApi);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly stores = signal<ClosingStores | null>(null);
  protected readonly storeId = signal('');
  protected readonly run = signal<ClosingRun | null>(null);
  protected readonly step = signal(0);
  protected readonly correcting = signal(false);
  /** The registers ("module:register") that are counted again as a correction; the change money and money count modules work per register. */
  private readonly correctingRegisters = signal<ReadonlySet<string>>(new Set());
  protected readonly noRegistersHint = NO_REGISTERS_HINT;

  protected readonly changeCountKey = EMBEDDED_CHANGE_COUNT;
  protected readonly lotteryStockKey = EMBEDDED_LOTTERY_STOCK;
  protected readonly moneyCountKey = EMBEDDED_MONEY_COUNT;
  protected readonly signatureKey = EMBEDDED_SIGNATURE;
  /** The drawn signature (a PNG data URL) while the person is on the page; nothing is kept in the browser. */
  protected readonly signature = signal<string | null>(null);
  /** Everything except the signature is done: only then the signature can be given. */
  protected readonly othersDone = computed(() => (this.run()?.modules ?? []).filter((m) => m.embeddedKey !== EMBEDDED_SIGNATURE).every((m) => m.done));
  protected readonly formatDay = formatDay;
  protected readonly chosen = computed(() => this.stores()?.stores.find((s) => s.id === this.storeId()) ?? null);
  protected readonly currentModule = computed(() => this.run()?.modules[this.step()] ?? null);
  protected readonly isSummary = computed(() => this.currentModule() === null);
  protected readonly open = computed(() => {
    const run = this.run();
    return run ? openModules(run) : [];
  });
  protected readonly progress = computed(() => {
    const run = this.run();
    return run ? progressText(run) : '';
  });

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    await this.action.run(async () => {
      const stores = await this.api.stores();
      this.stores.set(stores);
      const home = stores.stores.find((s) => s.id === stores.homeStoreId);
      if (home) {
        this.storeId.set(home.id);
      } else if (stores.stores.length === 1) {
        this.storeId.set(stores.stores[0].id);
      }
    });
  }

  protected chooseStore(event: Event): void {
    this.storeId.set((event.target as HTMLSelectElement).value);
  }

  protected label(state: string): string {
    return state === 'done' ? ' – heute abgeschlossen' : state === 'open' ? ' – läuft' : '';
  }

  protected async start(): Promise<void> {
    if (!this.storeId()) {
      this.action.error.set('Bitte die Filiale wählen.');
      return;
    }
    await this.action.run(async () => {
      const run = await this.api.start(this.storeId());
      this.show(run, true);
    });
  }

  private show(run: ClosingRun, jump = false): void {
    this.run.set(run);
    this.correcting.set(false);
    this.correctingRegisters.set(new Set());
    if (jump) {
      this.step.set(run.completed ? run.modules.length : firstOpenStep(run));
    }
  }

  protected isCorrecting(moduleId: string, registerId: string): boolean {
    return this.correctingRegisters().has(`${moduleId}:${registerId}`);
  }

  protected startCorrecting(moduleId: string, registerId: string): void {
    this.correctingRegisters.update((set) => new Set(set).add(`${moduleId}:${registerId}`));
  }

  protected async tick(itemId: string, event: Event): Promise<void> {
    const run = this.run();
    if (!run) {
      return;
    }
    const input = event.target as HTMLInputElement;
    const checked = input.checked;
    const done = await this.action.run(async () => this.show(await this.api.setChecked(run.id, itemId, checked)));
    if (!done) {
      input.checked = !checked; // the service said no: show what is stored
    }
  }

  protected async submitCount(register: ClosingRegister, values: ChangeCountValues): Promise<void> {
    const run = this.run();
    if (!run) {
      return;
    }
    let correction = false;
    const done = await this.action.run(async () => {
      correction = (await this.api.submitChangeCount(run.id, register.id, values.rolls, values.otherAmount)).correction;
      this.show(await this.api.run(run.id));
    });
    if (done) {
      this.action.status.set(correction ? `Die Korrektur für ${register.name} ist gespeichert. Sie ersetzt die erste Zählung von heute.` : `Danke, die Zählung für ${register.name} ist gespeichert.`);
    }
  }

  protected async submitLottery(values: Record<string, number>): Promise<void> {
    const run = this.run();
    if (!run) {
      return;
    }
    let correction = false;
    const done = await this.action.run(async () => {
      correction = (await this.api.submitLotteryStock(run.id, values)).correction;
      this.show(await this.api.run(run.id));
    });
    if (done) {
      this.action.status.set(correction ? 'Die Korrektur ist gespeichert. Sie ersetzt die erste Erfassung von heute.' : 'Danke, der Losbestand ist gespeichert.');
    }
  }

  protected async submitMoney(register: ClosingRegister, values: Record<string, number>): Promise<void> {
    const run = this.run();
    if (!run) {
      return;
    }
    let correction = false;
    const done = await this.action.run(async () => {
      correction = (await this.api.submitMoneyCount(run.id, register.id, values)).correction;
      this.show(await this.api.run(run.id));
    });
    if (done) {
      this.action.status.set(correction ? `Die Korrektur für ${register.name} ist gespeichert. Sie ersetzt die erste Zählung von heute.` : `Danke, die Geldzählung für ${register.name} ist gespeichert.`);
    }
  }

  protected async sign(): Promise<void> {
    const run = this.run();
    const png = this.signature();
    if (!run || !png) {
      return;
    }
    const done = await this.action.run(async () => {
      this.show(await this.api.submitSignature(run.id, png));
    });
    if (done) {
      this.signature.set(null);
      this.correcting.set(false);
      this.action.status.set('Danke, die Unterschrift ist gespeichert.');
    }
  }

  protected goTo(moduleId: string): void {
    const index = this.run()?.modules.findIndex((m) => m.id === moduleId) ?? -1;
    if (index >= 0) {
      this.step.set(index);
    }
  }

  protected async complete(): Promise<void> {
    const run = this.run();
    if (!run) {
      return;
    }
    const done = await this.action.run(async () => {
      this.show(await this.api.complete(run.id));
      this.step.set(this.run()!.modules.length);
    });
    if (done) {
      this.action.status.set('Der Ladenschluss ist abgeschlossen. Danke!');
    }
  }

  protected async leave(): Promise<void> {
    this.run.set(null);
    this.action.clear();
    await this.load();
  }
}
