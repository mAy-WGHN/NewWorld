import { Component, computed, inject } from '@angular/core';
import { MatExpansionModule } from '@angular/material/expansion';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { FavoritesService } from '../../core/favorites.service';
import { HiddenAreas } from '../../core/nav/hidden-areas.service';
import { GROUP_ICONS, areaIcon, visibleNav } from '../../core/nav/nav-items';
import { PAGE_UI } from '../../shared/wghn/material';

/** Every area this person may open, grouped, with a star to pin it; below the own privileges. */
@Component({
  selector: 'app-areas',
  imports: [RouterLink, MatExpansionModule, ...PAGE_UI],
  templateUrl: './areas.html',
})
export class AreasPage {
  private readonly auth = inject(AuthService);
  protected readonly favorites = inject(FavoritesService);
  private readonly hiddenAreas = inject(HiddenAreas);

  protected readonly groups = computed(() => visibleNav(this.auth.privileges(), this.hiddenAreas.hidden()));
  protected readonly roles = this.auth.roles;
  protected readonly icon = areaIcon;
  protected readonly groupIcon = (title: string): string => GROUP_ICONS[title] ?? 'folder';
  protected readonly privilegeCount = computed(() => this.auth.privileges().grants.length);

  /** Privileges grouped by their first key segment ("absence", "employee", ...). */
  protected readonly byArea = computed(() => {
    const groups = new Map<string, string[]>();
    for (const grant of this.auth.privileges().grants) {
      const area = grant.key.split(':')[0];
      groups.set(area, [...(groups.get(area) ?? []), grant.key]);
    }
    return [...groups.entries()].sort(([a], [b]) => a.localeCompare(b));
  });
}
