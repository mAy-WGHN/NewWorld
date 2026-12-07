import { Component, input, output, signal } from '@angular/core';
import { PAGE_UI } from '../../shared/wghn/material';
import { LOTTERY_FIELDS, lotteryProblem, lotteryValues } from './lottery-stock.api';

/**
 * The fields of the daily lottery stock (tickets per game, terminal sales, lottery cash) as one form, used by the page "Losbestand erfassen" and by the closing
 * wizard. It shows no earlier values; it checks like the service and hands the numbers over, the caller sends them and takes the form away when stored (a failed
 * send must not lose what was typed).
 */
@Component({
  selector: 'app-lottery-stock-form',
  imports: [...PAGE_UI],
  template: `
    <form data-testid="lottery-form" (submit)="$event.preventDefault(); submit()">
      @if (counted()) {
        <p class="m-0 mb-3 rounded-xl bg-attention px-3 py-2 text-sm" data-testid="correction-hint">
          Der Losbestand wurde heute schon erfasst. Eine neue Eingabe gilt als Korrektur und ersetzt die erste Erfassung.
        </p>
      }
      <div class="grid gap-x-4 sm:grid-cols-2">
        @for (f of fields; track f.key) {
          <mat-form-field>
            <mat-label>{{ f.label }}</mat-label>
            <input
              matInput
              type="text"
              [attr.inputmode]="f.kind === 'tickets' ? 'numeric' : 'decimal'"
              autocomplete="off"
              required
              [attr.data-testid]="'field-' + f.key"
              [value]="texts()[f.key] ?? ''"
              (input)="set(f.key, $event)"
            />
            @if (f.kind === 'amount') {
              <span matTextSuffix>€</span>
            }
            <mat-hint>{{ f.hint }}</mat-hint>
          </mat-form-field>
        }
      </div>
      @if (problem(); as p) {
        <p class="m-0 mt-3 text-sm text-error" data-testid="lottery-problem">{{ p }}</p>
      }
      <div class="mt-4">
        <button mat-flat-button type="submit" data-testid="lottery-submit" [disabled]="busy()">{{ counted() ? 'Korrektur speichern' : 'Losbestand speichern' }}</button>
      </div>
    </form>
  `,
})
export class LotteryStockForm {
  /** Today's stock of the store is in (a new one is a correction). */
  readonly counted = input(false);
  readonly busy = input(false);
  readonly submitted = output<Record<string, number>>();

  protected readonly fields = LOTTERY_FIELDS;
  protected readonly texts = signal<Record<string, string>>({});
  protected readonly problem = signal<string | null>(null);

  protected set(key: string, event: Event): void {
    this.texts.update((t) => ({ ...t, [key]: (event.target as HTMLInputElement).value }));
  }

  protected submit(): void {
    const problem = lotteryProblem('x', this.texts());
    this.problem.set(problem);
    if (!problem) {
      this.submitted.emit(lotteryValues(this.texts()));
    }
  }

  /** Empties the form (after a successful send). */
  clear(): void {
    this.texts.set({});
    this.problem.set(null);
  }
}
