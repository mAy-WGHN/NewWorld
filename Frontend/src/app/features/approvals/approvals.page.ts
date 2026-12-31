import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { PAGE_UI } from '../../shared/wghn/material';
import { formatPeriod, problemTitle } from '../absences/absence-models';
import { HomeApi } from '../home/home.api';
import { StoreRegisterApi } from '../store-registers/store-register.api';
import {
  ApprovalStatus,
  RequestedAbsence,
  VacationApproval,
  approvalKey,
  decisionRefusal,
  skipsSupervisor,
  stateText,
  stepOf,
  supervisorLabel,
} from './approval-models';
import { ApprovalsApi } from './approvals.api';
import { RequestContext } from './request-context';

type Filter = 'all' | ApprovalStatus;

const FILTERS: readonly { value: Filter; label: string }[] = [
  { value: 'all', label: 'Alle' },
  { value: 'requested', label: 'Bei Vorgesetzten' },
  { value: 'supervisorApproved', label: 'Bei der Personalabteilung' },
  { value: 'approved', label: 'Genehmigt' },
  { value: 'rejected', label: 'Abgelehnt' },
];

/**
 * "Genehmigungen": vacation requests of BC in two steps. Supervisors release the requests of their team, HR decides finally, sees every request
 * in every state and may also decide without the supervisor (asked once more then). What waits for this person is marked yellow.
 */
@Component({
  selector: 'app-approvals',
  imports: [NgTemplateOutlet, ...PAGE_UI, RequestContext],
  templateUrl: './approvals.page.html',
})
export class ApprovalsPage {
  private readonly api = inject(ApprovalsApi);
  private readonly storeApi = inject(StoreRegisterApi);
  private readonly homeApi = inject(HomeApi);

  protected readonly filters = FILTERS;
  protected readonly everybody = signal(false);
  protected readonly approvals = signal<VacationApproval[]>([]);
  protected readonly loaded = signal(false);
  protected readonly listError = signal<string | null>(null);

  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly status = signal<string | null>(null);

  /** The request with an open question (one at a time): reject with a reason, or approve without the supervisor. */
  protected readonly asking = signal<{ key: string; what: 'reject' | 'skip' } | null>(null);
  protected readonly reason = signal('');

  protected readonly filter = signal<Filter>('all');
  protected readonly search = signal('');

  protected readonly waiting = computed(() => this.approvals().filter((a) => a.waiting));
  private readonly others = computed(() => this.approvals().filter((a) => !a.waiting));
  protected readonly hasOthers = computed(() => this.others().length > 0);
  protected readonly shown = computed(() => {
    const filter = this.filter();
    const text = this.search().trim().toLowerCase();
    return this.others().filter(
      (a) => (filter === 'all' || a.request.status === filter) && (!text || a.request.name.toLowerCase().includes(text) || a.request.personnelNumber.toLowerCase().includes(text)),
    );
  });

  /** The requests for which "Wer fehlt noch?" is open. */
  protected readonly contextOpen = signal<ReadonlySet<string>>(new Set());

  /** Short code of BC to the name of the store; without it the code itself is shown. */
  private readonly storeNames = signal<ReadonlyMap<string, string>>(new Map());

  protected readonly formatPeriod = formatPeriod;
  protected readonly key = approvalKey;
  protected readonly stateText = stateText;
  protected readonly stepOf = stepOf;
  protected readonly skipsSupervisor = skipsSupervisor;
  protected readonly supervisorLabel = supervisorLabel;

  constructor() {
    void this.load();
    void this.loadStoreNames();
  }

  protected store(code: string): string {
    return this.storeNames().get(code.toUpperCase()) ?? code;
  }

  protected context(a: VacationApproval): RequestedAbsence | null {
    return a.employeeId && a.storeId ? { employeeId: a.employeeId, employeeName: a.request.name, from: a.request.from, to: a.request.to, storeId: a.storeId } : null;
  }

  protected toggleContext(a: VacationApproval): void {
    this.contextOpen.update((open) => {
      const next = new Set(open);
      if (!next.delete(approvalKey(a))) {
        next.add(approvalKey(a));
      }
      return next;
    });
  }

  protected async refresh(): Promise<void> {
    this.error.set(null);
    this.status.set(null);
    this.asking.set(null);
    await this.load();
  }

  protected isAsking(a: VacationApproval, what: 'reject' | 'skip'): boolean {
    const asking = this.asking();
    return asking?.key === approvalKey(a) && asking.what === what;
  }

  protected askReject(a: VacationApproval): void {
    this.error.set(null);
    this.reason.set('');
    this.asking.set({ key: approvalKey(a), what: 'reject' });
  }

  protected async approve(a: VacationApproval): Promise<void> {
    if (skipsSupervisor(a) && !this.isAsking(a, 'skip')) {
      this.error.set(null);
      this.asking.set({ key: approvalKey(a), what: 'skip' });
      return;
    }
    await this.decide(a, null);
  }

  protected async reject(a: VacationApproval): Promise<void> {
    const reason = this.reason().trim();
    if (reason) {
      await this.decide(a, reason);
    }
  }

  private async decide(a: VacationApproval, rejectionReason: string | null): Promise<void> {
    const step = stepOf(a);
    if (!step || this.busy()) {
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    this.status.set(null);
    try {
      await this.api.decide(a.request, step, rejectionReason);
      const verb = rejectionReason !== null ? 'abgelehnt' : step === 'Supervisor' ? 'freigegeben. Jetzt entscheidet die Personalabteilung' : 'genehmigt';
      this.status.set(`Der Urlaub von ${a.request.name} wurde ${verb}.`);
    } catch (error) {
      this.error.set(decisionRefusal(problemTitle(error)));
    } finally {
      this.asking.set(null);
      this.busy.set(false);
    }
    this.homeApi.forgetApprovals();
    // also after a failure: somebody else may have been quicker, or the answer got lost
    await this.load();
  }

  private async load(): Promise<void> {
    try {
      const list = await this.api.list();
      this.everybody.set(list.everybody);
      this.approvals.set(list.requests);
      this.listError.set(null);
    } catch {
      this.listError.set('Die Anträge konnten nicht aus BC geladen werden.');
    } finally {
      this.loaded.set(true);
    }
  }

  private async loadStoreNames(): Promise<void> {
    try {
      this.storeNames.set(new Map((await this.storeApi.codes()).map((c) => [c.code, c.storeName])));
    } catch {
      // the codes stay readable
    }
  }
}
