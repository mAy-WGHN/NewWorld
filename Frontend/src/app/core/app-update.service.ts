import { Injectable, inject } from '@angular/core';
import { MatSnackBar } from '@angular/material/snack-bar';
import { SwUpdate } from '@angular/service-worker';

/**
 * Tells the user when a new version of the app is ready (service worker, production build only).
 * The new version is only activated by an explicit reload, so no form is lost unexpectedly.
 */
@Injectable({ providedIn: 'root' })
export class AppUpdateService {
  // Optional: absent in tests and when no service worker is provided.
  private readonly updates = inject(SwUpdate, { optional: true });
  private readonly snackBar = inject(MatSnackBar);

  start(): void {
    if (!this.updates?.isEnabled) return;
    this.updates.versionUpdates.subscribe((event) => {
      if (event.type !== 'VERSION_READY') return;
      this.snackBar
        .open('Eine neue Version des Portals ist verfügbar.', 'Neu laden', { horizontalPosition: 'end', verticalPosition: 'bottom' })
        .onAction()
        .subscribe(() => document.location.reload());
    });
    // Check now and then, also for tabs that stay open for days.
    setInterval(() => void this.updates!.checkForUpdate().catch(() => undefined), 60 * 60 * 1000);
  }
}
