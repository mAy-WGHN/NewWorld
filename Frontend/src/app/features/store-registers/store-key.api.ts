import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom, map } from 'rxjs';
import { ConfigService } from '../../core/config';

interface Envelope<T> {
  success: boolean;
  data: T;
}

export interface StoreKeyPerson {
  id: string;
  name: string;
  /** The person has left the company: the key has to be asked for. */
  left: boolean;
}

/** A handover that waits for the confirmation of the recipient. */
export interface StoreKeyPending {
  id: string;
  toId: string;
  toName: string | null;
  requestedAt: string;
}

/** The digital key of a physical key of a store with its holder (`null` if nobody holds it) and an open handover, if any. */
export interface StoreKey {
  id: string;
  storeId: string;
  storeNumber: string;
  storeName: string;
  name: string;
  active: boolean;
  holder: StoreKeyPerson | null;
  holderSince: string | null;
  pending: StoreKeyPending | null;
}

/** A key that is handed over to the person and waits for their confirmation. */
export interface StoreKeyIncoming {
  transferId: string;
  keyId: string;
  keyName: string;
  storeId: string;
  storeNumber: string;
  storeName: string;
  fromId: string;
  fromName: string | null;
  requestedAt: string;
}

export interface StoreKeyMine {
  held: StoreKey[];
  incoming: StoreKeyIncoming[];
}

export type StoreKeyTransferStatus = 'Pending' | 'Accepted' | 'Declined' | 'Cancelled' | 'Assigned';

export interface StoreKeyTransfer {
  id: string;
  status: StoreKeyTransferStatus;
  fromId: string | null;
  fromName: string | null;
  toId: string;
  toName: string | null;
  requestedAt: string;
  requestedByName: string | null;
  respondedAt: string | null;
}

export interface StoreKeyPersonHit {
  id: string;
  name: string;
  /** Class 1; shown next to the name so that people with the same name can be told apart. */
  personnelNumber?: string;
}

/** What happened to a step, in words for the history. */
export function transferText(t: StoreKeyTransfer): string {
  const from = t.fromName ?? (t.fromId ? 'gelöschte Person' : null);
  const to = t.toName ?? 'gelöschte Person';
  switch (t.status) {
    case 'Assigned':
      return from ? `Von der Verwaltung von ${from} auf ${to} gesetzt` : `Von der Verwaltung an ${to} vergeben`;
    case 'Accepted':
      return `${from ?? '–'} → ${to}: übergeben und bestätigt`;
    case 'Declined':
      return `${from ?? '–'} → ${to}: Übergabe abgelehnt`;
    case 'Cancelled':
      return `${from ?? '–'} → ${to}: Übergabe zurückgenommen`;
    default:
      return `${from ?? '–'} → ${to}: wartet auf Bestätigung`;
  }
}

/** What is wrong with a person's search text before the service says it, or `null`. */
export function searchProblem(text: string): string | null {
  return text.trim().length < 2 ? 'Bitte mindestens zwei Zeichen des Namens oder die Personalnummer eingeben.' : null;
}

/**
 * The digital keys (`/api/store-keys`): everybody sees and hands over their own keys (privilege `storekey:handover-own`), the readers see who holds which key
 * (`storekey:read`), the Head Office maintains them under Verwalten (`storeregister:manage`). Answers come wrapped as `{success, data}`; errors are left to the caller.
 */
@Injectable({ providedIn: 'root' })
export class StoreKeyApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  private url(path = ''): string {
    return this.config.url('portal', `/api/store-keys${path}`);
  }

  private post<T>(path: string, body: unknown = {}): Promise<T> {
    return firstValueFrom(this.http.post<Envelope<T>>(this.url(path), body).pipe(map((a) => a.data)));
  }

  mine(): Promise<StoreKeyMine> {
    return firstValueFrom(this.http.get<Envelope<StoreKeyMine>>(this.url('/mine')).pipe(map((a) => a.data)));
  }

  /** All keys of the stores the person may read (inactive ones included). */
  list(storeId?: string): Promise<StoreKey[]> {
    const params = storeId ? new HttpParams().set('storeId', storeId) : undefined;
    return firstValueFrom(this.http.get<Envelope<StoreKey[]>>(this.url(), { params }).pipe(map((a) => a.data)));
  }

  /** The active keys of the person's own main store (who holds them), for everybody. */
  ownStore(): Promise<StoreKey[]> {
    return firstValueFrom(this.http.get<Envelope<StoreKey[]>>(this.url('/own-store')).pipe(map((a) => a.data)));
  }

  history(keyId: string): Promise<StoreKeyTransfer[]> {
    return firstValueFrom(this.http.get<Envelope<StoreKeyTransfer[]>>(this.url(`/${keyId}/history`)).pipe(map((a) => a.data)));
  }

  people(query: string, includeMe = false): Promise<StoreKeyPersonHit[]> {
    let params = new HttpParams().set('query', query);
    if (includeMe) {
      params = params.set('includeMe', 'true');
    }
    return firstValueFrom(this.http.get<Envelope<StoreKeyPersonHit[]>>(this.url('/people'), { params }).pipe(map((a) => a.data)));
  }

  handOver(keyId: string, toEmployeeId: string): Promise<StoreKeyPending> {
    return this.post(`/${keyId}/handover`, { toEmployeeId });
  }

  accept(transferId: string): Promise<unknown> {
    return this.post(`/transfers/${transferId}/accept`);
  }

  decline(transferId: string): Promise<unknown> {
    return this.post(`/transfers/${transferId}/decline`);
  }

  cancel(transferId: string): Promise<unknown> {
    return this.post(`/transfers/${transferId}/cancel`);
  }

  // ---- Verwalten

  create(storeId: string, name: string, holderId?: string): Promise<StoreKey> {
    return this.post('', { storeId, name, holderId: holderId ?? null });
  }

  update(id: string, change: { name?: string; active?: boolean }): Promise<StoreKey> {
    return firstValueFrom(this.http.put<Envelope<StoreKey>>(this.url(`/${id}`), change).pipe(map((a) => a.data)));
  }

  assign(id: string, employeeId: string): Promise<StoreKey> {
    return this.post(`/${id}/assign`, { employeeId });
  }
}
