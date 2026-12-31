import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { VacationRequest } from './approval-models';
import { ApprovalsApi } from './approvals.api';

const request = { id: 'a1', requestedAt: '2026-12-01T08:15:30.123Z' } as VacationRequest;

describe('ApprovalsApi', () => {
  let api: ApprovalsApi;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    api = TestBed.inject(ApprovalsApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('loads the requests', async () => {
    const done = api.list();
    http.expectOne('/svc/workforce/api/vacation-approvals').flush({ everybody: true, requests: [] });

    expect((await done).everybody).toBe(true);
  });

  it('approves without a reason and rejects with one, always with the time of the request', async () => {
    const approved = api.decide(request, 'HumanResources', null);
    const first = http.expectOne('/svc/workforce/api/vacation-approvals/a1/decision');
    expect(first.request.body).toEqual({ requestedAt: request.requestedAt, step: 'HumanResources', approve: true, reason: null });
    first.flush(null);
    await approved;

    const rejected = api.decide(request, 'Supervisor', 'Inventur');
    const second = http.expectOne('/svc/workforce/api/vacation-approvals/a1/decision');
    expect(second.request.body).toEqual({ requestedAt: request.requestedAt, step: 'Supervisor', approve: false, reason: 'Inventur' });
    second.flush(null);
    await rejected;
  });
});
