import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { HomeApi } from './home.api';

describe('HomeApi', () => {
  it('asks BC only once for the waiting requests until it is told to forget them', async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    const api = TestBed.inject(HomeApi);
    const http = TestBed.inject(HttpTestingController);

    const first = api.pendingApprovals();
    const second = api.pendingApprovals();
    http.expectOne('/svc/workforce/api/vacation-approvals/count').flush({ waiting: 2 });
    expect(await first).toBe(2);
    expect(await second).toBe(2);

    api.forgetApprovals();
    const third = api.pendingApprovals();
    http.expectOne('/svc/workforce/api/vacation-approvals/count').flush({ waiting: 1 });
    expect(await third).toBe(1);
    http.verify();
  });
});
