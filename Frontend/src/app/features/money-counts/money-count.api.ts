import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom, map } from 'rxjs';
import { ConfigService } from '../../core/config';

interface Envelope<T> {
  success: boolean;
  data: T;
}

export const MAX_NOTES = 100_000;

/** A field of the form: the key as the service names it, the label, a hint below it and the value of the banknote in euro. */
export interface MoneyField {
  key: string;
  label: string;
  hint: string;
  value: number;
}

/** The euro banknotes in the order of the form (keys as in the service). Only the number of notes is entered, never an amount. */
export const BANKNOTES: number[] = [5, 10, 20, 50, 100, 200, 500];

export const MONEY_FIELDS: MoneyField[] = BANKNOTES.map((value) => ({ key: `notes.${value}`, label: `${value} €-Scheine`, hint: `Anzahl der ${value} €-Scheine`, value }));

/** A cash register of a store as the counts see it: whether today's count of this one is in. */
export interface MoneyRegister {
  id: string;
  name: string;
  countedToday: boolean;
  lastDay: string | null;
}

/** What the person is told when a store has no registers: the money count runs per register, the Head Office maintains them. */
export const NO_REGISTERS_HINT = 'Für diese Filiale sind noch keine Kassen gepflegt. Bitte das Head Office unter Verwalten > Filialen bitten, sie einzutragen.';

/** The name shown for a count from before the counts ran per register. */
export const LEGACY_REGISTER = 'ohne Kasse (Altbestand)';

/** The names of the registers of a store that are not counted today, e.g. "Kasse 2, Kasse 3" (empty if all are in). */
export function openRegisterNames(registers: readonly { name: string; countedToday: boolean }[]): string {
  return registers.filter((r) => !r.countedToday).map((r) => r.name).join(', ');
}

export interface MoneyStore {
  id: string;
  number: string;
  name: string;
  /** Today's count of the store is in. */
  countedToday: boolean;
  lastDay: string | null;
  /** The registers of the store, each with today's state. */
  registers: MoneyRegister[];
}

/** What the people of a store see: their stores and whether today's count is in; never earlier values. */
export interface MoneyForm {
  today: string;
  stores: MoneyStore[];
}

export interface MoneyCount {
  id: string;
  storeId: string;
  storeNumber: string;
  storeName: string;
  /** The register this count belongs to; `null` for a count from before the counts ran per register. */
  registerId: string | null;
  registerName: string | null;
  day: string;
  countedAt: string;
  countedBy: string | null;
  values: Record<string, number>;
  /** The total of the notes in euro. */
  total: number;
  /** A later count of the same day replaced this one (a correction). */
  superseded: boolean;
}

export interface MoneyCountList {
  today: string;
  stores: MoneyStore[];
  items: MoneyCount[];
}

export interface MoneySubmitted {
  id: string;
  day: string;
  countedAt: string;
  correction: boolean;
}

export interface MoneyFilter {
  storeId?: string;
  registerId?: string;
  from?: string;
  to?: string;
}

/** The Geldzählung of the portal service (`/api/money-counts`); answers come wrapped as `{success, data}`. Errors are left to the caller. */
@Injectable({ providedIn: 'root' })
export class MoneyCountApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  private url(path = ''): string {
    return this.config.url('portal', `/api/money-counts${path}`);
  }

  form(): Promise<MoneyForm> {
    return firstValueFrom(this.http.get<Envelope<MoneyForm>>(this.url('/form')).pipe(map((a) => a.data)));
  }

  submit(storeId: string, registerId: string, values: Record<string, number>): Promise<MoneySubmitted> {
    return firstValueFrom(this.http.post<Envelope<MoneySubmitted>>(this.url(), { storeId, registerId, values }).pipe(map((a) => a.data)));
  }

  list(filter: MoneyFilter = {}): Promise<MoneyCountList> {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(filter)) {
      if (value) {
        params = params.set(key, value);
      }
    }
    return firstValueFrom(this.http.get<Envelope<MoneyCountList>>(this.url(), { params }).pipe(map((a) => a.data)));
  }
}

/** A whole number of notes from the text of a field; `null` if it is empty or not a number from 0 to the limit. */
export function parseNotes(text: string): number | null {
  const t = text.trim();
  if (!/^\d+$/.test(t)) {
    return null;
  }
  const n = Number(t);
  return n <= MAX_NOTES ? n : null;
}

/** The total in euro of the numbers of notes by key (missing or unknown keys count as 0). */
export function moneyTotal(values: Record<string, number>): number {
  return MONEY_FIELDS.reduce((sum, f) => sum + (values[f.key] ?? 0) * f.value, 0);
}

/** What is wrong with a form before the service says it (the same rules), or null. */
export function moneyProblem(storeId: string, texts: Record<string, string>): string | null {
  if (!storeId) {
    return 'Bitte die Filiale wählen.';
  }
  for (const f of MONEY_FIELDS) {
    if (parseNotes(texts[f.key] ?? '') === null) {
      return `Bitte die Anzahl der ${f.label} angeben (ganze Zahl, 0 ist erlaubt).`;
    }
  }
  return null;
}

/** The numbers of a complete form by key (call only after `moneyProblem` found nothing). */
export function moneyValues(texts: Record<string, string>): Record<string, number> {
  return Object.fromEntries(MONEY_FIELDS.map((f) => [f.key, parseNotes(texts[f.key] ?? '')!]));
}
