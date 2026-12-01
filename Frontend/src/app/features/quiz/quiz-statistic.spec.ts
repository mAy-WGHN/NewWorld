import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AuthService } from '../../core/auth/auth.service';
import { PrivilegeSet } from '../../core/auth/privileges';
import { QuizApi } from './quiz.api';
import { QuizPerson } from './quiz-models';
import { QuizStatisticView, averageCorrect } from './quiz-statistic.view';

async function settle(fixture: ComponentFixture<unknown>): Promise<void> {
  for (let i = 0; i < 4; i++) {
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r));
  }
}

const person = (patch: Partial<QuizPerson>): QuizPerson => ({ employeeId: 'p1', name: 'Anna Admin', homeStoreId: null, status: 'done', dueOn: null, lastCompletedAt: '2026-10-05T10:00:00Z', score: null, sharedFailedSegments: [], ...patch });
const score = (correct: number, asked: number) => ({ submittedAt: '2026-10-05T10:00:00Z', correct, asked, segments: [] });

describe('averageCorrect', () => {
  it('is the share of all correct answers of the people with points, and null without points', () => {
    expect(averageCorrect([person({ score: score(8, 10) }), person({ employeeId: 'p2', score: score(6, 10) })])).toBe(70);
    expect(averageCorrect([person({}), person({ employeeId: 'p2' })])).toBeNull();
    expect(averageCorrect([person({ score: score(0, 0) })])).toBeNull();
    expect(averageCorrect([])).toBeNull();
  });
});

describe('QuizStatisticView', () => {
  let api: Record<'people', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<QuizStatisticView>;
  let root: HTMLElement;
  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const all = (s: string) => [...root.querySelectorAll<HTMLElement>(s)];

  async function create(...privileges: string[]): Promise<void> {
    TestBed.configureTestingModule({
      providers: [
        { provide: QuizApi, useValue: api },
        { provide: AuthService, useValue: { privileges: signal(new PrivilegeSet(privileges.map((key) => ({ key, unrestricted: true, storeIds: [], employeeIds: [] })))) } },
      ],
    });
    fixture = TestBed.createComponent(QuizStatisticView);
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  }

  beforeEach(() => {
    api = {
      people: vi.fn().mockResolvedValue([
        person({ employeeId: 'p1', name: 'Anna Admin', status: 'done', score: score(8, 10) }),
        person({ employeeId: 'p2', name: 'Ben Beispiel', status: 'overdue', dueOn: '2026-10-01', lastCompletedAt: null }),
        person({ employeeId: 'p3', name: 'Erika Mustermann', status: 'open', dueOn: '2026-11-01', lastCompletedAt: null }),
        person({ employeeId: 'p4', name: 'Rita Revisorin', status: 'none', lastCompletedAt: null }),
      ]),
    };
  });

  it('counts the people by their state and shows the average only with points', async () => {
    await create('quiz:read-status', 'quiz:read-scores');

    expect(q('[data-testid="total"]')!.textContent).toContain('4');
    expect(q('[data-testid="done"]')!.textContent).toContain('1');
    expect(q('[data-testid="overdue"]')!.textContent).toContain('1');
    expect(q('[data-testid="average"]')!.textContent).toContain('80');
    expect(all('[data-testid="person-row"]').length).toBe(4);
    expect(all('[data-testid="person-score"]')[0].textContent).toContain('8/10');
  });

  it('shows no points and no average to somebody who may only see the state', async () => {
    await create('quiz:read-status');

    expect(q('[data-testid="average"]')).toBeNull();
    expect(q('[data-testid="person-score"]')).toBeNull();
    expect(root.textContent).toContain('keine Punkte');
  });

  it('filters by state and by name', async () => {
    await create('quiz:read-status');

    const select = q<HTMLSelectElement>('[data-testid="filter-status"]')!;
    select.value = 'overdue';
    select.dispatchEvent(new Event('change'));
    await settle(fixture);
    expect(all('[data-testid="person-row"]').map((r) => r.textContent)).toEqual([expect.stringContaining('Ben Beispiel')]);

    select.value = '';
    select.dispatchEvent(new Event('change'));
    const text = q<HTMLInputElement>('[data-testid="filter-text"]')!;
    text.value = 'erika';
    text.dispatchEvent(new Event('input'));
    await settle(fixture);
    expect(all('[data-testid="person-row"]').length).toBe(1);

    text.value = 'zzz';
    text.dispatchEvent(new Event('input'));
    await settle(fixture);
    expect(q('[data-testid="no-people"]')).not.toBeNull();
  });

  it('has no buttons that change anything', async () => {
    await create('quiz:read-status', 'quiz:read-scores', 'quiz:assign');

    expect(root.querySelector('[data-action="assign"]')).toBeNull();
    expect(root.querySelector('[data-action="share"]')).toBeNull();
  });

  it('shows the message of the service when it refuses', async () => {
    api.people.mockRejectedValue({ status: 403, error: { success: false, message: 'Dafür fehlt die Berechtigung.' } });
    await create('quiz:read-status');

    expect(q('[data-testid="error"]')).not.toBeNull();
  });
});
