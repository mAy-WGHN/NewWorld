import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ConfigService } from '../../core/config';
import { PayMonth, Stamp } from './time-month-models';

@Injectable({ providedIn: 'root' })
export class TimeMonthApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  month(month: string): Promise<PayMonth> {
    return firstValueFrom(this.http.get<PayMonth>(this.config.url('workforce', `/api/me/time-month?month=${month}`)));
  }

  async stamps(month: string): Promise<Stamp[]> {
    return (await firstValueFrom(this.http.get<{ entries: Stamp[] }>(this.config.url('workforce', `/api/me/time-entries?month=${month}`)))).entries;
  }
}
