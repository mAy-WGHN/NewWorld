import { Component, DestroyRef, ElementRef, computed, inject, signal } from '@angular/core';
import { MatAutocompleteModule, MatAutocompleteSelectedEvent } from '@angular/material/autocomplete';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { Router } from '@angular/router';
import { AuthService } from '../core/auth/auth.service';
import { HiddenAreas } from '../core/nav/hidden-areas.service';
import { NavItem, visibleItems } from '../core/nav/nav-items';
import { searchAreas } from '../core/nav/search';

/**
 * Strg+Umschalt+F (Mac: Cmd+Umschalt+F) focuses the search from anywhere in the app.
 * Layout independent (`code`), either Shift key (a keydown does not tell which one), no Alt, no repeat.
 */
export function isSearchShortcut(event: KeyboardEvent): boolean {
  return event.code === 'KeyF' && event.shiftKey && (event.ctrlKey || event.metaKey) && !event.altKey && !event.repeat && !event.isComposing;
}

/** "Was möchtest du erledigen?": finds the areas the person may open, by name or by what people call them. */
@Component({
  selector: 'app-search-box',
  imports: [MatAutocompleteModule, MatFormFieldModule, MatIconModule, MatInputModule],
  templateUrl: './search-box.html',
})
export class SearchBox {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly hiddenAreas = inject(HiddenAreas);

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  protected readonly query = signal('');

  constructor() {
    // Capture phase on the document: components that stop the event further down cannot swallow the shortcut.
    const onKey = (event: KeyboardEvent): void => {
      if (!isSearchShortcut(event)) return;
      const input = this.host.nativeElement.querySelector<HTMLInputElement>('input');
      if (!input) return;
      event.preventDefault(); // replaces the browser's own "search in page" variants
      event.stopPropagation();
      input.focus();
      input.select();
    };
    document.addEventListener('keydown', onKey, { capture: true });
    inject(DestroyRef).onDestroy(() => document.removeEventListener('keydown', onKey, { capture: true }));
  }

  private readonly items = computed(() => visibleItems(this.auth.privileges(), this.hiddenAreas.hidden()));
  protected readonly results = computed(() => searchAreas(this.query(), this.items()).slice(0, 6));

  /** A few examples from the areas this person really has. */
  protected readonly examples = computed(() => {
    const labels = this.items()
      .filter((i) => i.keywords?.length)
      .slice(0, 3)
      .map((i) => i.label);
    return labels.length ? `z. B. ${labels.join(', ')} …` : '';
  });

  /** The field stays empty after a choice (the options are objects, they must not be written into it). */
  protected readonly display = (): string => '';

  protected onInput(event: Event): void {
    this.query.set((event.target as HTMLInputElement).value);
  }

  protected async choose(event: MatAutocompleteSelectedEvent): Promise<void> {
    const item = event.option.value as NavItem;
    this.query.set('');
    await this.router.navigateByUrl('/' + item.path);
  }
}
