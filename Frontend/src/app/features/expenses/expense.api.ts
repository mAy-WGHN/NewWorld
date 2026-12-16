import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom, map } from 'rxjs';
import { ConfigService } from '../../core/config';

interface Envelope<T> {
  success: boolean;
  data: T;
}

export const MAX_DESCRIPTION_LENGTH = 500;
export const MAX_NAME_LENGTH = 100;
export const MAX_AMOUNT = 1_000_000;
export const MAX_COST_CENTER_LENGTH = 10;

/** The two lists the Head Office maintains (path part of the service). */
export type ExpenseListKind = 'categories' | 'currencies';

export interface ExpenseOption {
  id: string;
  name: string;
  active: boolean;
  sortOrder: number;
}

/** What the form offers: today's date (the latest day an expense may have) and the active entries of both lists. */
export interface ExpenseForm {
  today: string;
  categories: ExpenseOption[];
  currencies: ExpenseOption[];
}

export interface ExpenseLists {
  categories: ExpenseOption[];
  currencies: ExpenseOption[];
}

export interface ExpenseEntry {
  id: string;
  date: string;
  description: string;
  categoryId: string;
  category: string;
  amount: number;
  currencyId: string;
  currency: string;
  createdAt: string;
}

export interface ExpenseTotal {
  currency: string;
  total: number;
  count: number;
}

/** The statement of one month: the entries and the sums per currency. */
export interface ExpenseMonth {
  month: string;
  monthName: string;
  items: ExpenseEntry[];
  totals: ExpenseTotal[];
}

/** One person in the statistic of a month. */
/** A person who may enter expenses with the cost center the Head Office keeps for them (only the accounting sees it). */
export interface ExpenseCostCenter {
  employeeId: string;
  name: string;
  personnelNumber: string;
  costCenter: string | null;
}

export interface ExpensePerson {
  employeeId: string;
  name: string;
  personnelNumber: string;
  costCenter: string | null;
  count: number;
  totals: ExpenseTotal[];
}

/** The statistic of a month for the accounting: every person with expenses and the sums of all per currency. */
export interface ExpenseStatistics {
  month: string;
  monthName: string;
  people: ExpensePerson[];
  totals: ExpenseTotal[];
}

/** What the form holds, as text (like the fields): `amount` is what the person typed. */
export interface ExpenseDraft {
  date: string;
  description: string;
  categoryId: string;
  amount: string;
  currencyId: string;
}

/**
 * The amount from the text of a field: digits with a comma or a point as the decimal sign (`12,50`, `1.234,5`, `7`); at most two decimals, more than 0 and up to the limit.
 * `null` for anything else. A point followed by exactly three digits is a thousands separator (`1.234`), otherwise a decimal point (`12.5`).
 */
export function parseAmount(text: string): number | null {
  const t = text.trim().replace(/\s/g, '');
  if (!/^\d{1,3}(\.\d{3})*(,\d{1,2})?$|^\d+(,\d{1,2})?$|^\d+\.\d{1,2}$/.test(t)) {
    return null;
  }
  const normalized = /^\d+\.\d{1,2}$/.test(t) ? t : t.replace(/\./g, '').replace(',', '.');
  const value = Number(normalized);
  return Number.isFinite(value) && value > 0 && value <= MAX_AMOUNT ? Math.round(value * 100) / 100 : null;
}

/** Keeps only what can be part of an amount while typing: digits and one decimal sign (a point becomes a comma). */
export function amountInput(text: string): string {
  const cleaned = text.replace(/\./g, ',').replace(/[^\d,]/g, '');
  const comma = cleaned.indexOf(',');
  return comma < 0 ? cleaned : cleaned.slice(0, comma + 1) + cleaned.slice(comma + 1).replace(/,/g, '').slice(0, 2);
}

/** What is wrong with the form before the service says it (German text), or `null`. The service checks again. */
export function expenseProblem(draft: ExpenseDraft, today: string): string | null {
  if (!draft.date) {
    return 'Bitte das Datum der Ausgabe wählen.';
  }
  if (draft.date > today) {
    return 'Das Datum darf nicht in der Zukunft liegen.';
  }
  const description = draft.description.trim();
  if (!description) {
    return 'Bitte die Ausgabe beschreiben.';
  }
  if (description.length > MAX_DESCRIPTION_LENGTH) {
    return `Die Beschreibung darf höchstens ${MAX_DESCRIPTION_LENGTH} Zeichen lang sein.`;
  }
  if (!draft.categoryId) {
    return 'Bitte die Art der Ausgabe wählen.';
  }
  if (!draft.amount.trim()) {
    return 'Bitte den Betrag angeben.';
  }
  if (parseAmount(draft.amount) === null) {
    return 'Der Betrag muss eine Zahl größer als 0 sein, mit höchstens zwei Nachkommastellen.';
  }
  if (!draft.currencyId) {
    return 'Bitte die Währung der Ausgabe wählen.';
  }
  return null;
}

/** What is wrong with a name of a list entry, or `null`. */
export function optionNameProblem(name: string): string | null {
  const trimmed = name.trim();
  if (!trimmed) {
    return 'Bitte einen Namen angeben.';
  }
  return trimmed.length > MAX_NAME_LENGTH ? `Der Name darf höchstens ${MAX_NAME_LENGTH} Zeichen lang sein.` : null;
}

/** What is wrong with a cost center (free text, at most ten characters; empty clears it), or null. */
export function costCenterProblem(value: string): string | null {
  return value.trim().length > MAX_COST_CENTER_LENGTH ? `Die Kostenstelle darf höchstens ${MAX_COST_CENTER_LENGTH} Zeichen lang sein.` : null;
}

/** An amount as shown: German format with two decimals and the currency behind it (`1.234,50 EUR`). */
export function formatAmount(amount: number, currency: string): string {
  return `${amount.toLocaleString('de-DE', { minimumFractionDigits: 2, maximumFractionDigits: 2 })} ${currency}`;
}

/** The sums of a person as one line of text (`12,50 EUR, 80,00 USD`). */
export function totalsText(totals: ExpenseTotal[]): string {
  return totals.map((t) => formatAmount(t.total, t.currency)).join(', ');
}

/** The Spesenabrechnung of the portal service (`/api/expenses`, `/api/expense-lists`); answers come wrapped as `{success, data}`. Errors are left to the caller. */
@Injectable({ providedIn: 'root' })
export class ExpenseApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  private url(path: string): string {
    return this.config.url('portal', path);
  }

  form(): Promise<ExpenseForm> {
    return firstValueFrom(this.http.get<Envelope<ExpenseForm>>(this.url('/api/expenses/form')).pipe(map((a) => a.data)));
  }

  month(month: string): Promise<ExpenseMonth> {
    return firstValueFrom(this.http.get<Envelope<ExpenseMonth>>(this.url(`/api/expenses?month=${month}`)).pipe(map((a) => a.data)));
  }

  create(draft: ExpenseDraft): Promise<ExpenseEntry> {
    const body = { date: draft.date, description: draft.description.trim(), categoryId: draft.categoryId, amount: parseAmount(draft.amount), currencyId: draft.currencyId };
    return firstValueFrom(this.http.post<Envelope<ExpenseEntry>>(this.url('/api/expenses'), body).pipe(map((a) => a.data)));
  }

  remove(id: string): Promise<void> {
    return firstValueFrom(this.http.delete<void>(this.url(`/api/expenses/${id}`)));
  }

  report(month: string): Promise<Blob> {
    return firstValueFrom(this.http.get(this.url(`/api/expenses/report?month=${month}`), { responseType: 'blob' }));
  }

  statistics(month: string): Promise<ExpenseStatistics> {
    return firstValueFrom(this.http.get<Envelope<ExpenseStatistics>>(this.url(`/api/expenses/statistics?month=${month}`)).pipe(map((a) => a.data)));
  }

  /** The month of one person for the accounting as a PDF. */
  personReport(employeeId: string, month: string): Promise<Blob> {
    return firstValueFrom(this.http.get(this.url(`/api/expenses/statistics/${employeeId}/report?month=${month}`), { responseType: 'blob' }));
  }

  /** The month of one person for the accounting as an Excel file. */
  personExport(employeeId: string, month: string): Promise<Blob> {
    return firstValueFrom(this.http.get(this.url(`/api/expenses/statistics/${employeeId}/export?month=${month}`), { responseType: 'blob' }));
  }

  lists(): Promise<ExpenseLists> {
    return firstValueFrom(this.http.get<Envelope<ExpenseLists>>(this.url('/api/expense-lists')).pipe(map((a) => a.data)));
  }

  costCenters(): Promise<ExpenseCostCenter[]> {
    return firstValueFrom(this.http.get<Envelope<ExpenseCostCenter[]>>(this.url('/api/expense-cost-centers')).pipe(map((a) => a.data)));
  }

  setCostCenter(employeeId: string, costCenter: string): Promise<ExpenseCostCenter> {
    return firstValueFrom(this.http.put<Envelope<ExpenseCostCenter>>(this.url(`/api/expense-cost-centers/${employeeId}`), { costCenter }).pipe(map((a) => a.data)));
  }

  createOption(kind: ExpenseListKind, name: string): Promise<ExpenseOption> {
    return firstValueFrom(this.http.post<Envelope<ExpenseOption>>(this.url(`/api/expense-lists/${kind}`), { name: name.trim() }).pipe(map((a) => a.data)));
  }

  /** Renames and/or (de)activates; there is no delete. */
  updateOption(kind: ExpenseListKind, id: string, change: { name?: string; active?: boolean }): Promise<ExpenseOption> {
    return firstValueFrom(this.http.put<Envelope<ExpenseOption>>(this.url(`/api/expense-lists/${kind}/${id}`), change).pipe(map((a) => a.data)));
  }
}
