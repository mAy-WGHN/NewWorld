import { HttpClient, HttpContext, HttpHeaders } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { OWN_CREDENTIALS } from '../../core/auth/auth.interceptor';
import { ConfigService } from '../../core/config';
import { ClockDay, StampDirection } from './time-clock-models';

/** Another person signed in at the clock only. The token stays in memory; the refresh token is thrown away. */
export interface ClockPerson {
  token: string;
  name: string;
}

@Injectable({ providedIn: 'root' })
export class TimeClockApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  day(person: ClockPerson | null): Promise<ClockDay> {
    return firstValueFrom(this.http.get<ClockDay>(this.config.url('workforce', '/api/me/time-clock'), this.as(person?.token)));
  }

  stamp(direction: StampDirection, person: ClockPerson | null): Promise<unknown> {
    return firstValueFrom(this.http.post(this.config.url('workforce', '/api/me/time-clock/stamps'), { direction }, this.as(person?.token)));
  }

  comment(comment: string, person: ClockPerson | null): Promise<unknown> {
    return firstValueFrom(this.http.post(this.config.url('workforce', '/api/me/time-clock/comment'), { comment }, this.as(person?.token)));
  }

  /** Personnel number and PIN, checked like the portal login. The portal session is not touched; there is no logout (it would end all sessions of the person). */
  async signIn(personnelNumber: string, pin: string): Promise<ClockPerson> {
    const { accessToken } = await firstValueFrom(
      this.http.post<{ accessToken: string }>(this.config.url('access', '/api/auth/login'), { personnelNumber, pin }),
    );
    const me = await firstValueFrom(this.http.get<{ name?: string | null }>(this.config.url('access', '/api/me/privileges'), this.as(accessToken)));
    return { token: accessToken, name: me.name?.trim() || personnelNumber };
  }

  private as(token: string | undefined): { headers?: HttpHeaders; context?: HttpContext } {
    return token ? { headers: new HttpHeaders({ Authorization: `Bearer ${token}` }), context: new HttpContext().set(OWN_CREDENTIALS, true) } : {};
  }
}
