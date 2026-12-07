import { ComponentFixture, TestBed } from '@angular/core/testing';
import { WghnSignaturePad } from './wghn-signature-pad';

/** A pointer event of the kind the browser sends (jsdom has no PointerEvent): enough for position and capture. */
function pointer(type: string, x: number, y: number): Event {
  const event = new MouseEvent(type, { clientX: x, clientY: y, bubbles: true, cancelable: true });
  Object.assign(event, { pointerId: 1 });
  return event;
}

describe('WghnSignaturePad', () => {
  let fixture: ComponentFixture<WghnSignaturePad>;
  let root: HTMLElement;
  let canvas: HTMLCanvasElement;
  const emitted: (string | null)[] = [];
  const stroke = { moveTo: vi.fn(), lineTo: vi.fn(), stroke: vi.fn(), beginPath: vi.fn(), clearRect: vi.fn() };

  beforeEach(() => {
    emitted.length = 0;
    vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockReturnValue(stroke as unknown as CanvasRenderingContext2D);
    vi.spyOn(HTMLCanvasElement.prototype, 'toDataURL').mockReturnValue('data:image/png;base64,SIGNED');
    fixture = TestBed.createComponent(WghnSignaturePad);
    fixture.componentInstance.signed.subscribe((v) => emitted.push(v));
    root = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
    canvas = root.querySelector('canvas')!;
    canvas.setPointerCapture = vi.fn();
  });

  afterEach(() => vi.restoreAllMocks());

  it('starts empty, draws while the pointer is down and hands over the PNG at the end of a stroke', () => {
    expect(root.querySelector<HTMLButtonElement>('[data-action="clear-signature"]')!.disabled).toBe(true);

    canvas.dispatchEvent(pointer('pointerdown', 10, 10));
    canvas.dispatchEvent(pointer('pointermove', 40, 30));
    expect(stroke.lineTo).toHaveBeenCalled();
    expect(emitted).toEqual([]); // nothing before the stroke ends

    canvas.dispatchEvent(pointer('pointerup', 40, 30));
    expect(emitted).toEqual(['data:image/png;base64,SIGNED']);
    fixture.detectChanges();
    expect(root.querySelector('[data-testid="pad-hint"]')!.textContent).toContain('erfasst');
  });

  it('does not draw when the pointer moves without being pressed', () => {
    canvas.dispatchEvent(pointer('pointermove', 40, 30));
    canvas.dispatchEvent(pointer('pointerup', 40, 30));

    expect(stroke.lineTo).not.toHaveBeenCalled();
    expect(emitted).toEqual([]);
  });

  it('clears the drawing and reports that nothing is signed any more', () => {
    canvas.dispatchEvent(pointer('pointerdown', 10, 10));
    canvas.dispatchEvent(pointer('pointerup', 10, 10));
    fixture.detectChanges();

    root.querySelector<HTMLButtonElement>('[data-action="clear-signature"]')!.click();
    fixture.detectChanges();

    expect(stroke.clearRect).toHaveBeenCalled();
    expect(emitted.at(-1)).toBeNull();
    expect(root.querySelector<HTMLButtonElement>('[data-action="clear-signature"]')!.disabled).toBe(true);
  });

  it('draws nothing while it is disabled', () => {
    fixture.componentRef.setInput('disabled', true);
    fixture.detectChanges();

    canvas.dispatchEvent(pointer('pointerdown', 10, 10));
    canvas.dispatchEvent(pointer('pointerup', 10, 10));

    expect(stroke.lineTo).not.toHaveBeenCalled();
    expect(emitted).toEqual([]);
  });
});
