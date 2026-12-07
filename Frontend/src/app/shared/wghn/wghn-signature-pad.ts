import { Component, ElementRef, input, output, signal, viewChild } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';

/**
 * A field to sign in with the mouse, a pen or a finger ("Unterschrift"). `signed` hands the drawing over as a PNG data URL when a stroke ends, and `null` after
 * "Löschen" (nothing is drawn any more). The page decides what the signature is for; the service checks the image again. The canvas takes no scrolling
 * gestures (`touch-action: none`), so a finger draws instead of moving the page. The drawing is transparent, dark on light as well as light on dark is up to
 * the page that shows it (it is stored as drawn).
 */
@Component({
  selector: 'wghn-signature-pad',
  imports: [MatButtonModule],
  host: { class: 'block' },
  template: `
    <div class="flex flex-col gap-2">
      <canvas
        #canvas
        class="w-full cursor-crosshair rounded-xl border border-outline bg-white"
        style="touch-action: none; aspect-ratio: 3 / 1"
        width="900"
        height="300"
        role="img"
        [attr.aria-label]="label()"
        [attr.data-testid]="testId()"
        (pointerdown)="down($event)"
        (pointermove)="move($event)"
        (pointerup)="up($event)"
        (pointercancel)="up($event)"
        (pointerleave)="up($event)"
      ></canvas>
      <div class="flex flex-wrap items-center justify-between gap-2">
        <small class="text-on-surface-variant" data-testid="pad-hint">{{ hasInk() ? 'Unterschrift erfasst.' : hint() }}</small>
        <button mat-stroked-button type="button" data-action="clear-signature" [disabled]="disabled() || !hasInk()" (click)="clear()">Löschen</button>
      </div>
    </div>
  `,
})
export class WghnSignaturePad {
  readonly label = input('Feld für die Unterschrift');
  readonly hint = input('Bitte hier mit Maus oder Finger unterschreiben.');
  readonly testId = input('signature-pad');
  readonly disabled = input(false);
  /** The PNG as a data URL after each stroke, `null` after "Löschen". */
  readonly signed = output<string | null>();

  protected readonly hasInk = signal(false);
  private readonly canvas = viewChild.required<ElementRef<HTMLCanvasElement>>('canvas');
  private drawing = false;
  private last: { x: number; y: number } | null = null;

  protected down(event: PointerEvent): void {
    if (this.disabled()) {
      return;
    }
    event.preventDefault();
    (event.target as Element | null)?.setPointerCapture?.(event.pointerId);
    this.drawing = true;
    this.last = this.point(event);
    // a tap leaves a dot
    this.line(this.last, this.last);
    this.hasInk.set(true);
  }

  protected move(event: PointerEvent): void {
    if (!this.drawing || !this.last) {
      return;
    }
    event.preventDefault();
    const next = this.point(event);
    this.line(this.last, next);
    this.last = next;
  }

  protected up(event: PointerEvent): void {
    if (!this.drawing) {
      return;
    }
    this.drawing = false;
    this.last = null;
    event.preventDefault();
    const url = this.canvas().nativeElement.toDataURL?.('image/png');
    this.signed.emit(url ? url : null);
  }

  clear(): void {
    const el = this.canvas().nativeElement;
    el.getContext?.('2d')?.clearRect(0, 0, el.width, el.height);
    this.drawing = false;
    this.last = null;
    this.hasInk.set(false);
    this.signed.emit(null);
  }

  /** The point of the pointer in the pixels of the canvas (it is shown smaller or larger than it is drawn). */
  private point(event: PointerEvent): { x: number; y: number } {
    const el = this.canvas().nativeElement;
    const rect = el.getBoundingClientRect();
    const width = rect.width || el.width;
    const height = rect.height || el.height;
    return { x: ((event.clientX - rect.left) / width) * el.width, y: ((event.clientY - rect.top) / height) * el.height };
  }

  private line(from: { x: number; y: number }, to: { x: number; y: number }): void {
    const ctx = this.canvas().nativeElement.getContext?.('2d');
    if (!ctx) {
      return;
    }
    ctx.lineWidth = 4;
    ctx.lineCap = 'round';
    ctx.lineJoin = 'round';
    ctx.strokeStyle = '#111111';
    ctx.beginPath();
    ctx.moveTo(from.x, from.y);
    ctx.lineTo(to.x, to.y);
    ctx.stroke();
  }
}
