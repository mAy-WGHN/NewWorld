import { Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { AppUpdateService } from './core/app-update.service';
import { ThemeService } from './core/theme.service';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet],
  template: '<router-outlet />',
})
export class App {
  // Created here so the saved light/dark choice applies on every page, also the login.
  private readonly theme = inject(ThemeService);

  constructor() {
    inject(AppUpdateService).start();
  }
}
