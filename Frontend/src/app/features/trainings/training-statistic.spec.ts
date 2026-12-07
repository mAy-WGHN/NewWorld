import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Course, TrainingsApi } from './trainings.api';
import { TrainingStatisticView, doneRate } from './training-statistic.view';

async function settle(fixture: ComponentFixture<unknown>): Promise<void> {
  for (let i = 0; i < 4; i++) {
    await fixture.whenStable();
    await new Promise((r) => setTimeout(r));
  }
}

const course = (patch: Partial<Course>): Course => ({
  id: 'c1',
  name: 'Gesundheitsbelehrung',
  description: '',
  ownerRole: 'Personalabteilung',
  isActive: true,
  questionsPerRun: 0,
  passThreshold: 0,
  refreshMonths: 0,
  dueDays: 14,
  assignOnHire: true,
  hasDocument: false,
  documentName: null,
  documentLength: null,
  activeQuestions: 0,
  totalQuestions: 0,
  bankIsSmall: false,
  hasContent: false,
  participants: { assigned: 10, open: 3, overdue: 2, done: 5 },
  requiresSignature: false,
  ...patch,
});

describe('doneRate', () => {
  it('rounds to whole percent and is 0 without anybody', () => {
    expect(doneRate(5, 10)).toBe(50);
    expect(doneRate(1, 3)).toBe(33);
    expect(doneRate(2, 3)).toBe(67);
    expect(doneRate(0, 0)).toBe(0);
  });
});

describe('TrainingStatisticView', () => {
  let api: Record<'results' | 'participantsCsv', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<TrainingStatisticView>;
  let root: HTMLElement;
  const q = <T extends Element = HTMLElement>(s: string): T | null => root.querySelector<T>(s);
  const all = (s: string) => [...root.querySelectorAll<HTMLElement>(s)];

  async function create(): Promise<void> {
    TestBed.configureTestingModule({ providers: [{ provide: TrainingsApi, useValue: api }] });
    fixture = TestBed.createComponent(TrainingStatisticView);
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  }

  beforeEach(() => {
    api = {
      results: vi.fn().mockResolvedValue([course({}), course({ id: 'c2', name: 'Jugendschutz', isActive: false, participants: { assigned: 4, open: 0, overdue: 0, done: 4 } })]),
      participantsCsv: vi.fn().mockResolvedValue(new Blob(['x'])),
    };
    URL.createObjectURL = vi.fn(() => 'blob:x');
    URL.revokeObjectURL = vi.fn();
  });

  it('shows the trainings with their numbers and the totals', async () => {
    await create();

    expect(all('[data-testid="training-row"]').length).toBe(2);
    expect(all('[data-testid="row-rate"]').map((r) => r.textContent!.trim())).toEqual(['50 %', '100 %']);
    expect(q('[data-testid="assigned"]')!.textContent).toContain('14');
    expect(q('[data-testid="done"]')!.textContent).toContain('9');
    expect(q('[data-testid="overdue"]')!.textContent).toContain('2');
    expect(all('[data-testid="training-row"]')[1].textContent).toContain('inaktiv');
  });

  it('says so when there are no trainings for the roles of the person', async () => {
    api.results.mockResolvedValue([]);
    await create();

    expect(q('[data-testid="no-courses"]')).not.toBeNull();
    expect(q('[data-testid="training-table"]')).toBeNull();
  });

  it('loads the proof of a training as a file', async () => {
    await create();

    all('[data-action="proof"]')[0].click();
    await settle(fixture);

    expect(api.participantsCsv).toHaveBeenCalledWith('c1');
  });

  it('shows the message of the service when it refuses', async () => {
    api.results.mockRejectedValue({ status: 403, error: { success: false, message: 'Dafür fehlt die Berechtigung.' } });
    await create();

    expect(q('[data-testid="error"]')).not.toBeNull();
  });
});
