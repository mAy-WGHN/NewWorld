export type RegisterKind = 'register' | 'keybox';

export function registerKindLabel(kind: string): string {
  return kind === 'keybox' ? 'Schlüsselbehälter' : 'Kasse';
}

/** One cash register of a store as the portal service lists it (`GET /api/cash-registers`). */
export interface CashRegister {
  id: string;
  storeId: string;
  storeNumber: string;
  storeName: string;
  name: string;
  /** A cash register or the key box (the key box has only a seal). */
  kind: RegisterKind;
  sealed: boolean;
  /** When the state was set (the service takes the time). */
  stateChangedAt: string;
  lastRecordedAt: string;
  /** Initials of who recorded last ("AvS"). */
  recordedBy: string;
  recordedByName: string | null;
  /** The form of the current seal: its photo and who attached it (initials, name); none while not sealed. */
  sealPhotoId: string | null;
  sealAttachedBy: string | null;
  sealAttachedByName: string | null;
}

/** A person to choose from ("who attached the seal"). */
export interface PersonOption {
  id: string;
  name: string;
}

/** What the person fills in when a seal is set: the photo and who attached the seal. Date and time are taken by the service. */
export interface SealFormValue {
  photo: File | null;
  sealedBy: PersonOption | null;
}

export const EMPTY_SEAL_FORM: SealFormValue = { photo: null, sealedBy: null };

/** What goes to the service after the photo is uploaded. */
export interface SealPayload {
  photoId: string;
  sealedBy: string;
}

export const MAX_PHOTO_BYTES = 5 * 1024 * 1024;
const PHOTO_TYPES = ['image/png', 'image/jpeg', 'image/webp'];

/** What is missing or wrong in the form of a seal (German text), or `null` if it can be sent. The service checks again. */
export function sealFormProblem(value: SealFormValue): string | null {
  if (!value.photo) {
    return 'Bitte ein Foto des Siegels hinzufügen.';
  }
  if (!PHOTO_TYPES.includes(value.photo.type)) {
    return 'Das Foto muss ein PNG-, JPEG- oder WebP-Bild sein.';
  }
  if (value.photo.size > MAX_PHOTO_BYTES) {
    return 'Das Foto ist zu groß. Erlaubt sind höchstens 5 MB.';
  }
  if (!value.sealedBy) {
    return 'Bitte angeben, wer das Siegel angebracht hat.';
  }
  return null;
}

export interface CashRegisterStore {
  id: string;
  number: string;
  name: string;
}

export interface CashRegisterSummary {
  stores: number;
  registers: number;
  sealed: number;
  notSealed: number;
}

export interface CashRegisterList {
  summary: CashRegisterSummary;
  stores: CashRegisterStore[];
  items: CashRegister[];
}

export type CashRegisterEventKind = 'recorded' | 'changed' | 'sealed' | 'unsealed' | 'deleted';

export interface CashRegisterEvent {
  id: string;
  storeId: string;
  storeNumber: string;
  storeName: string;
  registerId: string;
  registerName: string;
  kind: CashRegisterEventKind;
  at: string;
  by: string;
  byName: string | null;
  /** For a seal: the photo and who attached it. */
  photoId: string | null;
  attachedBy: string | null;
  attachedByName: string | null;
}

/** The daily reminder for registers that are not sealed; `time` is the local time of day as `HH:mm`. */
export interface ReminderSettings {
  enabled: boolean;
  time: string;
}

/** True for `HH:mm` with a real hour and minute. */
export function isValidTime(value: string): boolean {
  return /^([01]\d|2[0-3]):[0-5]\d$/.test(value);
}


const KIND_LABELS: Record<CashRegisterEventKind, string> = {
  recorded: 'Angelegt',
  changed: 'Bearbeitet und neu erfasst',
  sealed: 'Siegel erneuert',
  unsealed: 'Siegel aufgehoben',
  deleted: 'Deaktiviert',
};

export function kindLabel(kind: string): string {
  return KIND_LABELS[kind as CashRegisterEventKind] ?? kind;
}

/** "26.11.26, 12:43" like the list shows it (local time of the browser). */
/** A store in the statistic of the registers. */
export interface CashRegisterStoreStatistic {
  storeId: string;
  storeNumber: string;
  storeName: string;
  registers: number;
  sealed: number;
  notSealed: number;
  /** Since when the oldest register without a seal has been without one; `null` when all are sealed. */
  notSealedSince: string | null;
}

export interface CashRegisterMonthStatistic {
  month: string;
  sealed: number;
  unsealed: number;
}

export interface CashRegisterStatistics {
  summary: { stores: number; registers: number; sealed: number; notSealed: number };
  stores: CashRegisterStoreStatistic[];
  months: CashRegisterMonthStatistic[];
}

/** The share of sealed registers in percent (0 without registers). */
export function sealedRate(sealed: number, registers: number): number {
  return registers === 0 ? 0 : Math.round((sealed / registers) * 100);
}

/** How many whole days ago something happened, counted in calendar days of the given moment; `null` for no date. */
export function daysSince(iso: string | null, now: Date): number | null {
  if (!iso) {
    return null;
  }
  const then = new Date(iso);
  if (Number.isNaN(then.getTime())) {
    return null;
  }
  const day = (d: Date) => Date.UTC(d.getFullYear(), d.getMonth(), d.getDate());
  return Math.max(0, Math.round((day(now) - day(then)) / 86_400_000));
}

export function formatDateTime(iso: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) {
    return iso;
  }
  return date.toLocaleString('de-DE', { day: '2-digit', month: '2-digit', year: '2-digit', hour: '2-digit', minute: '2-digit' });
}


/** The German text of a failed call (the one function of the library). */
export { envelopeProblem as cashRegisterError } from '../../shared/wghn/problem';
