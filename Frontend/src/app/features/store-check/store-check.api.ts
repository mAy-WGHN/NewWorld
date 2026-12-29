import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom, map } from 'rxjs';
import { ConfigService } from '../../core/config';

interface Envelope<T> {
  success: boolean;
  data: T;
}

export type StoreType = 'vaping' | 'kiosk' | 'mixed';
export type Rating = 'ok' | 'warn' | 'bad' | 'na';

export interface CheckItem {
  key: string;
  text: string;
  photo: boolean;
}

export interface Section {
  key: string;
  title: string;
  scope: 'all' | 'shop' | 'vaping';
  hint: string | null;
  items: CheckItem[];
}

export interface FigureKind {
  key: string;
  label: string;
}

export interface Store {
  id: string;
  number: string;
  name: string;
}

export interface Form {
  today: string;
  stores: Store[];
  sections: Section[];
  figures: FigureKind[];
}

export interface Measure {
  action: string | null;
  owner: string | null;
  due: string | null;
  success: string | null;
}

export interface Figure {
  key: string;
  current: number | null;
  previous: number | null;
}

export interface Content {
  contact: string | null;
  answers: Record<string, Rating>;
  itemNotes: Record<string, string>;
  sectionNotes: Record<string, string>;
  currentPeriod: string | null;
  comparisonPeriod: string | null;
  figures: Figure[];
  strengths: string | null;
  improvements: string | null;
  measures: Measure[];
  followUp: string | null;
}

export interface ListItem {
  id: string;
  storeId: string;
  storeNumber: string;
  storeName: string;
  type: StoreType;
  visitDate: string;
  status: 'draft' | 'completed';
  auditor: string | null;
  rated: number;
  total: number;
  ok: number;
  warn: number;
  bad: number;
}

export interface Photo {
  id: string;
  itemKey: string;
}

export interface StoreCheck {
  id: string;
  storeId: string;
  storeNumber: string;
  storeName: string;
  type: StoreType;
  visitDate: string;
  status: 'draft' | 'completed';
  auditor: string | null;
  version: number;
  canEdit: boolean;
  completedAt: string | null;
  content: Content;
  photos: Photo[];
  /** The points of the version this check was started with. */
  sections: Section[];
}

export interface Template {
  version: number;
  sections: Section[];
  changedAt: string | null;
  changedBy: string | null;
}

/** A section while it is maintained; without a key it (or a point) is new and gets one from the service. */
export interface SectionDraft {
  key: string | null;
  title: string;
  scope: Section['scope'];
  hint: string | null;
  items: { key: string | null; text: string; photo: boolean }[];
}

export interface StoreStatistic {
  storeId: string;
  number: string;
  name: string;
  checks: number;
  lastVisit: string | null;
  lastPercent: number | null;
  percent: number | null;
  warn: number;
  bad: number;
  /** The points rated "Handlungsbedarf", newest visit first. */
  findings: { visitDate: string; section: string; text: string }[];
}

export interface Statistics {
  from: string;
  to: string;
  checks: number;
  visitedStores: number;
  percent: number | null;
  warn: number;
  bad: number;
  stores: StoreStatistic[];
  sections: { key: string; title: string; percent: number | null; warn: number; bad: number }[];
  points: { key: string; text: string; section: string; ok: number; warn: number; bad: number }[];
  months: { month: string; checks: number; percent: number | null }[];
}

@Injectable({ providedIn: 'root' })
export class StoreCheckApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  private url(path = ''): string {
    return this.config.url('portal', `/api/store-checks${path}`);
  }

  private get<T>(path = ''): Promise<T> {
    return firstValueFrom(this.http.get<Envelope<T>>(this.url(path)).pipe(map((a) => a.data)));
  }

  template(): Promise<Template> {
    return this.get<Template>('/template');
  }

  saveTemplate(version: number, sections: SectionDraft[]): Promise<Template> {
    return firstValueFrom(
      this.http
        .put<Envelope<Template>>(this.url('/template'), { version, sections })
        .pipe(map((a) => a.data)),
    );
  }

  statistics(from: string, to: string): Promise<Statistics> {
    const query = new URLSearchParams();
    if (from) query.set('from', from);
    if (to) query.set('to', to);
    const text = query.toString();
    return this.get<Statistics>(`/statistics${text ? `?${text}` : ''}`);
  }

  form(): Promise<Form> {
    return this.get<Form>('/form');
  }

  list(): Promise<ListItem[]> {
    return this.get<ListItem[]>();
  }

  load(id: string): Promise<StoreCheck> {
    return this.get<StoreCheck>(`/${id}`);
  }

  create(storeId: string, type: StoreType, visitDate: string): Promise<StoreCheck> {
    return firstValueFrom(
      this.http
        .post<Envelope<StoreCheck>>(this.url(), { storeId, type, visitDate })
        .pipe(map((a) => a.data)),
    );
  }

  save(
    id: string,
    version: number,
    type: StoreType,
    visitDate: string,
    content: Content,
  ): Promise<StoreCheck> {
    return firstValueFrom(
      this.http
        .put<Envelope<StoreCheck>>(this.url(`/${id}`), { version, type, visitDate, content })
        .pipe(map((a) => a.data)),
    );
  }

  complete(id: string, version: number): Promise<StoreCheck> {
    return firstValueFrom(
      this.http
        .post<Envelope<StoreCheck>>(this.url(`/${id}/complete`), { version })
        .pipe(map((a) => a.data)),
    );
  }

  async remove(id: string): Promise<void> {
    await firstValueFrom(this.http.delete(this.url(`/${id}`)));
  }

  async addPhoto(id: string, itemKey: string, file: Blob, name: string): Promise<string> {
    const form = new FormData();
    form.append('file', file, name);
    return (
      await firstValueFrom(
        this.http
          .post<Envelope<{ id: string }>>(
            this.url(`/${id}/photos?itemKey=${encodeURIComponent(itemKey)}`),
            form,
          )
          .pipe(map((a) => a.data)),
      )
    ).id;
  }

  /** The photo (the request carries the sign-in, so it is loaded here and handed to the browser). */
  photo(id: string, photoId: string): Promise<Blob> {
    return firstValueFrom(
      this.http.get(this.url(`/${id}/photos/${photoId}`), { responseType: 'blob' }),
    );
  }

  async removePhoto(id: string, photoId: string): Promise<void> {
    await firstValueFrom(this.http.delete(this.url(`/${id}/photos/${photoId}`)));
  }
}

// ---------------------------------------------------------------- texts and helpers of the screens

export const TYPE_OPTIONS: { value: StoreType; label: string }[] = [
  { value: 'vaping', label: 'Samurai Vaping' },
  { value: 'kiosk', label: 'Kiosk' },
  { value: 'mixed', label: 'Kombinierte Filiale' },
];

export const RATINGS: { value: Rating; label: string; mark: string }[] = [
  { value: 'ok', label: 'Erfüllt', mark: '✓' },
  { value: 'warn', label: 'Verbesserungsbedarf', mark: '△' },
  { value: 'bad', label: 'Handlungsbedarf', mark: '!' },
  { value: 'na', label: 'Nicht relevant', mark: '–' },
];

export const typeLabel = (type: StoreType): string =>
  TYPE_OPTIONS.find((o) => o.value === type)?.label ?? type;

export const ratingLabel = (rating: Rating | undefined): string =>
  RATINGS.find((r) => r.value === rating)?.label ?? 'Offen';

/** The sections a store type gets (the same rule as the service). */
export function sectionsFor(sections: Section[], type: StoreType): Section[] {
  return sections.filter(
    (s) => s.scope === 'all' || (s.scope === 'vaping') === (type === 'vaping'),
  );
}

export interface Progress {
  total: number;
  rated: number;
  ok: number;
  warn: number;
  bad: number;
}

export function progress(sections: Section[], answers: Record<string, Rating>): Progress {
  const items = sections.flatMap((s) => s.items);
  const given = items.map((i) => answers[i.key]).filter((a) => !!a);
  const count = (r: Rating) => given.filter((a) => a === r).length;
  return {
    total: items.length,
    rated: given.length,
    ok: count('ok'),
    warn: count('warn'),
    bad: count('bad'),
  };
}

export function formatDate(value: string | null | undefined): string {
  return value ? value.slice(0, 10).split('-').reverse().join('.') : '—';
}

export function emptyContent(): Content {
  return {
    contact: null,
    answers: {},
    itemNotes: {},
    sectionNotes: {},
    currentPeriod: null,
    comparisonPeriod: null,
    figures: [],
    strengths: null,
    improvements: null,
    measures: [],
    followUp: null,
  };
}

/** The report as plain text, for copying into a mail. */
export function reportText(check: StoreCheck, sections: Section[], figures: FigureKind[]): string {
  const c = check.content;
  const shown = sectionsFor(sections, check.type);
  const p = progress(shown, c.answers);
  const lines = [
    'FILIALCHECK',
    `Filiale: ${check.storeNumber} ${check.storeName}`,
    `Typ: ${typeLabel(check.type)}`,
    `Datum: ${formatDate(check.visitDate)}`,
    `Prüfer: ${check.auditor ?? '—'}`,
    `Ansprechpartner: ${c.contact || '—'}`,
    '',
    `Bewertet: ${p.rated} von ${p.total}`,
    `Erfüllt: ${p.ok} | Verbesserungsbedarf: ${p.warn} | Handlungsbedarf: ${p.bad}`,
  ];
  for (const s of shown) {
    lines.push('', s.title.toUpperCase());
    for (const i of s.items) {
      lines.push(`[${ratingLabel(c.answers[i.key])}] ${i.text}`);
      if (c.itemNotes[i.key]?.trim())
        lines.push(`  Info zur Nacharbeitung: ${c.itemNotes[i.key].trim()}`);
    }
    if (c.sectionNotes[s.key]?.trim())
      lines.push(`Allgemeine Anmerkung: ${c.sectionNotes[s.key].trim()}`);
  }
  if (check.type !== 'vaping') {
    lines.push(
      '',
      'KENNZAHLEN · KIOSKSORTIMENT',
      `Aktuell: ${c.currentPeriod || '—'} | Vergleich: ${c.comparisonPeriod || '—'}`,
    );
    for (const f of figures) {
      const value = c.figures.find((v) => v.key === f.key);
      lines.push(`${f.label}: ${value?.current ?? '—'} | Vergleich: ${value?.previous ?? '—'}`);
    }
  }
  lines.push(
    '',
    'STÄRKEN',
    c.strengths || '—',
    '',
    'SOFORT VERBESSERN',
    c.improvements || '—',
    '',
    'MASSNAHMEN',
  );
  [0, 1, 2].forEach((n) => {
    const m = c.measures[n];
    lines.push(
      `${n + 1}. ${m?.action || 'Nicht festgelegt'}`,
      `Verantwortlich: ${m?.owner || '—'} | Termin: ${formatDate(m?.due)}`,
      `Erfolg erkennbar an: ${m?.success || '—'}`,
    );
  });
  lines.push('', `Nachkontrolle: ${formatDate(c.followUp)}`);
  return lines.join('\n');
}

/** Makes a photo from a phone small enough to upload (longest side 1600, JPEG). Falls back to the original where the browser cannot draw. */
export async function shrinkPhoto(file: File): Promise<Blob> {
  if (file.size <= 1024 * 1024 || typeof createImageBitmap !== 'function') return file;
  try {
    const bitmap = await createImageBitmap(file);
    const scale = Math.min(1, 1600 / Math.max(bitmap.width, bitmap.height));
    const canvas = document.createElement('canvas');
    canvas.width = Math.max(1, Math.round(bitmap.width * scale));
    canvas.height = Math.max(1, Math.round(bitmap.height * scale));
    const context = canvas.getContext('2d');
    if (!context) return file;
    context.fillStyle = '#fff';
    context.fillRect(0, 0, canvas.width, canvas.height);
    context.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
    return await new Promise<Blob>((resolve) =>
      canvas.toBlob((b) => resolve(b ?? file), 'image/jpeg', 0.82),
    );
  } catch {
    return file;
  }
}
