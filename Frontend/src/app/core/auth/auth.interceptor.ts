import { HttpContextToken, HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, from, switchMap, throwError } from 'rxjs';
import { ConfigService } from '../config';
import { AuthService } from './auth.service';
import { StepUpService, isSecondFactorRequired } from './step-up.service';

const withToken = (request: HttpRequest<unknown>, token: string | null) =>
  token ? request.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : request;

/** A request that brings its own token (the second sign-in of the time clock): no session token, no refresh, no redirect. */
export const OWN_CREDENTIALS = new HttpContextToken<boolean>(() => false);

/**
 * Adds the access token to calls to our own services. A 401 triggers one refresh and one retry; if the refresh token is rejected
 * the session ends and the person goes to the login page, if Access cannot be reached only the call fails. Login and refresh calls themselves are left alone.
 */
export const authInterceptor: HttpInterceptorFn = (request, next) => {
  const config = inject(ConfigService);
  const auth = inject(AuthService);
  const router = inject(Router);
  const stepUp = inject(StepUpService);

  if (request.context.get(OWN_CREDENTIALS) || !config.isServiceUrl(request.url) || request.url.includes('/api/auth/login') || request.url.includes('/api/auth/refresh')) {
    return next(request);
  }

  return next(withToken(request, auth.token)).pipe(
    catchError((error: unknown) => {
      if (isSecondFactorRequired(error) && !request.url.includes('/api/auth/step-up/')) {
        // A service wants the second factor: send the person to Microsoft and bring them back here.
        void stepUp.begin(router.url).catch(() => undefined);
        return throwError(() => error);
      }
      if (!(error instanceof HttpErrorResponse) || error.status !== 401) {
        return throwError(() => error);
      }
      return from(auth.refresh()).pipe(
        switchMap((refreshed) => {
          if (!refreshed) {
            // Access could not be reached: keep the session and only fail this call.
            if (auth.canRefresh) {
              return throwError(() => error);
            }
            auth.clear();
            void router.navigate(['/login'], { queryParams: { returnUrl: router.url } });
            return throwError(() => error);
          }
          return next(withToken(request, auth.token));
        }),
      );
    }),
  );
};
