import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom, map } from 'rxjs';
import { ConfigService } from '../../core/config';

interface Envelope<T> {
  success: boolean;
  data: T;
}

export type ClosingModuleKind = 'Checklist' | 'Embedded';
/** The embedded forms of the wizard (a new form needs an entry here and in the component register of the wizard). */
/** The embedded forms (a new form needs an entry here and in the component register of the wizard). The change money: a new form needs an entry here and in the component register of the wizard). */
export const EMBEDDED_CHANGE_COUNT = 'change-count';
export const EMBEDDED_LOTTERY_STOCK = 'lottery-stock';
export const EMBEDDED_MONEY_COUNT = 'money-count';
/** The drawn signature of the closing: always the last step, only after everything else is done. */
export const EMBEDDED_SIGNATURE = 'signature';

export interface ClosingStore {
  id: string;
  number: string;
  name: string;
  /** `none` (no closing today), `open` (under way) or `done`. */
  state: 'none' | 'open' | 'done';
  /** The store shows at least one module; without, no closing can start. */
  hasModules: boolean;
}

export interface ClosingStores {
  today: string;
  homeStoreId: string | null;
  stores: ClosingStore[];
}

export interface ClosingItem {
  id: string;
  title: string;
  hint: string | null;
  checked: boolean;
  checkedAt: string | null;
}

export interface ClosingModule {
  id: string;
  name: string;
  kind: ClosingModuleKind;
  embeddedKey: string | null;
  embeddedLabel: string | null;
  done: boolean;
  items: ClosingItem[];
}

export interface ClosingRun {
  id: string;
  storeId: string;
  storeNumber: string;
  storeName: string;
  day: string;
  startedAt: string;
  completedAt: string | null;
  completed: boolean;
  canComplete: boolean;
  modules: ClosingModule[];
}

export interface AdminItem {
  id: string;
  title: string;
  hint: string | null;
}

export interface AdminModule {
  id: string;
  name: string;
  kind: ClosingModuleKind;
  embeddedKey: string | null;
  embeddedLabel: string | null;
  position: number;
  items: AdminItem[];
  storeIds: string[];
}

export interface SaveModule {
  name: string;
  kind: ClosingModuleKind;
  embeddedKey: string | null;
  items: { id: string | null; title: string; hint: string | null }[];
}

export interface EmbeddedType {
  key: string;
  label: string;
}

export interface ManageStore {
  id: string;
  number: string;
  name: string;
}

/** The closing wizard of the portal service (`/api/closing`); answers come wrapped as `{success, data}`. Errors are left to the caller. */
@Injectable({ providedIn: 'root' })
export class ClosingApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  private url(path: string): string {
    return this.config.url('portal', `/api/closing${path}`);
  }

  private get<T>(path: string): Promise<T> {
    return firstValueFrom(this.http.get<Envelope<T>>(this.url(path)).pipe(map((a) => a.data)));
  }

  private send<T>(method: 'post' | 'put', path: string, body: unknown = null): Promise<T> {
    return firstValueFrom(this.http.request<Envelope<T>>(method, this.url(path), { body }).pipe(map((a) => a.data)));
  }

  stores(): Promise<ClosingStores> {
    return this.get('/stores');
  }

  /** Starts today's closing of the store or returns the one under way. */
  start(storeId: string): Promise<ClosingRun> {
    return this.send('post', `/stores/${storeId}/run`);
  }

  setChecked(runId: string, itemId: string, checked: boolean): Promise<ClosingRun> {
    return this.send('put', `/runs/${runId}/items/${itemId}`, { checked });
  }

  /** The embedded change money module: rolls by cent value and the other cash, like the page "Wechselgeld zählen". */
  submitChangeCount(runId: string, rolls: Record<string, number>, otherAmount: number): Promise<{ correction: boolean }> {
    return this.send('post', `/runs/${runId}/change-count`, { rolls, otherAmount });
  }

  /** The embedded lottery stock module: values by field key like the page "Losbestand erfassen". */
  submitLotteryStock(runId: string, values: Record<string, number>): Promise<{ correction: boolean }> {
    return this.send('post', `/runs/${runId}/lottery-stock`, { values });
  }

  /** The embedded money count module: number of notes by field key like the page "Geldzählung". */
  submitMoneyCount(runId: string, values: Record<string, number>): Promise<{ correction: boolean }> {
    return this.send('post', `/runs/${runId}/money-count`, { values });
  }

  /** The signature (a PNG data URL), only when everything else is done; answers with the run. */
  submitSignature(runId: string, signature: string): Promise<ClosingRun> {
    return this.send('post', `/runs/${runId}/signature`, { signature });
  }

  run(runId: string): Promise<ClosingRun> {
    return this.get(`/runs/${runId}`);
  }

  complete(runId: string): Promise<ClosingRun> {
    return this.send('post', `/runs/${runId}/complete`);
  }

  // ------------------------------------------------------------------ maintaining

  modules(): Promise<AdminModule[]> {
    return this.get('/modules');
  }

  embeddedTypes(): Promise<EmbeddedType[]> {
    return this.get('/embedded-types');
  }

  manageStores(): Promise<ManageStore[]> {
    return this.get('/manage/stores');
  }

  createModule(module: SaveModule): Promise<AdminModule> {
    return this.send('post', '/modules', module);
  }

  updateModule(id: string, module: SaveModule): Promise<AdminModule> {
    return this.send('put', `/modules/${id}`, module);
  }

  deleteModule(id: string): Promise<unknown> {
    return firstValueFrom(this.http.delete(this.url(`/modules/${id}`)));
  }

  setOrder(moduleIds: string[]): Promise<AdminModule[]> {
    return this.send('put', '/modules/order', { moduleIds });
  }

  setStores(id: string, storeIds: string[]): Promise<AdminModule> {
    return this.send('put', `/modules/${id}/stores`, { storeIds });
  }
}

/** What is still open in a run, for the last step: the title of every module that is not done. */
export function openModules(run: ClosingRun): ClosingModule[] {
  return run.modules.filter((m) => !m.done);
}

/** The index of the step to show first: the first module that is not done, or the summary (the index after the last module) if all are. */
export function firstOpenStep(run: ClosingRun): number {
  const index = run.modules.findIndex((m) => !m.done);
  return index < 0 ? run.modules.length : index;
}

/** "3 von 5 Schritten erledigt". */
export function progressText(run: ClosingRun): string {
  const done = run.modules.filter((m) => m.done).length;
  return `${done} von ${run.modules.length} ${run.modules.length === 1 ? 'Schritt' : 'Schritten'} erledigt`;
}
