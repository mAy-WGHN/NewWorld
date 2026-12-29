import { OverlayContainer } from '@angular/cdk/overlay';
import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { TimeClock } from './time-clock';
import { TimeClockApi } from './time-clock.api';
import { ClockDay, allowed, clockState, elapsed, failureText } from './time-clock-models';

const day = (over: Partial<ClockDay> = {}): ClockDay => ({ clockedIn: false, travelling: false, workedToday: false, entries: [], ...over });

describe('time clock models', () => {
  it('derives the state from what BC says', () => {
    expect(clockState(null)).toBe('unknown');
    expect(clockState(day())).toBe('off');
    expect(clockState(day({ workedToday: true }))).toBe('off');
    expect(clockState(day({ workedToday: true, onBreak: true }))).toBe('paused');
    expect(clockState(day({ clockedIn: true, workedToday: true }))).toBe('working');
    expect(clockState(day({ travelling: true }))).toBe('travelling');
  });

  it('offers what fits, and everything when the state is unknown', () => {
    expect([...allowed('working')]).toEqual(['PauseStart', 'Out']);
    expect(allowed('unknown').size).toBe(6);
  });

  it('counts the running time, also over midnight', () => {
    expect(elapsed('08:00', new Date(2026, 1, 28, 11, 12))).toBe('3:12');
    expect(elapsed('22:30', new Date(2026, 2, 1, 1, 0))).toBe('2:30');
    expect(elapsed('', new Date())).toBe('');
  });

  it('warns not to stamp again when the outcome is unclear', () => {
    expect(failureText(undefined, 503, true)).toContain('Prüfe den Status');
    expect(failureText('NotPossible', 409, true)).toContain('aktuellen Stand');
  });
});

describe('TimeClock', () => {
  let fixture: ComponentFixture<TimeClock>;
  let api: { day: ReturnType<typeof vi.fn>; stamp: ReturnType<typeof vi.fn>; comment: ReturnType<typeof vi.fn>; signIn: ReturnType<typeof vi.fn> };
  const overlay = () => TestBed.inject(OverlayContainer).getContainerElement();
  const button = (selector: string) => overlay().querySelector<HTMLButtonElement>(selector)!;

  async function openPanel(): Promise<void> {
    fixture.nativeElement.querySelector('[data-testid="time-clock-chip"]').click();
    await fixture.whenStable();
  }

  beforeEach(async () => {
    api = {
      day: vi.fn().mockResolvedValue(day()),
      stamp: vi.fn().mockResolvedValue(null),
      comment: vi.fn().mockResolvedValue(null),
      signIn: vi.fn().mockResolvedValue({ token: 'other-token', name: 'Ben Kollege' }),
    };
    TestBed.configureTestingModule({ providers: [{ provide: TimeClockApi, useValue: api }] });
    fixture = TestBed.createComponent(TimeClock);
    await fixture.whenStable();
  });

  it('stamps and reads the state again', async () => {
    await openPanel();
    expect(button('[data-direction="Out"]').disabled).toBe(true);

    api.day.mockResolvedValue(day({ clockedIn: true, workedToday: true }));
    button('[data-direction="In"]').click();
    await fixture.whenStable();

    expect(api.stamp).toHaveBeenCalledWith('In', null);
    expect(button('[data-direction="Out"]').disabled).toBe(false);
    expect(overlay().textContent).toContain('Kommen gebucht.');
  });

  it('stamps for a second person and signs them out when the panel closes', async () => {
    await openPanel();
    button('[data-testid="time-clock-other"]').click();
    await fixture.whenStable();
    overlay().querySelector<HTMLInputElement>('[name="personnelNumber"]')!.value = '10044';
    overlay().querySelector<HTMLInputElement>('[name="pin"]')!.value = '4711';
    button('[data-testid="time-clock-sign-in"] button[type="submit"]').click();
    await fixture.whenStable();

    expect(api.signIn).toHaveBeenCalledWith('10044', '4711');
    expect(overlay().textContent).toContain('Du stempelst für Ben Kollege');
    button('[data-direction="In"]').click();
    await fixture.whenStable();
    expect(api.stamp).toHaveBeenCalledWith('In', { token: 'other-token', name: 'Ben Kollege' });

    fixture.nativeElement.querySelector('[data-testid="time-clock-chip"]').click();
    await fixture.whenStable();
    await openPanel();
    expect(overlay().textContent).not.toContain('Ben Kollege');
  });

  it('colours the chip by the state', async () => {
    api.day.mockResolvedValue(day({ workedToday: true, onBreak: true }));
    await openPanel();

    expect(fixture.nativeElement.querySelector('[data-testid="time-clock-chip"]').style.color).toBe('var(--app-clock-paused)');
  });

  it('shows the reason of a refusal', async () => {
    await openPanel();
    api.stamp.mockRejectedValue(new HttpErrorResponse({ status: 409, error: { title: 'NotAllowed' } }));

    button('[data-direction="In"]').click();
    await fixture.whenStable();

    expect(overlay().textContent).toContain('nicht freigeschaltet');
  });
});
