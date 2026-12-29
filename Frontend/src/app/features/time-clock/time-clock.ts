import { CdkConnectedOverlay, CdkOverlayOrigin } from '@angular/cdk/overlay';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { ClockPerson, TimeClockApi } from './time-clock.api';
import { ClockDay, STATE_LABELS, StampDirection, actionLabel, allowed, clockState, elapsed, failureText, signInFailure } from './time-clock-models';

/** The running time moves locally; BC is only asked at the start, on opening, after a stamp and when the tab comes back after a while. */
const TICK_MS = 15_000;
const STALE_MS = 5 * 60_000;
/** A second sign-in ends by itself when nothing happens (the computer may be shared). */
const PERSON_IDLE_MS = 2 * 60_000;

/** The time clock in the toolbar: a chip that is on every page, with the stamping panel below it. */
@Component({
  selector: 'app-time-clock',
  imports: [CdkConnectedOverlay, CdkOverlayOrigin, MatButtonModule, MatIconModule],
  templateUrl: './time-clock.html',
})
export class TimeClock {
  private readonly api = inject(TimeClockApi);

  protected readonly open = signal(false);
  protected readonly busy = signal(false);
  protected readonly message = signal<{ text: string; error: boolean } | null>(null);
  protected readonly comment = signal('');
  /** Another person signed in at the clock; null: the person of the portal session. */
  protected readonly person = signal<ClockPerson | null>(null);
  protected readonly signingIn = signal(false);
  private readonly ownDay = signal<ClockDay | null>(null);
  private readonly personDay = signal<ClockDay | null>(null);
  private readonly now = signal(new Date());
  private loadedAt = 0;
  private lastUse = 0;

  /** What the panel shows: the second person if there is one. The chip always shows the own state. */
  protected readonly day = computed(() => (this.person() ? this.personDay() : this.ownDay()));
  protected readonly state = computed(() => clockState(this.day()));
  protected readonly label = computed(() => STATE_LABELS[this.state()]);
  protected readonly enabled = computed(() => allowed(this.state(), this.day()?.workedToday));
  private readonly running = computed(() => this.day()?.entries.find((e) => e.isOpen) ?? null);
  protected readonly since = computed(() => this.running()?.entryTime ?? null);
  protected readonly place = computed(() => this.running()?.workLocation || null);
  protected readonly chipState = computed(() => clockState(this.ownDay()));
  protected readonly chipLabel = computed(() => STATE_LABELS[this.chipState()]);
  protected readonly chip = computed(() => {
    const since = this.ownDay()?.entries.find((e) => e.isOpen)?.entryTime;
    const short = { unknown: 'Stempeluhr', travelling: 'Fahrt', working: 'Arbeit', paused: 'Pause', off: 'Abgemeldet' }[this.chipState()];
    return since ? `${short} ${elapsed(since, this.now())}` : short;
  });

  protected readonly rows: readonly (readonly [StampDirection, string])[][] = [
    [['In', 'login'], ['Out', 'logout']],
    [['PauseStart', 'pause'], ['PauseEnd', 'play_arrow']],
    [['TravelStart', 'directions_car'], ['TravelEnd', 'flag']],
  ];
  protected readonly actionLabel = actionLabel;

  constructor() {
    void this.load();
    const timer = setInterval(() => {
      this.now.set(new Date());
      if (this.person() && Date.now() - this.lastUse > PERSON_IDLE_MS) {
        this.close();
      }
    }, TICK_MS);
    const visible = () => {
      if (document.visibilityState === 'visible' && !this.person() && Date.now() - this.loadedAt > STALE_MS) {
        void this.load();
      }
    };
    document.addEventListener('visibilitychange', visible);
    inject(DestroyRef).onDestroy(() => {
      clearInterval(timer);
      document.removeEventListener('visibilitychange', visible);
    });
  }

  protected toggle(): void {
    if (this.open()) {
      this.close();
      return;
    }
    this.open.set(true);
    this.message.set(null);
    void this.load();
  }

  /** Closing the panel always signs the second person out. */
  protected close(): void {
    this.open.set(false);
    this.signingIn.set(false);
    this.signOut();
  }

  protected async signIn(event: Event): Promise<void> {
    event.preventDefault();
    const form = event.target as HTMLFormElement;
    const number = (form.elements.namedItem('personnelNumber') as HTMLInputElement).value.trim();
    const pin = (form.elements.namedItem('pin') as HTMLInputElement).value;
    if (!number || !pin || this.busy()) {
      return;
    }
    this.busy.set(true);
    this.message.set(null);
    try {
      const person = await this.api.signIn(number, pin);
      // the panel may have been closed meanwhile: then nobody is signed in
      if (this.open()) {
        this.lastUse = Date.now();
        this.comment.set('');
        this.personDay.set(null);
        this.person.set(person);
        this.signingIn.set(false);
        await this.load();
      }
    } catch (error) {
      const status = error instanceof HttpErrorResponse ? error.status : 0;
      this.message.set({ text: signInFailure(status), error: true });
      (form.elements.namedItem('pin') as HTMLInputElement).value = '';
    }
    this.busy.set(false);
  }

  protected signOut(): void {
    if (this.person()) {
      this.person.set(null);
      this.personDay.set(null);
      this.comment.set('');
      this.message.set(null);
      void this.load();
    }
  }

  protected async refresh(): Promise<void> {
    this.lastUse = Date.now();
    this.message.set(null);
    await this.load();
  }

  private async load(): Promise<void> {
    const person = this.person();
    const target = person ? this.personDay : this.ownDay;
    try {
      const day = await this.api.day(person);
      // an answer for somebody who has signed out meanwhile is thrown away
      if (person && person !== this.person()) {
        return;
      }
      target.set(day);
      this.now.set(new Date());
      if (!person) {
        this.loadedAt = Date.now();
      }
    } catch (error) {
      if (person !== this.person()) {
        return;
      }
      target.set(null);
      this.message.set({ text: this.reason(error, false), error: true });
    }
  }

  protected async stamp(direction: StampDirection): Promise<void> {
    await this.write((person) => this.api.stamp(direction, person), `${actionLabel(direction)} gebucht.`);
  }

  protected async sendComment(): Promise<void> {
    const text = this.comment().trim();
    if (text && (await this.write((person) => this.api.comment(text, person), 'Kommentar gespeichert.'))) {
      this.comment.set('');
    }
  }

  /** One write at a time (a double click must not stamp twice); afterwards the state is read again, also after a failure. */
  private async write(call: (person: ClockPerson | null) => Promise<unknown>, done: string): Promise<boolean> {
    if (this.busy()) {
      return false;
    }
    const person = this.person();
    this.lastUse = Date.now();
    this.busy.set(true);
    this.message.set(null);
    let ok = false;
    let failure: string | null = null;
    try {
      await call(person);
      ok = true;
    } catch (error) {
      failure = this.reason(error, true);
    }
    if (person === this.person()) {
      await this.load();
      this.message.set(failure ? { text: failure, error: true } : { text: done, error: false });
    }
    this.busy.set(false);
    return ok;
  }

  private reason(error: unknown, writing: boolean): string {
    const response = error instanceof HttpErrorResponse ? error : null;
    return failureText((response?.error as { title?: string } | null)?.title, response?.status ?? 0, writing);
  }
}
