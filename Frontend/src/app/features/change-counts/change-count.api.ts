import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom, map } from 'rxjs';
import { ConfigService } from '../../core/config';

interface Envelope<T> {
  success: boolean;
  data: T;
}

/** The coin values of the form, by cent value as the service names them: 2 €, 1 €, 0,50 € ... 0,01 €. */
export const DENOMINATIONS: { key: string; label: string }[] = [
  { key: '200', label: '2 €' },
  { key: '100', label: '1 €' },
  { key: '50', label: '0,50 €' },
  { key: '20', label: '0,20 €' },
  { key: '10', label: '0,10 €' },
  { key: '5', label: '0,05 €' },
  { key: '2', label: '0,02 €' },
  { key: '1', label: '0,01 €' },
];

export const OTHER_KEY = 'other';
export const MAX_ROLLS = 10_000;
export const MAX_OTHER = 1_000_000;

/** A cash register of a store as the counts see it: whether today's count of this one is in. */
export interface CountRegister {
  id: string;
  name: string;
  countedToday: boolean;
  lastDay: string | null;
}

/** What the person is told when a store has no registers: the counts run per register, the Head Office maintains them. */
export const NO_REGISTERS_HINT = 'Für diese Filiale sind noch keine Kassen gepflegt. Bitte das Head Office unter Verwalten > Filialen bitten, sie einzutragen.';

/** The name shown for a count from before the counts ran per register. */
export const LEGACY_REGISTER = 'ohne Kasse (Altbestand)';

export interface CountStore {
  id: string;
  number: string;
  name: string;
  /** Today's count of the store is in. */
  countedToday: boolean;
  lastDay: string | null;
  /** The registers of the store, each with today's state (the key box has no count). */
  registers: CountRegister[];
}

/** What the people of a store see: their stores and whether today's count is in; never the values. */
export interface CountForm {
  today: string;
  stores: CountStore[];
}

export interface Difference {
  key: string;
  label: string;
  previous: number;
  current: number;
}

export interface Count {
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
  rolls: Record<string, number>;
  otherAmount: number;
  /** Differs from the last count of an earlier day. */
  hasDifference: boolean;
  differences: Difference[];
  /** A later count of the same day replaced this one (a correction). */
  superseded: boolean;
}

export interface CountList {
  today: string;
  stores: CountStore[];
  items: Count[];
}

export interface Submitted {
  id: string;
  day: string;
  countedAt: string;
  correction: boolean;
}

export interface CountFilter {
  storeId?: string;
  registerId?: string;
  from?: string;
  to?: string;
}

/** The Wechselgeld-Bestandsabfrage of the portal service (`/api/change-counts`); answers come wrapped as `{success, data}`. Errors are left to the caller. */
@Injectable({ providedIn: 'root' })
export class ChangeCountApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  private url(path = ''): string {
    return this.config.url('portal', `/api/change-counts${path}`);
  }

  form(): Promise<CountForm> {
    return firstValueFrom(this.http.get<Envelope<CountForm>>(this.url('/form')).pipe(map((a) => a.data)));
  }

  /** Sends the count of one register; the values are whole numbers of rolls by cent value and the other cash in euro. */
  submit(storeId: string, registerId: string, rolls: Record<string, number>, otherAmount: number): Promise<Submitted> {
    return firstValueFrom(this.http.post<Envelope<Submitted>>(this.url(), { storeId, registerId, rolls, otherAmount }).pipe(map((a) => a.data)));
  }

  list(filter: CountFilter = {}): Promise<CountList> {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(filter)) {
      if (value) {
        params = params.set(key, value);
      }
    }
    return firstValueFrom(this.http.get<Envelope<CountList>>(this.url(), { params }).pipe(map((a) => a.data)));
  }
}

/** A whole number of rolls from the text of a field; `null` if it is empty or not a number from 0 to the limit. */
export function parseRolls(text: string): number | null {
  const t = text.trim();
  if (!/^\d+$/.test(t)) {
    return null;
  }
  const n = Number(t);
  return n <= MAX_ROLLS ? n : null;
}

/** An amount in euro from the text of a field (comma or point, at most two decimals); `null` if it is empty or wrong. */
export function parseAmount(text: string): number | null {
  const t = text.trim().replace(/\s/g, '').replace(',', '.');
  if (!/^\d+(\.\d{1,2})?$/.test(t)) {
    return null;
  }
  const n = Number(t);
  return n <= MAX_OTHER ? n : null;
}

/** What is wrong with a form before the service says it (the same rules), or null. */
export function countProblem(storeId: string, rolls: Record<string, string>, other: string): string | null {
  if (!storeId) {
    return 'Bitte die Filiale wählen.';
  }
  for (const d of DENOMINATIONS) {
    if (parseRolls(rolls[d.key] ?? '') === null) {
      return `Bitte die Anzahl der Rollen für ${d.label} angeben (ganze Zahl, 0 ist erlaubt).`;
    }
  }
  if (parseAmount(other) === null) {
    return 'Bitte den Betrag für das sonstige Bargeld angeben (0 ist erlaubt, höchstens zwei Nachkommastellen).';
  }
  return null;
}

/** The names of the registers of a store that are not counted today, e.g. "Kasse 2, Kasse 3" (empty if all are in). */
export function openRegisterNames(registers: readonly { name: string; countedToday: boolean }[]): string {
  return registers.filter((r) => !r.countedToday).map((r) => r.name).join(', ');
}

/** "120,50 €". */
export function formatEuro(value: number): string {
  return value.toLocaleString('de-DE', { style: 'currency', currency: 'EUR' });
}

/** "03.10.2026" from "2026-10-03". */
export function formatDay(iso: string | null): string {
  const m = iso ? /^(\d{4})-(\d{2})-(\d{2})/.exec(iso) : null;
  return m ? `${m[3]}.${m[2]}.${m[1]}` : (iso ?? '');
}

export function formatTime(iso: string): string {
  const date = new Date(iso);
  return Number.isNaN(date.getTime()) ? iso : date.toLocaleTimeString('de-DE', { hour: '2-digit', minute: '2-digit' });
}

/** The change of a value for a tooltip: "vorher 5, jetzt 3". */
export function differenceText(d: Difference): string {
  const show = (v: number) => (d.key === OTHER_KEY ? formatEuro(v) : String(v));
  return `vorher ${show(d.previous)}, jetzt ${show(d.current)}`;
}
