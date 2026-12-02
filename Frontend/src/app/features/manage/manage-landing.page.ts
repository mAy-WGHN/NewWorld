import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { areaIcon } from '../../core/nav/nav-items';
import { PAGE_UI } from '../../shared/wghn/material';
import { visibleManageItems } from './manage-shell.page';

/** The start of "Verwalten": the areas the person may open, each with a short description. */
@Component({
  selector: 'app-manage-landing',
  imports: [...PAGE_UI, RouterLink],
  template: `
    <p class="m-0 mb-1 text-xs font-semibold uppercase tracking-widest text-on-surface-variant">Verwaltung</p>
    <wghn-page-head title="Verwalten" />
    <p class="m-0 mb-5 text-on-surface-variant">Alles, was du für andere einstellst. Du siehst die Bereiche, für die du Rechte hast.</p>

    @if (items().length === 0) {
      <p class="m-0 text-on-surface-variant" data-testid="nothing">Für dich ist kein Bereich freigegeben.</p>
    } @else {
      <ul class="m-0 grid list-none gap-3 p-0 sm:grid-cols-2 lg:grid-cols-3" data-testid="manage-cards">
        @for (item of items(); track item.path) {
          <li>
            <a class="flex h-full gap-3 rounded-2xl border border-outline-variant bg-surface-container-low px-4 py-3 text-inherit no-underline hover:bg-surface-container" [routerLink]="'/' + item.path" data-testid="manage-card">
              <mat-icon aria-hidden="true">{{ icon(item.path) }}</mat-icon>
              <span>
                <strong class="block">{{ item.label }}</strong>
                <small class="text-on-surface-variant">{{ item.about }}</small>
              </span>
            </a>
          </li>
        }
      </ul>
    }
  `,
})
export class ManageLandingPage {
  private readonly auth = inject(AuthService);

  protected readonly icon = areaIcon;
  protected readonly items = computed(() => visibleManageItems((keys) => this.auth.privileges().hasAny(keys)));
}
