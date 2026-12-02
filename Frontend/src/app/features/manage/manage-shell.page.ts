import { Component, computed, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { MANAGE_ITEMS, ManageItem } from '../../core/nav/nav-items';
import { PAGE_UI } from '../../shared/wghn/material';

/** The areas of "Verwalten" the person may open, in the order of the sub-navigation. */
export function visibleManageItems(has: (keys: readonly string[] | undefined) => boolean): ManageItem[] {
  return MANAGE_ITEMS.filter((i) => has(i.requires));
}

/**
 * "Verwalten" (decision 60): everything somebody sets up for others, behind one menu entry. This is the frame: a sub-navigation with the areas the person may open (every area
 * keeps its own privileges) and the area itself below. The screen only guides; the services check every request.
 */
@Component({
  selector: 'app-manage-shell',
  imports: [...PAGE_UI, RouterLink, RouterLinkActive, RouterOutlet],
  template: `
    <nav class="mb-5 flex flex-wrap gap-2" aria-label="Bereiche der Verwaltung" data-testid="manage-nav">
      <a mat-stroked-button routerLink="/manage" routerLinkActive="bg-primary-container" [routerLinkActiveOptions]="{ exact: true }" data-testid="manage-link-overview">Übersicht</a>
      @for (item of items(); track item.path) {
        <a mat-stroked-button [routerLink]="'/' + item.path" routerLinkActive="bg-primary-container" [attr.data-testid]="'manage-link-' + item.path.slice(7)">{{ item.label }}</a>
      }
    </nav>
    <router-outlet />
  `,
})
export class ManageShellPage {
  private readonly auth = inject(AuthService);

  protected readonly items = computed(() => visibleManageItems((keys) => this.auth.privileges().hasAny(keys)));
}
