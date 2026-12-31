import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MixedRosterApi } from './mixed-roster.api';
import { RosterManagePage } from './roster-manage.page';

const person = (id: string, name: string, exitDate: string | null = null) => ({ employeeId: id, name, personnelNumber: id, exitDate });

describe('RosterManagePage', () => {
  let api: Record<'list' | 'searchPeople' | 'save' | 'remove', ReturnType<typeof vi.fn>>;
  let fixture: ComponentFixture<RosterManagePage>;
  let root: HTMLElement;

  const settle = async (ms = 0): Promise<void> => {
    await new Promise((r) => setTimeout(r, ms));
    await fixture.whenStable();
  };
  const q = <T extends HTMLElement = HTMLElement>(id: string): T | null => root.querySelector<T>(id.startsWith('[') ? id : `[data-testid="${id}"]`);
  const click = async (id: string): Promise<void> => {
    q(id)!.click();
    await settle();
  };
  const type = async (id: string, value: string, wait = 0): Promise<void> => {
    const input = q<HTMLInputElement>(id)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await settle(wait);
  };

  beforeEach(async () => {
    api = {
      list: vi.fn().mockResolvedValue([{ id: 'r1', name: 'Springerplan', people: [person('1', 'Anna'), person('2', 'Ben', '2027-01-31')] }]),
      searchPeople: vi.fn().mockResolvedValue([person('3', 'Clara')]),
      save: vi.fn().mockResolvedValue({}),
      remove: vi.fn().mockResolvedValue(undefined),
    };
    TestBed.configureTestingModule({ providers: [{ provide: MixedRosterApi, useValue: api }] });
    fixture = TestBed.createComponent(RosterManagePage);
    root = fixture.nativeElement as HTMLElement;
    await settle();
  });

  it('lists the rosters and creates a new one with people found by number', async () => {
    expect(q('summary')!.textContent).toBe('2 Personen: Anna, Ben');
    await click('new');
    await type('name', ' Aushilfen ');
    await type('person-search', '15', 350);
    await click('person-result');
    expect(q('member')!.textContent).toContain('Clara');
    expect(q('person-search')).not.toBeNull(); // ready for the next person

    q<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    await settle();
    expect(api.save).toHaveBeenCalledWith(null, 'Aushilfen', ['3']);
    expect(q('status')!.textContent).toContain('gespeichert');
  });

  it('changes people of an existing one and keeps the form when the name is taken', async () => {
    api.save.mockRejectedValue(new HttpErrorResponse({ status: 409, error: { title: 'DuplicateName' } }));
    await click('[data-action="edit"]');
    expect(root.textContent).toContain('Austritt 31.01.2027');
    await click('[data-action="remove-person"]');
    q<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    await settle();

    expect(api.save).toHaveBeenCalledWith('r1', 'Springerplan', ['2']);
    expect(q('error')!.textContent).toContain('gibt es schon');
    expect(q('form')).not.toBeNull();
  });

  it('asks before deleting', async () => {
    await click('[data-action="ask-delete"]');
    expect(api.remove).not.toHaveBeenCalled();
    await click('[data-action="delete"]');
    expect(api.remove).toHaveBeenCalledWith('r1');
  });
});
