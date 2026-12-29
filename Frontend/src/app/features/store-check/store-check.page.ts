import { NgTemplateOutlet } from '@angular/common';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import {
  Content,
  Form,
  ListItem,
  Measure,
  RATINGS,
  Rating,
  Section,
  StoreCheck,
  StoreCheckApi,
  StoreType,
  TYPE_OPTIONS,
  emptyContent,
  formatDate,
  progress,
  ratingLabel,
  reportText,
  sectionsFor,
  shrinkPhoto,
  typeLabel,
} from './store-check.api';

const AUTOSAVE_MS = 1200;
const MAX_PHOTOS = 3;

/**
 * "Filialcheck" (decision 70): the visit of a store with its checklist. A draft saves itself while it is filled in; completing it makes it final. The report shows
 * everything with the photos and prints (or saves as PDF) through the browser. The screen guides, the service checks everything again.
 */
@Component({
  selector: 'app-store-check',
  imports: [...PAGE_UI, NgTemplateOutlet],
  templateUrl: './store-check.page.html',
  styleUrl: './store-check.page.scss',
})
export class StoreCheckPage {
  private readonly api = inject(StoreCheckApi);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly form = signal<Form | null>(null);
  protected readonly checks = signal<ListItem[]>([]);
  protected readonly check = signal<StoreCheck | null>(null);
  protected readonly view = signal<'list' | 'edit' | 'report'>('list');
  protected readonly confirmDelete = signal(false);
  protected readonly confirmComplete = signal(false);
  /** What is said about saving: nothing, "wird gespeichert", "gespeichert". */
  protected readonly saveState = signal<'' | 'saving' | 'saved' | 'failed'>('');
  /** Object URLs of the photos, by photo id. */
  protected readonly images = signal<Record<string, string>>({});

  protected readonly newStore = signal('');
  protected readonly newType = signal<StoreType>('vaping');
  protected readonly newDate = signal('');

  protected readonly typeOptions = TYPE_OPTIONS;
  protected readonly ratings = RATINGS;
  protected readonly ratingLabel = ratingLabel;
  protected readonly typeLabel = typeLabel;
  protected readonly formatDate = formatDate;
  protected readonly measureSlots = [0, 1, 2];

  protected readonly sections = computed(() => {
    const check = this.check();
    return check ? sectionsFor(check.sections, check.type) : [];
  });
  protected readonly progress = computed(() =>
    progress(this.sections(), this.check()?.content.answers ?? {}),
  );

  private dirty = false;
  private timer: ReturnType<typeof setTimeout> | null = null;
  private saving: Promise<boolean> = Promise.resolve(true);

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      void this.flush();
      Object.values(this.images()).forEach((url) => URL.revokeObjectURL(url));
    });
    void this.action.run(async () => {
      const form = await this.api.form();
      this.form.set(form);
      this.newDate.set(form.today);
      this.newStore.set(form.stores.length === 1 ? form.stores[0].id : '');
      this.checks.set(await this.api.list());
    });
  }

  // ---------------------------------------------------------------- list

  protected async start(): Promise<void> {
    if (!this.newStore() || !this.newDate()) {
      this.action.error.set('Bitte Filiale und Besuchsdatum wählen.');
      return;
    }
    await this.action.run(async () =>
      this.show(await this.api.create(this.newStore(), this.newType(), this.newDate()), 'edit'),
    );
  }

  protected async open(row: ListItem): Promise<void> {
    await this.action.run(async () => {
      const check = await this.api.load(row.id);
      await this.show(check, check.canEdit ? 'edit' : 'report');
    });
  }

  protected async back(): Promise<void> {
    if (!(await this.flush())) return;
    this.check.set(null);
    this.view.set('list');
    this.confirmDelete.set(false);
    this.confirmComplete.set(false);
    await this.action.run(async () => this.checks.set(await this.api.list()));
  }

  private async show(check: StoreCheck, view: 'edit' | 'report'): Promise<void> {
    const content = { ...emptyContent(), ...check.content };
    this.check.set({ ...check, content });
    this.view.set(view);
    this.saveState.set('');
    this.dirty = false;
    for (const photo of check.photos) await this.loadImage(check.id, photo.id);
  }

  private async loadImage(checkId: string, photoId: string): Promise<void> {
    if (this.images()[photoId]) return;
    const url = URL.createObjectURL(await this.api.photo(checkId, photoId));
    this.images.update((m) => ({ ...m, [photoId]: url }));
  }

  // ---------------------------------------------------------------- editing

  private change(patch: Partial<StoreCheck>): void {
    const check = this.check();
    if (!check) return;
    this.check.set({ ...check, ...patch });
    this.dirty = true;
    this.saveState.set('');
    if (this.timer) clearTimeout(this.timer);
    this.timer = setTimeout(() => void this.flush(), AUTOSAVE_MS);
  }

  protected setContent(patch: Partial<Content>): void {
    this.change({ content: { ...this.check()!.content, ...patch } });
  }

  protected value(event: Event): string {
    return (event.target as HTMLInputElement).value;
  }

  protected setType(event: Event): void {
    this.change({ type: this.value(event) as StoreType });
  }

  protected setVisitDate(event: Event): void {
    const date = this.value(event);
    if (date) this.change({ visitDate: date });
  }

  protected setText(
    field:
      'contact' | 'currentPeriod' | 'comparisonPeriod' | 'strengths' | 'improvements' | 'followUp',
    event: Event,
  ): void {
    this.setContent({ [field]: this.value(event) || null } as Partial<Content>);
  }

  /** A second click on the chosen rating takes it back. */
  protected rate(key: string, rating: Rating): void {
    const answers = { ...this.check()!.content.answers };
    if (answers[key] === rating) delete answers[key];
    else answers[key] = rating;
    this.setContent({ answers });
  }

  protected setNote(map: 'itemNotes' | 'sectionNotes', key: string, event: Event): void {
    const notes = { ...this.check()!.content[map] };
    const text = this.value(event);
    if (text) notes[key] = text;
    else delete notes[key];
    this.setContent({ [map]: notes } as Partial<Content>);
  }

  protected ratedIn(section: Section): number {
    return section.items.filter((i) => this.check()!.content.answers[i.key]).length;
  }

  protected figure(key: string, which: 'current' | 'previous'): number | null {
    return this.check()!.content.figures.find((f) => f.key === key)?.[which] ?? null;
  }

  protected setFigure(key: string, which: 'current' | 'previous', event: Event): void {
    const text = this.value(event);
    const number = text === '' ? null : Math.max(0, Number(text));
    const figures = this.check()!.content.figures;
    const old = figures.find((f) => f.key === key) ?? { key, current: null, previous: null };
    const next = { ...old, [which]: number !== null && Number.isFinite(number) ? number : null };
    this.setContent({ figures: [...figures.filter((f) => f.key !== key), next] });
  }

  protected measure(index: number): Measure {
    return (
      this.check()!.content.measures[index] ?? {
        action: null,
        owner: null,
        due: null,
        success: null,
      }
    );
  }

  protected setMeasure(index: number, field: keyof Measure, event: Event): void {
    const measures = this.measureSlots.map((i) => this.measure(i));
    measures[index] = { ...measures[index], [field]: this.value(event) || null };
    // empty measures at the end are not stored
    while (measures.length && Object.values(measures[measures.length - 1]).every((v) => !v))
      measures.pop();
    this.setContent({ measures });
  }

  // ---------------------------------------------------------------- saving

  /** Saves what has changed; saves run one after the other so that each uses the version of the one before. */
  protected flush(): Promise<boolean> {
    if (this.timer) clearTimeout(this.timer);
    this.timer = null;
    this.saving = this.saving.then(() => this.save());
    return this.saving;
  }

  private async save(): Promise<boolean> {
    const check = this.check();
    if (!check || !this.dirty) return true;
    this.dirty = false;
    this.saveState.set('saving');
    try {
      const saved = await this.api.save(
        check.id,
        check.version,
        check.type,
        check.visitDate,
        check.content,
      );
      const current = this.check();
      if (current?.id === saved.id) this.check.set({ ...current, version: saved.version });
      this.saveState.set(this.dirty ? '' : 'saved');
      return true;
    } catch (error) {
      this.dirty = true;
      this.saveState.set('failed');
      await this.action.run(() => Promise.reject(error));
      return false;
    }
  }

  protected async complete(): Promise<void> {
    this.confirmComplete.set(false);
    if (!(await this.flush())) return;
    const check = this.check()!;
    await this.action.run(
      async () => this.show(await this.api.complete(check.id, check.version), 'report'),
      'Der Filialcheck ist abgeschlossen.',
    );
  }

  protected async remove(): Promise<void> {
    if (this.timer) clearTimeout(this.timer);
    await this.saving;
    this.dirty = false;
    const id = this.check()!.id;
    if (await this.action.run(() => this.api.remove(id), 'Der Entwurf wurde gelöscht.')) {
      this.check.set(null);
      this.view.set('list');
      this.confirmDelete.set(false);
      this.checks.set(await this.api.list());
    }
  }

  // ---------------------------------------------------------------- photos

  protected photosOf(key: string): { id: string }[] {
    return this.check()!.photos.filter((p) => p.itemKey === key);
  }

  protected canAddPhoto(key: string): boolean {
    return this.photosOf(key).length < MAX_PHOTOS;
  }

  protected async addPhoto(key: string, event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    const id = this.check()!.id;
    await this.action.run(async () => {
      const blob = await shrinkPhoto(file);
      const photoId = await this.api.addPhoto(
        id,
        key,
        blob,
        blob === file ? file.name : 'foto.jpg',
      );
      this.images.update((m) => ({ ...m, [photoId]: URL.createObjectURL(blob) }));
      const check = this.check()!;
      this.check.set({ ...check, photos: [...check.photos, { id: photoId, itemKey: key }] });
    });
  }

  protected async removePhoto(photoId: string): Promise<void> {
    const id = this.check()!.id;
    await this.action.run(async () => {
      await this.api.removePhoto(id, photoId);
      const check = this.check()!;
      this.check.set({ ...check, photos: check.photos.filter((p) => p.id !== photoId) });
    });
  }

  // ---------------------------------------------------------------- report

  protected async showReport(): Promise<void> {
    if (await this.flush()) this.view.set('report');
  }

  protected print(): void {
    window.print();
  }

  protected async copy(): Promise<void> {
    const text = reportText(this.check()!, this.check()!.sections, this.form()!.figures);
    await this.action.run(() => navigator.clipboard.writeText(text), 'Bericht kopiert.');
  }
}
