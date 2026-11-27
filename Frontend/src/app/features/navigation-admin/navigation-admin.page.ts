import { Component, computed, inject, signal } from '@angular/core';
import { ActionState } from '../../shared/wghn/action-state';
import { PAGE_UI } from '../../shared/wghn/material';
import { HiddenAreas } from '../../core/nav/hidden-areas.service';
import { NAV } from '../../core/nav/nav-items';

/** This page itself and the pages for the administration are never hidden: otherwise nobody could undo it. */
const ALWAYS_VISIBLE = (path: string): boolean => path.startsWith('admin/');

/**
 * "Bereiche ein- und ausblenden": the administration decides which areas of the portal everybody can see, for example while the content of an area is not
 * ready. A hidden area disappears from the navigation, the overview, the search, the start page and the address. It is no protection: the services keep
 * deciding who may do what, and the pages for the administration cannot be hidden.
 */
@Component({
  selector: 'app-navigation-admin',
  imports: [...PAGE_UI],
  template: `
    <p class="m-0 mb-1 text-xs font-semibold uppercase tracking-widest text-on-surface-variant">Verwaltung</p>
    <wghn-page-head title="Bereiche ein- und ausblenden" />
    <p class="m-0 mb-5 text-on-surface-variant">
      Ein ausgeblendeter Bereich verschwindet für alle aus Navigation, Übersicht, Suche und Startseite. Das ist nur eine Anzeige-Einstellung, die Rechte ändern sich nicht.
    </p>
    <wghn-action-messages [state]="action" />
    <form (submit)="$event.preventDefault(); save()" data-testid="form">
      @for (group of groups; track group.title) {
        <fieldset class="mb-5 rounded-2xl border border-outline-variant bg-surface-container-low px-5 py-4">
          <legend class="px-2 text-lg font-medium">{{ group.title }}</legend>
          @for (item of group.items; track item.path) {
            <label class="flex items-start gap-3 py-1.5" [attr.data-area]="item.path">
              <input type="checkbox" [checked]="!selected().has(item.path)" (change)="toggle(item.path, $any($event.target).checked)" />
              <span>
                <strong>{{ item.label }}</strong>
                @if (item.about) {
                  <small class="block text-on-surface-variant">{{ item.about }}</small>
                }
              </span>
            </label>
          }
        </fieldset>
      }
      <div class="flex items-center gap-3">
        <button mat-flat-button type="submit" data-testid="save" [disabled]="busy() || !changed()">Speichern</button>
        <span class="text-sm text-on-surface-variant" data-testid="summary">{{ selected().size === 0 ? 'Alle Bereiche sind sichtbar.' : selected().size + ' Bereich(e) ausgeblendet.' }}</span>
      </div>
    </form>
  `,
})
export class NavigationAdminPage {
  private readonly areas = inject(HiddenAreas);

  protected readonly action = new ActionState();
  protected readonly busy = this.action.busy;

  /** Every area that can be hidden, grouped as in the navigation. */
  protected readonly groups = NAV.map((g) => ({ title: g.title, items: g.items.filter((i) => !ALWAYS_VISIBLE(i.path)) })).filter((g) => g.items.length > 0);

  protected readonly selected = signal<ReadonlySet<string>>(new Set(this.areas.hidden()));
  protected readonly changed = computed(() => {
    const now = this.selected();
    const saved = this.areas.hidden();
    return now.size !== saved.size || [...now].some((p) => !saved.has(p));
  });

  constructor() {
    void this.areas.load().then(() => this.selected.set(new Set(this.areas.hidden())));
  }

  protected toggle(path: string, visible: boolean): void {
    this.selected.update((set) => {
      const next = new Set(set);
      if (visible) {
        next.delete(path);
      } else {
        next.add(path);
      }
      return next;
    });
  }

  protected async save(): Promise<void> {
    await this.action.run(() => this.areas.save([...this.selected()]), 'Die Einstellung ist gespeichert.');
  }
}
