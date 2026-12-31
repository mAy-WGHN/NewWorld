import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom, map } from 'rxjs';
import { ConfigService } from '../../core/config';
import { StoreKey } from './store-key.api';

interface Envelope<T> {
  success: boolean;
  data: T;
}

export type StoreRegisterKind = 'register' | 'keybox';

/** One register or key box of a store as the Head Office maintains it. */
export interface StoreRegister {
  id: string;
  storeId: string;
  storeNumber: string;
  storeName: string;
  name: string;
  kind: StoreRegisterKind;
  active: boolean;
}

export interface StoreRegisterStore {
  id: string;
  number: string;
  name: string;
  /** Short code of the store in BC ("HO"), if it is maintained. */
  code?: string | null;
}

/** A short code and the store it stands for. */
export interface StoreCode {
  code: string;
  storeNumber: string;
  storeName: string;
}

/** What `GET /api/store-registers` answers: the stores the person may maintain and their entries (inactive ones included). */
export interface StoreRegisterList {
  stores: StoreRegisterStore[];
  items: StoreRegister[];
  /** The digital keys with their holders (decision 67). */
  keys: StoreKey[];
}

export const MAX_NAME_LENGTH = 100;
export const MAX_CODE_LENGTH = 20;

export function kindName(kind: StoreRegisterKind): string {
  return kind === 'keybox' ? 'Schlüsselbehälter' : 'Kasse';
}

/** What is wrong with a name before the service says it, or `null` (German text). */
export function nameProblem(name: string): string | null {
  const trimmed = name.trim();
  if (!trimmed) {
    return 'Bitte einen Namen angeben, zum Beispiel „Kasse 1“.';
  }
  if (trimmed.length > MAX_NAME_LENGTH) {
    return `Der Name darf höchstens ${MAX_NAME_LENGTH} Zeichen lang sein.`;
  }
  return null;
}

/** The registers and the key box of the stores (`/api/store-registers`, privilege `storeregister:manage`); answers come wrapped as `{success, data}`. Errors are left to the caller. */
@Injectable({ providedIn: 'root' })
export class StoreRegisterApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  private url(path = ''): string {
    return this.config.url('portal', `/api/store-registers${path}`);
  }

  list(storeId?: string): Promise<StoreRegisterList> {
    const params = storeId ? new HttpParams().set('storeId', storeId) : undefined;
    return firstValueFrom(this.http.get<Envelope<StoreRegisterList>>(this.url(), { params }).pipe(map((a) => a.data)));
  }

  /** The short codes of all stores; every signed-in person may read them. */
  codes(): Promise<StoreCode[]> {
    return firstValueFrom(this.http.get<Envelope<StoreCode[]>>(this.config.url('portal', '/api/store-codes')).pipe(map((a) => a.data)));
  }

  /** All or nothing; an empty code removes it. */
  async saveCodes(items: { storeId: string; code: string }[]): Promise<void> {
    await firstValueFrom(this.http.put(this.config.url('portal', '/api/store-codes'), { items }));
  }

  create(storeId: string, name: string, kind: StoreRegisterKind): Promise<StoreRegister> {
    return firstValueFrom(this.http.post<Envelope<StoreRegister>>(this.url(), { storeId, name, kind }).pipe(map((a) => a.data)));
  }

  /** Renames and/or (de)activates; the kind never changes and there is no delete. */
  update(id: string, change: { name?: string; active?: boolean }): Promise<StoreRegister> {
    return firstValueFrom(this.http.put<Envelope<StoreRegister>>(this.url(`/${id}`), change).pipe(map((a) => a.data)));
  }
}
