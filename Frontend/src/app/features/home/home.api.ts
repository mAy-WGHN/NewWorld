import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ConfigService } from '../../core/config';

/** Every answer is a call to BC, so the badge of the menu does not ask for it every minute. */
const KEEP_MS = 10 * 60_000;

/** What the start page needs beyond the own absences: the vacation requests waiting for this person's decision. */
@Injectable({ providedIn: 'root' })
export class HomeApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);
  private kept: { at: number; count: Promise<number> } | null = null;

  /** At most ten minutes old. A failure is kept as well, so that BC is not asked again and again while it is down. */
  pendingApprovals(): Promise<number> {
    const now = performance.now();
    if (!this.kept || now - this.kept.at > KEEP_MS) {
      this.kept = {
        at: now,
        count: firstValueFrom(this.http.get<{ waiting: number }>(this.config.url('workforce', '/api/vacation-approvals/count'))).then((a) => a.waiting),
      };
    }
    return this.kept.count;
  }

  /** After a decision, and when somebody (else) signs in. */
  forgetApprovals(): void {
    this.kept = null;
  }
}
