import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ConfigService } from '../../core/config';
import { ApprovalStep, VacationApprovals, VacationRequest } from './approval-models';

/** Vacation requests in BC and deciding them (through Workforce). Errors are left to the caller; see `problemTitle`. */
@Injectable({ providedIn: 'root' })
export class ApprovalsApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  list(): Promise<VacationApprovals> {
    return firstValueFrom(this.http.get<VacationApprovals>(this.config.url('workforce', '/api/vacation-approvals')));
  }

  /** Without a reason the request is approved. */
  async decide(request: VacationRequest, step: ApprovalStep, rejectionReason: string | null): Promise<void> {
    await firstValueFrom(
      this.http.post(this.config.url('workforce', `/api/vacation-approvals/${request.id}/decision`), {
        requestedAt: request.requestedAt,
        step,
        approve: rejectionReason === null,
        reason: rejectionReason,
      }),
    );
  }
}
