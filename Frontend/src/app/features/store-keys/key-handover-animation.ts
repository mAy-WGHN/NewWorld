import { Component, DestroyRef, inject, output } from '@angular/core';

/**
 * A short pop-up animation (512 x 512, centred) for the handover of a digital key: two line-art people, one hands a golden key to the other.
 * Pure decoration: it closes by itself after a few seconds, on a click or with Escape, and stands still (final picture) for people who prefer less motion.
 */
@Component({
  selector: 'app-key-handover-animation',
  host: { '(document:keydown.escape)': 'closed.emit()' },
  styles: `
    .backdrop {
      position: fixed;
      inset: 0;
      z-index: 1000;
      display: grid;
      place-items: center;
      background: rgb(0 0 0 / 0.45);
      animation: fade 300ms ease-out both;
    }
    .card {
      width: min(512px, 92vmin);
      height: min(512px, 92vmin);
      display: flex;
      flex-direction: column;
      align-items: center;
      border-radius: 28px;
      background: var(--mat-sys-surface, #fff);
      color: var(--mat-sys-on-surface, #1b1b1f);
      box-shadow: 0 12px 48px rgb(0 0 0 / 0.35);
      animation: pop 450ms cubic-bezier(0.22, 1, 0.36, 1) both;
    }
    svg {
      width: 100%;
      flex: 1;
      min-height: 0;
    }
    .line {
      fill: none;
      stroke: currentColor;
      stroke-width: 5;
      stroke-linecap: round;
      stroke-linejoin: round;
      stroke-dasharray: 1;
      stroke-dashoffset: 0;
      animation: draw 1300ms cubic-bezier(0.45, 0, 0.25, 1) 150ms both;
    }
    /* the front arms start hanging down and rise to the hand-over height */
    .arm-l {
      transform-origin: 130px 175px;
      animation: draw 1300ms cubic-bezier(0.45, 0, 0.25, 1) 150ms both, reach-l 1100ms cubic-bezier(0.45, 0, 0.2, 1) 1000ms both;
    }
    .arm-r {
      transform-origin: 382px 175px;
      animation: draw 1300ms cubic-bezier(0.45, 0, 0.25, 1) 150ms both, reach-r 1100ms cubic-bezier(0.45, 0, 0.2, 1) 1000ms both;
    }
    .gold {
      fill: none;
      stroke: #d4a017;
      stroke-width: 6;
      stroke-linecap: round;
      stroke-linejoin: round;
    }
    .halo {
      fill: none;
      stroke: #f5d36b;
      stroke-width: 16;
      stroke-linecap: round;
      opacity: 0.35;
    }
    /* the key travels sideways while a second layer lifts it on an arc */
    .key-x {
      transform: translate(277px, 175px);
      animation: travel 1400ms cubic-bezier(0.45, 0, 0.25, 1) 1900ms both;
    }
    .key-y {
      animation: arc 1400ms linear 1900ms both, appear 500ms ease-out 1000ms both;
    }
    .spark {
      stroke: #d4a017;
      stroke-width: 4;
      stroke-linecap: round;
      transform-origin: 340px 175px;
      animation: spark 900ms ease-out 3200ms both;
    }
    .caption {
      margin: 0 24px 24px;
      text-align: center;
      font-size: 1.05rem;
      font-weight: 500;
      animation: fade 700ms ease-out 3100ms both;
    }
    @keyframes pop {
      from { transform: scale(0.88) translateY(12px); opacity: 0; }
      to { transform: scale(1) translateY(0); opacity: 1; }
    }
    @keyframes draw {
      from { stroke-dashoffset: 1; }
      to { stroke-dashoffset: 0; }
    }
    @keyframes reach-l {
      from { transform: rotate(78deg); }
      to { transform: rotate(0deg); }
    }
    @keyframes reach-r {
      from { transform: rotate(-78deg); }
      to { transform: rotate(0deg); }
    }
    @keyframes appear {
      from { opacity: 0; }
      to { opacity: 1; }
    }
    @keyframes travel {
      from { transform: translate(195px, 175px); }
      to { transform: translate(277px, 175px); }
    }
    @keyframes arc {
      0% { transform: translateY(0) rotate(0deg); animation-timing-function: cubic-bezier(0.3, 0, 0.4, 1); }
      50% { transform: translateY(-30px) rotate(-6deg); animation-timing-function: cubic-bezier(0.6, 0, 0.7, 1); }
      100% { transform: translateY(0) rotate(0deg); }
    }
    @keyframes spark {
      0% { opacity: 0; transform: scale(0.5); }
      35% { opacity: 1; }
      100% { opacity: 0; transform: scale(1.5); }
    }
    @keyframes fade {
      from { opacity: 0; }
      to { opacity: 1; }
    }
    @media (prefers-reduced-motion: reduce) {
      .backdrop, .card, .line, .arm-l, .arm-r, .key-x, .key-y, .spark, .caption { animation: none; }
      .spark { opacity: 0; }
    }
  `,
  template: `
    <div class="backdrop" role="dialog" aria-modal="true" aria-label="Schlüsselübergabe" data-testid="key-animation" (click)="closed.emit()">
      <div class="card">
        <svg viewBox="0 0 512 440" aria-hidden="true">
          <!-- giver (left): head, body, legs, resting arm; the front arm reaches out -->
          <circle class="line" pathLength="1" cx="130" cy="120" r="30" />
          <path class="line" pathLength="1" d="M130 150 V270 M130 175 L100 240 M130 270 L100 370 M130 270 L160 370" />
          <path class="line arm-l" pathLength="1" d="M130 175 H215" />
          <!-- receiver (right) -->
          <circle class="line" pathLength="1" cx="382" cy="120" r="30" />
          <path class="line" pathLength="1" d="M382 150 V270 M382 175 L412 240 M382 270 L352 370 M382 270 L412 370" />
          <path class="line arm-r" pathLength="1" d="M382 175 H297" />
          <!-- the golden key: ring, shaft and two teeth, with a soft halo -->
          <g class="key-x">
            <g class="key-y">
              <circle class="halo" cx="0" cy="0" r="11" />
              <path class="halo" d="M11 0 H48" />
              <circle class="gold" cx="0" cy="0" r="11" />
              <path class="gold" d="M11 0 H48 M38 0 V10 M48 0 V10" />
            </g>
          </g>
          <!-- sparkles at the receiving hand -->
          <g class="spark">
            <path d="M340 145 V130 M357 155 L369 145 M357 195 L369 205 M340 205 V220 M323 195 L311 205" />
          </g>
        </svg>
        <p class="caption">Schlüssel übergeben. Jetzt fehlt noch die Bestätigung.</p>
      </div>
    </div>
  `,
})
export class KeyHandoverAnimation {
  readonly closed = output<void>();

  constructor() {
    const timer = setTimeout(() => this.closed.emit(), 5200);
    inject(DestroyRef).onDestroy(() => clearTimeout(timer));
  }
}
