import { Component, input, linkedSignal, output, signal } from '@angular/core';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatRadioModule } from '@angular/material/radio';
import { todayIso } from '../../core/dates';
import { PAGE_UI } from '../../shared/wghn/material';
import { WghnFileDrop } from '../../shared/wghn/wghn-file-drop';
import { CERTIFICATE_ACCEPT, SickNoteInput, SickNoteKind, validateCertificateFile, validateSickNote } from '../absences/absence-models';

/**
 * The form "Krankmeldung", the same on "Meine Krankmeldungen" and "Meine Abwesenheiten": first or follow-up certificate (a choice,
 * nothing is preselected), first and last day (the last day is mandatory), and the AU with it: a file to upload or the note that it is an
 * eAU (found in DATEV by the personnel department). Both can also be done later ("AU bearbeiten"), so neither is mandatory.
 * The page does the calls; this form only checks what it can and hands the input over.
 */
@Component({
  selector: 'app-sick-note-form',
  imports: [WghnFileDrop, MatCheckboxModule, MatRadioModule, ...PAGE_UI],
  templateUrl: './sick-note-form.html',
})
export class SickNoteForm {
  readonly busy = input(false);
  readonly submitted = output<SickNoteInput>();

  protected readonly kind = signal<SickNoteKind | null>(null);
  protected readonly from = signal(todayIso());
  /** The last day is the first day until the person picks a later one; a later one stays as long as it is not before the first day. */
  protected readonly to = linkedSignal<string, string>({
    source: this.from,
    computation: (from, previous) => (previous && previous.value !== previous.source && previous.value >= from ? previous.value : from),
  });
  protected readonly electronic = signal(false);
  protected readonly file = signal<File | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly accept = CERTIFICATE_ACCEPT;

  protected set(target: { set(value: string): void }, event: Event): void {
    target.set((event.target as HTMLInputElement).value);
  }

  protected setKind(kind: SickNoteKind): void {
    this.kind.set(kind);
    this.error.set(null);
  }

  /** A file and "eAU" exclude each other: the one that is chosen last wins. */
  protected chooseFile(file: File): void {
    const problem = validateCertificateFile(file);
    if (problem) {
      // Not an AU: the choice is dropped at once, so a wrong file never travels.
      this.file.set(null);
      this.error.set(problem);
      return;
    }
    this.error.set(null);
    this.file.set(file);
    this.electronic.set(false);
  }

  protected toggleElectronic(checked: boolean): void {
    this.electronic.set(checked);
    if (checked) {
      this.clearFile();
    }
  }

  protected clearFile(): void {
    this.file.set(null);
  }

  protected submit(event: Event): void {
    event.preventDefault();
    const input: SickNoteInput = { kind: this.kind(), from: this.from(), to: this.to(), electronic: this.electronic(), file: this.file() };
    const problem = validateSickNote(input);
    this.error.set(problem);
    if (!problem) {
      this.submitted.emit(input);
    }
  }

  /** Called by the page after the sick note was reported: the form is empty again. */
  reset(): void {
    this.kind.set(null);
    this.from.set(todayIso());
    this.to.set(todayIso());
    this.electronic.set(false);
    this.clearFile();
    this.error.set(null);
  }
}
