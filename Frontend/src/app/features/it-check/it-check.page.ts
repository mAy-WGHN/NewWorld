import { Component, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { WghnFileDrop } from '../../shared/wghn/wghn-file-drop';
import {
  Confirmation,
  ItCheck,
  ItCheckApi,
  MyItCheck,
  SCAN_OPTIONS,
  ScanResult,
  UPDATE_OPTIONS,
  UpdateResult,
  confirmationProblem,
  formatDate,
  imageProblem,
  needsAttention,
  openImage,
  scanLabel,
  updateLabel,
} from './it-check.api';

/**
 * "Sicherheitscheck": once a month the people of the Head Office confirm that they ran a complete virus scan and the updates of software, operating system and drivers,
 * whether anything was found, with two screenshots. Both questions are single choice and "all fine" is selected from the start; "needs attention" asks for a short note and
 * tells the IT. The confirmation can be corrected in the same month. The screen guides, the service checks everything again.
 */
@Component({
  selector: 'app-it-check',
  imports: [...PAGE_UI, WghnFileDrop],
  templateUrl: './it-check.page.html',
})
export class ItCheckPage {
  private readonly api = inject(ItCheckApi);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;
  protected readonly info = signal<MyItCheck | null>(null);
  protected readonly editing = signal(false);

  // the form: the answers are "all fine" until the person chooses otherwise
  protected readonly scan = signal<ScanResult>('clean');
  protected readonly updates = signal<UpdateResult>('uptodate');
  protected readonly note = signal('');
  protected readonly scanFile = signal<File | null>(null);
  protected readonly updatesFile = signal<File | null>(null);
  /** The screenshots of an existing confirmation that are kept when no new file is chosen. */
  private readonly keptScan = signal<string | null>(null);
  private readonly keptUpdates = signal<string | null>(null);

  protected readonly scanOptions = SCAN_OPTIONS;
  protected readonly updateOptions = UPDATE_OPTIONS;
  protected readonly attention = computed(() => needsAttention(this.scan(), this.updates()));
  protected readonly hasScanImage = computed(() => this.scanFile() !== null || this.keptScan() !== null);
  protected readonly hasUpdatesImage = computed(() => this.updatesFile() !== null || this.keptUpdates() !== null);

  protected readonly scanLabel = scanLabel;
  protected readonly updateLabel = updateLabel;
  protected readonly formatDate = formatDate;

  constructor() {
    void this.reload();
  }

  private async reload(): Promise<void> {
    await this.action.run(async () => {
      const info = await this.api.mine();
      this.info.set(info);
      this.editing.set(info.check === null);
      this.resetForm(null);
    });
  }

  /** The form with "all fine" chosen; for a correction it starts with what was confirmed (and keeps its screenshots). */
  private resetForm(check: ItCheck | null): void {
    this.scan.set(check?.scan ?? 'clean');
    this.updates.set(check?.updates ?? 'uptodate');
    this.note.set(check?.note ?? '');
    this.scanFile.set(null);
    this.updatesFile.set(null);
    this.keptScan.set(check?.scanImageId ?? null);
    this.keptUpdates.set(check?.updatesImageId ?? null);
  }

  protected correct(check: ItCheck): void {
    this.action.clear();
    this.resetForm(check);
    this.editing.set(true);
  }

  protected cancel(): void {
    this.action.clear();
    this.editing.set(false);
    this.resetForm(null);
  }

  protected chooseScan(value: ScanResult): void {
    this.scan.set(value);
  }

  protected chooseUpdates(value: UpdateResult): void {
    this.updates.set(value);
  }

  protected setNote(event: Event): void {
    this.note.set((event.target as HTMLTextAreaElement).value);
  }

  protected pick(which: 'scan' | 'updates', file: File): void {
    const problem = imageProblem(file);
    if (problem) {
      this.action.error.set(problem);
      return;
    }
    this.action.clear();
    (which === 'scan' ? this.scanFile : this.updatesFile).set(file);
  }

  protected clear(which: 'scan' | 'updates'): void {
    (which === 'scan' ? this.scanFile : this.updatesFile).set(null); // a stored screenshot of a correction stays
  }

  protected async openScreenshot(id: string): Promise<void> {
    await this.action.run(async () => openImage(await this.api.image(id)));
  }

  protected async submit(): Promise<void> {
    const problem = confirmationProblem(this.scan(), this.updates(), this.note(), this.hasScanImage(), this.hasUpdatesImage());
    if (problem) {
      this.action.error.set(problem);
      return;
    }
    const done = await this.action.run(async () => {
      const confirmation: Confirmation = {
        scan: this.scan(),
        updates: this.updates(),
        note: this.note(),
        scanImageId: this.scanFile() ? await this.api.uploadScreenshot(this.scanFile()!) : this.keptScan()!,
        updatesImageId: this.updatesFile() ? await this.api.uploadScreenshot(this.updatesFile()!) : this.keptUpdates()!,
      };
      await this.api.confirm(confirmation);
      this.info.set(await this.api.mine());
    }, this.attention() ? 'Danke, deine Bestätigung ist gespeichert. Die IT wurde informiert und meldet sich bei dir.' : 'Danke, deine Bestätigung ist gespeichert.');
    if (done) {
      this.editing.set(false);
      this.resetForm(null);
    }
  }
}
