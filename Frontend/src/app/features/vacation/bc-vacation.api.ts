import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ConfigService } from '../../core/config';

export interface BcBalance {
  days: number;
  carriedForward: number;
  correction: number;
  taken: number;
  pending: number;
  remaining: number;
}

export interface BcRequest {
  from: string;
  to: string;
  days: number;
  status: 'requested' | 'supervisorApproved' | 'approved' | 'rejected';
  rejectionReason?: string | null;
}

/** Account and requests as BC keeps them. */
export interface OwnVacation {
  balance: BcBalance;
  requests: BcRequest[];
}

@Injectable({ providedIn: 'root' })
export class BcVacationApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  own(): Promise<OwnVacation> {
    return firstValueFrom(this.http.get<OwnVacation>(this.config.url('workforce', '/api/me/bc-vacation')));
  }

  async request(from: string, to: string): Promise<void> {
    await firstValueFrom(this.http.post(this.config.url('workforce', '/api/me/bc-vacation/requests'), { from, to }));
  }
}

export const REFUSALS: Record<string, string> = {
  NoWorkdays: 'In diesem Zeitraum ist kein freier Arbeitstag (kein Dienstplan oder schon belegt).',
  InvalidPeriod: 'Der Zeitraum ist nicht gültig.',
  NotActive: 'Du bist in BC nicht als aktiv geführt.',
  UnknownPerson: 'BC kennt deine Personalnummer nicht.',
  Refused: 'BC hat den Antrag abgelehnt.',
};

/** What to tell the person when filing a request failed; without a known reason it is open whether BC has it. */
export const requestRefusal = (title: string | null | undefined): string =>
  REFUSALS[title ?? ''] ?? 'Unklar, ob der Antrag angekommen ist. Prüfe deine Anträge unter „Mein Urlaub“, bevor du ihn erneut stellst.';
