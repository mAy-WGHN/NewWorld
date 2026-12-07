import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { MatPaginatorIntl } from '@angular/material/paginator';
import { GermanPaginatorIntl } from './shared/wghn/table-state';
import { ApplicationConfig, inject, isDevMode, provideAppInitializer, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideServiceWorker } from '@angular/service-worker';
import { provideRouter } from '@angular/router';
import { routes } from './app.routes';
import { AuthService } from './core/auth/auth.service';
import { authInterceptor } from './core/auth/auth.interceptor';
import { ConfigService } from './core/config';

export const appConfig: ApplicationConfig = {
  providers: [
    { provide: MatPaginatorIntl, useClass: GermanPaginatorIntl },
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes),
    // PWA: only active in the production build (angular.json: serviceWorker), registered once the app is stable.
    provideServiceWorker('ngsw-worker.js', { enabled: !isDevMode(), registrationStrategy: 'registerWhenStable:30000' }),
    provideHttpClient(withInterceptors([authInterceptor])),
    // Before the first page: read config.json, then restore a running session from the refresh token.
    provideAppInitializer(async () => {
      // inject() only works before the first await
      const config = inject(ConfigService);
      const auth = inject(AuthService);
      await config.load();
      await auth.restore();
    }),
  ],
};
