import { Component, input, output, signal } from '@angular/core';
import { PAGE_UI } from '../../shared/wghn/material';
import { DENOMINATIONS, countProblem, parseAmount, parseRolls } from '../change-counts/change-count.api';

/** What the form hands over: whole rolls by cent value and the other cash in euro. */
export interface ChangeCountValues {
  rolls: Record<string, number>;
  otherAmount: number;
}

/**
 * The fields of the change money count (the same as on the page "Wechselgeld zählen") as a part of the closing wizard. It shows no earlier values and does not say
 * whether the count differs; it checks like the service and hands the values over, the wizard sends them.
 */
@Component({
  selector: 'app-closing-change-count',
  imports: [...PAGE_UI],
  template: `
    <form data-testid="count-form" (submit)="$event.preventDefault(); submit()">
      @if (counted()) {
        <p class="m-0 mb-3 rounded-xl bg-attention px-3 py-2 text-sm" data-testid="correction-hint">
          Diese Kasse wurde heute schon gezählt. Eine neue Eingabe gilt als Korrektur und ersetzt die erste Zählung.
        </p>
      }
      <div class="grid gap-x-4 sm:grid-cols-2">
        @for (d of denominations; track d.key) {
          <mat-form-field>
            <mat-label>{{ d.label }} Wechselgeld (Anzahl der Rollen)</mat-label>
            <input matInput type="text" inputmode="numeric" autocomplete="off" required [attr.data-testid]="'rolls-' + d.key" [value]="rolls()[d.key] ?? ''" (input)="setRolls(d.key, $event)" />
          </mat-form-field>
        }
      </div>
      <mat-form-field class="w-full max-w-md">
        <mat-label>Sonstiges Bargeld (Wechselgeldbehälter) in €</mat-label>
        <input matInput type="text" inputmode="decimal" autocomplete="off" required data-testid="other" [value]="other()" (input)="setOther($event)" />
        <span matTextSuffix>€</span>
      </mat-form-field>
      @if (problem(); as p) {
        <p class="m-0 mb-2 text-sm text-error" data-testid="count-problem">{{ p }}</p>
      }
      <button mat-flat-button type="submit" data-testid="count-submit" [disabled]="busy()">{{ counted() ? 'Korrektur speichern' : 'Zählung speichern' }}</button>
    </form>
  `,
})
export class ClosingChangeCountForm {
  /** Today's count of the register is in (a new one is a correction). */
  readonly counted = input(false);
  readonly busy = input(false);
  readonly submitted = output<ChangeCountValues>();

  protected readonly denominations = DENOMINATIONS;
  protected readonly rolls = signal<Record<string, string>>({});
  protected readonly other = signal('');
  protected readonly problem = signal<string | null>(null);

  protected setRolls(key: string, event: Event): void {
    this.rolls.update((r) => ({ ...r, [key]: (event.target as HTMLInputElement).value }));
  }

  protected setOther(event: Event): void {
    this.other.set((event.target as HTMLInputElement).value);
  }

  /** Empties the form (after a successful send). */
  clear(): void {
    this.rolls.set({});
    this.other.set('');
    this.problem.set(null);
  }

  protected submit(): void {
    const problem = countProblem('x', this.rolls(), this.other());
    this.problem.set(problem);
    if (problem) {
      return;
    }
    this.submitted.emit({
      rolls: Object.fromEntries(DENOMINATIONS.map((d) => [d.key, parseRolls(this.rolls()[d.key])!])),
      otherAmount: parseAmount(this.other())!,
    });
    // the values stay until the wizard has stored them and takes the form away (a failed send must not lose them)
  }
}
