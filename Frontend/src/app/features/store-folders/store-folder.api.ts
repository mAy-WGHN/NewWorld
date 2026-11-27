import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom, map } from 'rxjs';
import { ConfigService } from '../../core/config';

export interface StoreFolder {
  storeId: string;
  number: string;
  name: string;
  url: string;
  isOwn: boolean;
}

export interface StoreFolderList {
  canManage: boolean;
  items: StoreFolder[];
}

/** A store in the list for maintaining the links: with its link, or without. */
export interface StoreFolderAdmin {
  storeId: string;
  number: string;
  name: string;
  url: string | null;
}

interface Envelope<T> {
  success: boolean;
  data: T;
}

/** The links to the folders of the stores (`/api/store-folders`); answers come wrapped as `{success, data}`. */
@Injectable({ providedIn: 'root' })
export class StoreFolderApi {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  private url(path = ''): string {
    return this.config.url('portal', `/api/store-folders${path}`);
  }

  list(): Promise<StoreFolderList> {
    return firstValueFrom(this.http.get<Envelope<StoreFolderList>>(this.url()).pipe(map((a) => a.data)));
  }

  admin(): Promise<StoreFolderAdmin[]> {
    return firstValueFrom(this.http.get<Envelope<StoreFolderAdmin[]>>(this.url('/admin')).pipe(map((a) => a.data)));
  }

  save(storeId: string, url: string): Promise<unknown> {
    return firstValueFrom(this.http.put(this.url(`/${storeId}`), { url: url.trim() }));
  }

  remove(storeId: string): Promise<unknown> {
    return firstValueFrom(this.http.delete(this.url(`/${storeId}`)));
  }
}
