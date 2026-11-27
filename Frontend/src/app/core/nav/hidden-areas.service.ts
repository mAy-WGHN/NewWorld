import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom, map } from 'rxjs';
import { ConfigService } from '../config';

/**
 * The areas of the portal that are hidden for everybody (set by the administration, for example while the content of an area is not ready).
 * Hiding is only for the eyes: navigation, overview, search, start page and the address of the area. The services keep deciding who may do what.
 */
@Injectable({ providedIn: 'root' })
export class HiddenAreas {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  private readonly paths = signal<ReadonlySet<string>>(new Set());

  /** The paths (without a leading slash) that are hidden. */
  readonly hidden = this.paths.asReadonly();

  /** A failure leaves everything visible: an area is never lost because the list could not be read. */
  async load(): Promise<void> {
    try {
      this.paths.set(new Set(await this.get()));
    } catch {
      /* everything stays visible */
    }
  }

  async save(paths: readonly string[]): Promise<void> {
    const saved = await firstValueFrom(
      this.http.put<{ success: boolean; data: string[] }>(this.url(), { paths }).pipe(map((a) => a.data)),
    );
    this.paths.set(new Set(saved));
  }

  /** True for a path like `working-time` or `/working-time`. */
  isHidden(path: string): boolean {
    return this.paths().has(path.replace(/^\//, ''));
  }

  private url(): string {
    return this.config.url('portal', '/api/navigation/hidden');
  }

  private get(): Promise<string[]> {
    return firstValueFrom(this.http.get<{ success: boolean; data: string[] }>(this.url()).pipe(map((a) => a.data)));
  }
}
