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
      animation: pop 320ms cubic-bezier(0.2, 0.9, 0.3, 1.2) both;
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
      animation: draw 1100ms ease-out both;
    }
    .gold {
      fill: none;
      stroke: #d4a017;
      stroke-width: 6;
      stroke-linecap: round;
      stroke-linejoin: round;
      filter: drop-shadow(0 0 6px rgb(212 160 23 / 0.7));
    }
    .key {
      transform: translate(277px, 220px);
      animation: travel 1100ms 1100ms cubic-bezier(0.4, 0, 0.2, 1) both;
    }
    .spark {
      stroke: #d4a017;
      stroke-width: 4;
      stroke-linecap: round;
      transform-origin: 335px 220px;
      animation: spark 700ms 2100ms ease-out both;
    }
    .caption {
      margin: 0 24px 24px;
      text-align: center;
      font-size: 1.05rem;
      font-weight: 500;
      animation: fade 500ms 1900ms both;
    }
    @keyframes pop {
      from { transform: scale(0.85); opacity: 0; }
      to { transform: scale(1); opacity: 1; }
    }
    @keyframes draw {
      from { stroke-dashoffset: 1; }
      to { stroke-dashoffset: 0; }
    }
    @keyframes travel {
      0% { transform: translate(195px, 220px); }
      50% { transform: translate(236px, 198px); }
      100% { transform: translate(277px, 220px); }
    }
    @keyframes spark {
      from { opacity: 0; transform: scale(0.4); }
      40% { opacity: 1; }
      to { opacity: 0; transform: scale(1.6); }
    }
    @keyframes fade {
      from { opacity: 0; }
      to { opacity: 1; }
    }
    @media (prefers-reduced-motion: reduce) {
      .card, .line, .key, .spark, .caption { animation: none; }
      .spark { opacity: 0; }
    }
  `,
  template: `
    <div class="backdrop" role="dialog" aria-modal="true" aria-label="Schlüsselübergabe" data-testid="key-animation" (click)="closed.emit()">
      <div class="card">
        <svg viewBox="0 0 512 440" aria-hidden="true">
          <!-- giver (left) -->
          <circle class="line" pathLength="1" cx="130" cy="120" r="30" />
          <path class="line" pathLength="1" d="M130 150 V270 M130 175 L100 240 M130 175 L215 220 M130 270 L100 370 M130 270 L160 370" />
          <!-- receiver (right) -->
          <circle class="line" pathLength="1" cx="382" cy="120" r="30" />
          <path class="line" pathLength="1" d="M382 150 V270 M382 175 L412 240 M382 175 L297 220 M382 270 L352 370 M382 270 L412 370" />
          <!-- the golden key: ring, shaft and two teeth -->
          <g class="key">
              <circle class="gold" cx="0" cy="0" r="11" />
              <path class="gold" d="M11 0 H48 M38 0 V10 M48 0 V10" />
            </g>
          <!-- sparkles at the receiving hand -->
          <g class="spark">
            <path d="M335 190 V175 M352 200 L364 190 M352 240 L364 250 M335 250 V265 M318 240 L306 250" />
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
    const timer = setTimeout(() => this.closed.emit(), 3600);
    inject(DestroyRef).onDestroy(() => clearTimeout(timer));
  }
}
