import { DatePipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { currentMonth, monthName, saveBlob, shiftMonth } from '../it-check/it-check.api';
import { ExpenseApi, ExpenseDraft, ExpenseEntry, ExpenseForm, ExpenseMonth, MAX_DESCRIPTION_LENGTH, amountInput, expenseProblem, formatAmount } from './expense.api';

/**
 * "Spesenabrechnung" (Mein Bereich, for people with `expense:submit`): every expense is entered with date, description, kind of expense, amount and currency; the month is added up
 * per currency and can be exported as a PDF. Each person sees only their own entries. The kinds of expense and the currencies come from the lists the Head Office maintains.
 * The screen only guides, the service checks every request.
 */
@Component({
  selector: 'app-expenses',
  imports: [...PAGE_UI, DatePipe],
  template: `
    <p class="m-0 mb-1 text-xs font-semibold uppercase tracking-widest text-on-surface-variant">Mein Bereich</p>
    <wghn-page-head title="Spesenabrechnung" />
    <p class="m-0 mb-5 text-on-surface-variant">
      Trage jede Ausgabe ein, die du für die Firma hattest. Unten siehst du den Monat, nach Währung zusammengezählt, und kannst ihn als PDF exportieren.
    </p>

    <wghn-action-messages [state]="action" />

    @if (form(); as f) {
      <section class="mb-8 max-w-3xl rounded-2xl border border-outline-variant bg-surface-container-lowest px-5 py-5" aria-labelledby="new-title">
        <h2 id="new-title" class="m-0 mb-3 text-xl font-semibold">Ausgabe erfassen</h2>
        <form data-testid="expense-form" class="flex flex-col gap-1" (submit)="$event.preventDefault(); add()">
          <mat-form-field class="w-full max-w-xs">
            <mat-label>Datum</mat-label>
            <input matInput type="date" required data-testid="form-date" [max]="f.today" [value]="draft().date" (input)="set('date', $any($event.target).value)" />
          </mat-form-field>

          <mat-form-field class="w-full">
            <mat-label>Beschreibung der Ausgabe</mat-label>
            <textarea
              matInput
              required
              rows="3"
              class="resize-y"
              data-testid="form-description"
              [attr.maxlength]="maxDescription"
              [value]="draft().description"
              (input)="set('description', $any($event.target).value)"
            ></textarea>
            <mat-hint align="end">{{ draft().description.length }} / {{ maxDescription }}</mat-hint>
          </mat-form-field>

          <div class="flex flex-wrap gap-x-4">
            <mat-form-field class="w-full max-w-xs">
              <mat-label>Art der Ausgabe</mat-label>
              <select matNativeControl required data-testid="form-category" [value]="draft().categoryId" (change)="set('categoryId', $any($event.target).value)">
                <option value="" disabled [selected]="!draft().categoryId">Art wählen</option>
                @for (c of f.categories; track c.id) {
                  <option [value]="c.id" [selected]="c.id === draft().categoryId">{{ c.name }}</option>
                }
              </select>
            </mat-form-field>

            <mat-form-field class="w-40">
              <mat-label>Betrag</mat-label>
              <input
                matInput
                required
                inputmode="decimal"
                autocomplete="off"
                placeholder="0,00"
                data-testid="form-amount"
                [value]="draft().amount"
                (input)="setAmount($event)"
              />
            </mat-form-field>

            <mat-form-field class="w-40">
              <mat-label>Währung der Ausgabe</mat-label>
              <select matNativeControl required data-testid="form-currency" [value]="draft().currencyId" (change)="set('currencyId', $any($event.target).value)">
                <option value="" disabled [selected]="!draft().currencyId">Währung wählen</option>
                @for (c of f.currencies; track c.id) {
                  <option [value]="c.id" [selected]="c.id === draft().currencyId">{{ c.name }}</option>
                }
              </select>
            </mat-form-field>
          </div>

          @if (f.categories.length === 0) {
            <p class="m-0 mb-2 rounded-xl bg-attention px-3 py-2 text-sm" role="status" data-testid="no-categories">Es ist noch keine Art der Ausgabe angelegt. Bitte wende dich an das Head Office.</p>
          }

          <div>
            <button mat-flat-button type="submit" data-testid="form-submit" [disabled]="busy()">Ausgabe speichern</button>
          </div>
        </form>
      </section>
    }

    <section aria-labelledby="month-title">
      <div class="mb-3 flex flex-wrap items-center gap-3">
        <h2 id="month-title" class="m-0 text-xl font-semibold" data-testid="month-name">{{ monthLabel() }}</h2>
        <button mat-stroked-button type="button" data-action="prev-month" [disabled]="busy()" (click)="go(-1)">← Vormonat</button>
        <button mat-stroked-button type="button" data-action="next-month" [disabled]="busy() || month() >= thisMonth" (click)="go(1)">Folgemonat →</button>
        <button mat-flat-button type="button" data-action="export" [disabled]="busy()" (click)="exportPdf()">Als PDF exportieren</button>
      </div>

      @if (data(); as d) {
        @if (d.items.length === 0) {
          <p class="m-0 text-on-surface-variant" data-testid="empty">In diesem Monat wurden noch keine Ausgaben erfasst.</p>
        } @else {
          <div class="mb-4 flex flex-wrap gap-3" data-testid="totals">
            @for (t of d.totals; track t.currency) {
              <wghn-stat-card [label]="'Summe ' + t.currency + ' (' + t.count + ' Ausgaben)'" [value]="amountOf(t.total, t.currency)" valueTestId="total" />
            }
          </div>

          <div class="overflow-x-auto">
            <table class="w-full border-collapse text-left" data-testid="entries">
              <thead>
                <tr class="border-b border-outline-variant text-sm text-on-surface-variant">
                  <th class="py-2 pr-3 font-medium">Datum</th>
                  <th class="py-2 pr-3 font-medium">Beschreibung</th>
                  <th class="py-2 pr-3 font-medium">Art der Ausgabe</th>
                  <th class="py-2 pr-3 text-right font-medium">Betrag</th>
                  <th class="py-2"><span class="sr-only">Aktionen</span></th>
                </tr>
              </thead>
              <tbody>
                @for (e of d.items; track e.id) {
                  <tr class="border-b border-outline-variant align-top" data-testid="entry">
                    <td class="py-2 pr-3 whitespace-nowrap">{{ e.date | date: 'dd.MM.yyyy' }}</td>
                    <td class="py-2 pr-3 whitespace-pre-line" data-testid="entry-description">{{ e.description }}</td>
                    <td class="py-2 pr-3">{{ e.category }}</td>
                    <td class="py-2 pr-3 text-right whitespace-nowrap" data-testid="entry-amount">{{ amountOf(e.amount, e.currency) }}</td>
                    <td class="py-2 text-right">
                      @if (removing() === e.id) {
                        <wghn-confirm-bar variant="plain" [busy]="busy()" (confirmed)="remove(e)" (cancelled)="removing.set(null)">Eintrag löschen?</wghn-confirm-bar>
                      } @else {
                        <button mat-stroked-button type="button" data-action="remove" [disabled]="busy()" (click)="removing.set(e.id)">Löschen</button>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      }
    </section>
  `,
})
export class ExpensesPage {
  private readonly api = inject(ExpenseApi);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly maxDescription = MAX_DESCRIPTION_LENGTH;
  protected readonly thisMonth = currentMonth();
  protected readonly form = signal<ExpenseForm | null>(null);
  protected readonly data = signal<ExpenseMonth | null>(null);
  protected readonly month = signal(this.thisMonth);
  protected readonly removing = signal<string | null>(null);
  protected readonly draft = signal<ExpenseDraft>({ date: '', description: '', categoryId: '', amount: '', currencyId: '' });
  protected readonly monthLabel = computed(() => monthName(this.month()));

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    await this.action.run(async () => {
      const form = await this.api.form();
      this.form.set(form);
      this.draft.set({ date: form.today, description: '', categoryId: '', amount: '', currencyId: form.currencies[0]?.id ?? '' });
      this.data.set(await this.api.month(this.month()));
    });
  }

  protected amountOf(amount: number, currency: string): string {
    return formatAmount(amount, currency);
  }

  protected set(field: keyof ExpenseDraft, value: string): void {
    this.draft.update((d) => ({ ...d, [field]: value }));
  }

  /** Only digits and one decimal sign stay in the amount field. */
  protected setAmount(event: Event): void {
    const input = event.target as HTMLInputElement;
    const cleaned = amountInput(input.value);
    if (cleaned !== input.value) {
      input.value = cleaned;
    }
    this.set('amount', cleaned);
  }

  protected async add(): Promise<void> {
    const f = this.form();
    const problem = f ? expenseProblem(this.draft(), f.today) : 'Das Formular ist noch nicht geladen.';
    if (problem) {
      this.action.clear();
      this.action.error.set(problem);
      return;
    }
    const draft = this.draft();
    const done = await this.action.run(async () => {
      const saved = await this.api.create(draft);
      // show the month of the new entry, so the person sees it
      const month = saved.date.slice(0, 7);
      this.month.set(month);
      this.data.set(await this.api.month(month));
    });
    if (done) {
      this.action.status.set('Die Ausgabe ist gespeichert.');
      // the date and the currency are kept: several expenses of one trip follow each other
      this.draft.update((d) => ({ ...d, description: '', categoryId: '', amount: '' }));
    }
  }

  protected async remove(entry: ExpenseEntry): Promise<void> {
    const done = await this.action.run(async () => {
      await this.api.remove(entry.id);
      this.data.set(await this.api.month(this.month()));
    });
    this.removing.set(null);
    if (done) {
      this.action.status.set('Der Eintrag ist gelöscht.');
    }
  }

  protected async go(delta: number): Promise<void> {
    const month = shiftMonth(this.month(), delta);
    if (month > this.thisMonth) {
      return;
    }
    await this.action.run(async () => {
      this.data.set(await this.api.month(month));
      this.month.set(month);
      this.removing.set(null);
    });
  }

  protected async exportPdf(): Promise<void> {
    const month = this.month();
    await this.action.run(async () => saveBlob(await this.api.report(month), `spesenabrechnung-${month}.pdf`));
  }
}
