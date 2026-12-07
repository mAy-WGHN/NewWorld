import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom, map } from 'rxjs';
import { ConfigService } from '../../core/config';
import { parseAmount } from '../change-counts/change-count.api';

interface Envelope<T> {
  success: boolean;
  data: T;
}

export const MAX_TICKETS = 100_000;

/** A field of the form: the key as the service names it, the label, a hint below it, and whether it is a number of tickets or an amount in euro. */
export interface LotteryField {
  key: string;
  label: string;
  hint: string;
  kind: 'tickets' | 'amount';
}

/** The games in the order of the form (keys as in the service). */
export const LOTTERY_GAMES: { key: string; name: string }[] = [
  { key: 'bayernlos', name: 'Bayernlos' },
  { key: 'extragehalt', name: 'EXTRA GEHALT' },
  { key: 'bayerngluck', name: 'BayernGLÜCK' },
  { key: 'ruckzuck', name: 'RUCK ZUCK' },
  { key: 'diridari', name: 'diridari' },
  { key: 'magic7', name: 'MAGIC 7' },
  { key: 'megagehalt', name: 'MEGA GEHALT' },
  { key: 'rubbel100', name: 'RUBBEL DIE 100' },
];

/** All fields in order: tickets per game, terminal sales per game, then the two cash amounts. */
export const LOTTERY_FIELDS: LotteryField[] = [
  ...LOTTERY_GAMES.map((g): LotteryField => ({ key: `tickets.${g.key}`, label: g.name, hint: 'Anzahl der Lose', kind: 'tickets' })),
  ...LOTTERY_GAMES.map((g): LotteryField => ({ key: `sales.${g.key}`, label: `Losverkauf Terminal ${g.name} in €`, hint: 'Eurobetrag aus Terminal, nicht Anzahl der Lose', kind: 'amount' })),
  { key: 'cash.lottery', label: 'Kassenbestand Lotto aus Lottokasse', hint: 'Betrag aus Lottokasse', kind: 'amount' },
  { key: 'cash.zreport', label: 'Kassenbestand Lotto Z-Bericht', hint: 'Betrag aus Z-Bericht', kind: 'amount' },
];

export interface LotteryStore {
  id: string;
  number: string;
  name: string;
  /** Today's count of the store is in. */
  countedToday: boolean;
  lastDay: string | null;
}

/** What the people of a store see: their stores and whether today's count is in; never earlier values. */
export interface LotteryForm {
  today: string;
  stores: LotteryStore[];
}

export interface LotteryStock {
  id: string;
  storeId: string;
  storeNumber: string;
  storeName: string;
  day: string;
  countedAt: string;
  countedBy: string | null;
  values: Record<string, number>;
  /** A later count of the same day replaced this one (a correction). */
  superseded: boolean;
}

export interface LotteryStockList {
  today: string;
  stores: LotteryStore[];
  items: LotteryStock[];
}

export interface LotterySubmitted {
  id: string;
  day: string;
  countedAt: string;
  correction: boolean;
}

export interface LotteryFilter {
  storeId?: string;
  from?: string;
  to?: string;
}

/** The Losbestand of the portal service (`/api/lottery-stocks`); answers come wrapped as `{success, data}`. Errors are left to the caller. */
@Injectable({ providedIn: 'root' })
export class LotteryStockApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  private url(path = ''): string {
    return this.config.url('portal', `/api/lottery-stocks${path}`);
  }

  form(): Promise<LotteryForm> {
    return firstValueFrom(this.http.get<Envelope<LotteryForm>>(this.url('/form')).pipe(map((a) => a.data)));
  }

  submit(storeId: string, values: Record<string, number>): Promise<LotterySubmitted> {
    return firstValueFrom(this.http.post<Envelope<LotterySubmitted>>(this.url(), { storeId, values }).pipe(map((a) => a.data)));
  }

  list(filter: LotteryFilter = {}): Promise<LotteryStockList> {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(filter)) {
      if (value) {
        params = params.set(key, value);
      }
    }
    return firstValueFrom(this.http.get<Envelope<LotteryStockList>>(this.url(), { params }).pipe(map((a) => a.data)));
  }
}

/** A whole number of tickets from the text of a field; `null` if it is empty or not a number from 0 to the limit. */
export function parseTickets(text: string): number | null {
  const t = text.trim();
  if (!/^\d+$/.test(t)) {
    return null;
  }
  const n = Number(t);
  return n <= MAX_TICKETS ? n : null;
}

/** The number of a field, by its kind (tickets are whole numbers, amounts have at most two decimals); `null` if wrong or empty. */
export function parseField(field: LotteryField, text: string): number | null {
  return field.kind === 'tickets' ? parseTickets(text) : parseAmount(text);
}

/** What is wrong with a form before the service says it (the same rules), or null. */
export function lotteryProblem(storeId: string, texts: Record<string, string>): string | null {
  if (!storeId) {
    return 'Bitte die Filiale wählen.';
  }
  for (const f of LOTTERY_FIELDS) {
    if (parseField(f, texts[f.key] ?? '') === null) {
      return f.kind === 'tickets'
        ? `Bitte die Anzahl der Lose für ${f.label} angeben (ganze Zahl, 0 ist erlaubt).`
        : `Bitte „${f.label}“ angeben (0 ist erlaubt, höchstens zwei Nachkommastellen).`;
    }
  }
  return null;
}

/** The values of a complete form as numbers by key (call only after `lotteryProblem` found nothing). */
export function lotteryValues(texts: Record<string, string>): Record<string, number> {
  return Object.fromEntries(LOTTERY_FIELDS.map((f) => [f.key, parseField(f, texts[f.key] ?? '')!]));
}
