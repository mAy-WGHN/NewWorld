import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom, map } from 'rxjs';
import { ConfigService } from '../../core/config';

interface Envelope<T> {
  success: boolean;
  data: T;
}

export type ScanResult = 'clean' | 'threatfound';
export type UpdateResult = 'uptodate' | 'problems';
export type Review = 'none' | 'open' | 'resolved';

export interface ItCheck {
  id: string;
  month: string;
  scan: ScanResult;
  updates: UpdateResult;
  note: string | null;
  submittedAt: string;
  scanImageId: string;
  updatesImageId: string;
  needsAttention: boolean;
  review: Review;
  reviewNote: string | null;
  reviewedAt: string | null;
  /** The IT changed the results or the note of the person: when. */
  editedByItAt: string | null;
}

export interface ItCheckHistory {
  month: string;
  monthName: string;
  scan: ScanResult;
  updates: UpdateResult;
  submittedAt: string;
  needsAttention: boolean;
  review: Review;
}

export interface MyItCheck {
  month: string;
  monthName: string;
  dueOn: string;
  overdue: boolean;
  status: 'open' | 'overdue' | 'done';
  check: ItCheck | null;
  history: ItCheckHistory[];
  remindersEnabled: boolean;
}

export interface Counts {
  participants: number;
  done: number;
  open: number;
  overdue: number;
  attention: number;
  resolved: number;
}

export type RowState = 'open' | 'overdue' | 'done' | 'attention' | 'resolved';

export interface Row {
  employeeId: string;
  name: string;
  personnelNumber: string;
  state: RowState;
  checkId: string | null;
  scan: ScanResult | null;
  updates: UpdateResult | null;
  note: string | null;
  submittedAt: string | null;
  scanImageId: string | null;
  updatesImageId: string | null;
  review: Review;
  reviewNote: string | null;
}

export interface Overview {
  month: string;
  monthName: string;
  dueOn: string;
  overdue: boolean;
  counts: Counts;
  rows: Row[];
}

export interface StatisticRow {
  name: string;
  personnelNumber: string;
  state: 'done' | 'open' | 'overdue';
  submittedAt: string | null;
}

export interface ItCheckStatistics {
  month: string;
  monthName: string;
  dueOn: string;
  overdue: boolean;
  counts: Counts;
  rows: StatisticRow[];
}

export interface Settings {
  enabled: boolean;
  reminderDay: number;
  dueDay: number;
}

/** What the IT can change of an entry. */
export interface EditEntry {
  scan: ScanResult;
  updates: UpdateResult;
  note: string;
  review: Review;
  reviewNote: string;
}

export const REVIEW_OPTIONS: { value: Review; label: string }[] = [
  { value: 'none', label: 'Keine Bearbeitung nötig' },
  { value: 'open', label: 'Braucht Aufmerksamkeit' },
  { value: 'resolved', label: 'Erledigt' },
];

/** What is wrong with an edit before the service says it (the same rules), or null. */
export function editProblem(e: EditEntry): string | null {
  const attention = needsAttention(e.scan, e.updates);
  if (attention && e.review === 'none') {
    return 'Bei einer Bedrohung oder einem Problem muss der Stand „braucht Aufmerksamkeit“ oder „erledigt“ sein.';
  }
  if (e.review === 'open' && !attention && !e.reviewNote.trim()) {
    return 'Bitte kurz beschreiben, was aufgefallen ist.';
  }
  if (e.note.trim().length > 1000 || e.reviewNote.trim().length > 1000) {
    return 'Eine Notiz ist zu lang (höchstens 1000 Zeichen).';
  }
  return null;
}

/** What the person confirms: the answers (the default is "all fine"), the note and the two screenshots (a new file or one that is already stored). */
export interface Confirmation {
  scan: ScanResult;
  updates: UpdateResult;
  note: string;
  scanImageId: string;
  updatesImageId: string;
}

@Injectable({ providedIn: 'root' })
export class ItCheckApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  private url(path: string): string {
    return this.config.url('portal', `/api/it-checks${path}`);
  }

  private get<T>(path: string): Promise<T> {
    return firstValueFrom(this.http.get<Envelope<T>>(this.url(path)).pipe(map((a) => a.data)));
  }

  // ---------------------------------------------------------------- the person
  mine(): Promise<MyItCheck> {
    return this.get<MyItCheck>('/me');
  }

  /** Uploads a screenshot and answers its id. */
  async uploadScreenshot(file: File): Promise<string> {
    const form = new FormData();
    form.append('file', file, file.name);
    return (await firstValueFrom(this.http.post<Envelope<{ id: string }>>(this.url('/screenshots'), form).pipe(map((a) => a.data)))).id;
  }

  confirm(c: Confirmation): Promise<ItCheck> {
    return firstValueFrom(this.http.put<Envelope<ItCheck>>(this.url('/me'), { scan: c.scan, updates: c.updates, note: c.note.trim() || null, scanImageId: c.scanImageId, updatesImageId: c.updatesImageId }).pipe(map((a) => a.data)));
  }

  /** A screenshot (the request carries the sign-in, so it is loaded here and handed to the browser). */
  image(id: string): Promise<Blob> {
    return firstValueFrom(this.http.get(this.url(`/images/${id}`), { responseType: 'blob' }));
  }

  // ---------------------------------------------------------------- the IT
  overview(month: string): Promise<Overview> {
    return this.get<Overview>(`/overview?month=${month}`);
  }

  /** The statistic of a month: who confirmed and who did not, without any result. */
  statistics(month: string): Promise<ItCheckStatistics> {
    return this.get<ItCheckStatistics>(`/statistics?month=${month}`);
  }

  review(id: string, note: string): Promise<ItCheck> {
    return firstValueFrom(this.http.post<Envelope<ItCheck>>(this.url(`/${id}/review`), { note: note.trim() || null }).pipe(map((a) => a.data)));
  }

  /** The IT changes an entry in any direction: the results and the note of the person and its own state with a note. */
  edit(id: string, e: EditEntry): Promise<ItCheck> {
    return firstValueFrom(
      this.http.put<Envelope<ItCheck>>(this.url(`/${id}`), { scan: e.scan, updates: e.updates, note: e.note.trim() || null, review: e.review, reviewNote: e.reviewNote.trim() || null }).pipe(map((a) => a.data)),
    );
  }

  settings(): Promise<Settings> {
    return this.get<Settings>('/settings');
  }

  saveSettings(s: Settings): Promise<Settings> {
    return firstValueFrom(this.http.put<Envelope<Settings>>(this.url('/settings'), s).pipe(map((a) => a.data)));
  }

  report(month: string): Promise<Blob> {
    return firstValueFrom(this.http.get(this.url(`/report?month=${month}`), { responseType: 'blob' }));
  }
}

// ---------------------------------------------------------------- texts and checks for the screens

export const SCAN_OPTIONS: { value: ScanResult; label: string; hint: string }[] = [
  { value: 'clean', label: 'Durchgeführt, keine Bedrohung gefunden', hint: 'Alles in Ordnung' },
  { value: 'threatfound', label: 'Durchgeführt, Bedrohung gefunden', hint: 'Das braucht Aufmerksamkeit' },
];

export const UPDATE_OPTIONS: { value: UpdateResult; label: string; hint: string }[] = [
  { value: 'uptodate', label: 'Alles aktualisiert, keine Fehler', hint: 'Alles in Ordnung' },
  { value: 'problems', label: 'Durchgeführt, aber es gab Fehler oder Probleme', hint: 'Das braucht Aufmerksamkeit' },
];

export const STATE_LABELS: Record<RowState, string> = {
  open: 'Offen',
  overdue: 'Überfällig',
  done: 'Bestätigt',
  attention: 'Braucht Aufmerksamkeit',
  resolved: 'Erledigt von der IT',
};

export const scanLabel = (s: ScanResult | null): string => (s === 'threatfound' ? 'Bedrohung gefunden' : s === 'clean' ? 'Keine Bedrohung' : '–');

export const updateLabel = (u: UpdateResult | null): string => (u === 'problems' ? 'Fehler / Probleme' : u === 'uptodate' ? 'Alles aktuell' : '–');

export const needsAttention = (scan: ScanResult, updates: UpdateResult): boolean => scan === 'threatfound' || updates === 'problems';

export function formatDate(iso: string | null): string {
  if (!iso) {
    return '';
  }
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(iso);
  return m ? `${m[3]}.${m[2]}.${m[1]}` : iso;
}

const MONTHS = ['Januar', 'Februar', 'März', 'April', 'Mai', 'Juni', 'Juli', 'August', 'September', 'Oktober', 'November', 'Dezember'];

/** "2026-10" as "Oktober 2026". */
export function monthName(month: string): string {
  const [y, m] = month.split('-').map(Number);
  return `${MONTHS[m - 1]} ${y}`;
}

/** The month before or after (`delta` -1 or 1) a "2026-10" style month. */
export function shiftMonth(month: string, delta: number): string {
  const [y, m] = month.split('-').map(Number);
  const d = new Date(Date.UTC(y, m - 1 + delta, 1));
  return `${d.getUTCFullYear()}-${String(d.getUTCMonth() + 1).padStart(2, '0')}`;
}

export const currentMonth = (now: Date = new Date()): string => `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}`;

/** What is wrong with a confirmation before the service says it (the same rules), or null. */
export function confirmationProblem(scan: ScanResult, updates: UpdateResult, note: string, hasScanImage: boolean, hasUpdatesImage: boolean): string | null {
  if (!hasScanImage) {
    return 'Bitte einen Screenshot vom Ergebnis des Virenscans hochladen.';
  }
  if (!hasUpdatesImage) {
    return 'Bitte einen Screenshot vom Stand der Updates hochladen.';
  }
  if (needsAttention(scan, updates) && !note.trim()) {
    return 'Bitte kurz beschreiben, was aufgefallen ist, damit die IT sich darum kümmern kann.';
  }
  if (note.trim().length > 1000) {
    return 'Die Notiz ist zu lang (höchstens 1000 Zeichen).';
  }
  return null;
}

/** Whether a file is a picture we accept (PNG, JPEG, WebP, up to 5 MB); the service checks the content again. */
export function imageProblem(file: { type: string; size: number }): string | null {
  if (!['image/png', 'image/jpeg', 'image/webp'].includes(file.type)) {
    return 'Bitte ein Bild im Format PNG, JPEG oder WebP wählen.';
  }
  return file.size > 5 * 1024 * 1024 ? 'Das Bild ist zu groß (höchstens 5 MB).' : null;
}

/** Opens an image in a new tab (the object URL lives for a minute, long enough for the tab to load it). */
export function openImage(blob: Blob): void {
  const url = URL.createObjectURL(blob);
  window.open(url, '_blank', 'noopener');
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}

/** Hands a file the person asked for to the browser as a download. */
export function saveBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  link.click();
  URL.revokeObjectURL(url);
}
