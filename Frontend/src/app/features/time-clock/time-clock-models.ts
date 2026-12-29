export type StampDirection = 'In' | 'Out' | 'PauseStart' | 'PauseEnd' | 'TravelStart' | 'TravelEnd';

export interface ClockEntry {
  entryTime: string;
  exitTime: string | null;
  workLocation: string;
  isTravel: boolean;
  isOpen: boolean;
}

/** The state of the person today, as BC has it. BC itself does not tell a break from signing off; `onBreak` comes from the portal. */
export interface ClockDay {
  clockedIn: boolean;
  travelling: boolean;
  workedToday: boolean;
  /** The portal started a break that still holds. */
  onBreak?: boolean;
  entries: ClockEntry[];
}

export type ClockState = 'unknown' | 'travelling' | 'working' | 'paused' | 'off';

export function clockState(day: ClockDay | null): ClockState {
  if (!day) {
    return 'unknown';
  }
  if (day.travelling) {
    return 'travelling';
  }
  if (day.clockedIn) {
    return 'working';
  }
  return day.onBreak ? 'paused' : 'off';
}

export const STATE_LABELS: Record<ClockState, string> = {
  unknown: 'Stand unbekannt',
  travelling: 'Fahrzeit läuft',
  working: 'Arbeitszeit läuft',
  paused: 'Pause',
  off: 'Abgemeldet',
};

/** What fits the state. With an unknown state everything stays usable: BC decides anyway. */
export function allowed(state: ClockState, workedToday = false): ReadonlySet<StampDirection> {
  switch (state) {
    case 'travelling':
      return new Set(['TravelEnd']);
    case 'working':
      return new Set(['PauseStart', 'Out']);
    case 'paused':
      return new Set(['PauseEnd', 'TravelStart']);
    case 'off':
      // After a break that was started elsewhere the person is shown as signed off: "Pause Ende" stays possible.
      return new Set(workedToday ? ['In', 'PauseEnd', 'TravelStart'] : ['In', 'TravelStart']);
    default:
      return new Set(['In', 'Out', 'PauseStart', 'PauseEnd', 'TravelStart', 'TravelEnd']);
  }
}

/** "h:mm" since the start (HH:mm) of the open entry; a start later than now means it began yesterday. */
export function elapsed(entryTime: string, now: Date): string {
  const match = /^(\d{1,2}):(\d{2})$/.exec(entryTime);
  if (!match) {
    return '';
  }
  const [hours, minutes] = [Number(match[1]), Number(match[2])];
  const total = (now.getHours() * 60 + now.getMinutes() - hours * 60 - minutes + 1440) % 1440;
  return `${Math.floor(total / 60)}:${String(total % 60).padStart(2, '0')}`;
}

const ACTIONS: Record<StampDirection, string> = {
  In: 'Kommen',
  Out: 'Gehen',
  PauseStart: 'Pause Start',
  PauseEnd: 'Pause Ende',
  TravelStart: 'Abfahrt',
  TravelEnd: 'Ankunft',
};

export const actionLabel = (direction: StampDirection): string => ACTIONS[direction];

/** Why the second sign-in did not work. */
export function signInFailure(status: number): string {
  switch (status) {
    case 401:
      return 'Personalnummer oder PIN stimmt nicht.';
    case 429:
      return 'Zu viele Versuche. Bitte warte ein paar Minuten.';
    default:
      return 'Die Anmeldung ist gerade nicht möglich.';
  }
}

/** The German message for a refusal or failure; the service only sends a code. */
export function failureText(code: string | undefined, status: number, writing: boolean): string {
  if (status === 401) {
    return 'Die Anmeldung ist abgelaufen. Bitte melde dich erneut an.';
  }
  if (status === 403) {
    return 'Für diese Person ist die Stempeluhr nicht freigegeben.';
  }
  switch (code) {
    case 'NotAllowed':
      return 'Du bist für die Web-Zeiterfassung nicht freigeschaltet.';
    case 'NoWorkLocation':
      return 'Für dich ist kein Arbeitsplatz zum Stempeln eingerichtet.';
    case 'NotPossible':
      return 'Das passt nicht zum aktuellen Stand. Bitte prüfe deinen Status.';
    case 'UnknownPerson':
      return 'Du bist in der Zeiterfassung nicht bekannt.';
  }
  if (status === 503 && writing) {
    return 'Business Central antwortet nicht. Prüfe den Status, bevor du noch einmal stempelst.';
  }
  return 'Die Zeiterfassung ist gerade nicht erreichbar.';
}
