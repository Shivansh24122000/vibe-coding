import {
  HttpErrorResponse,
  HttpInterceptorFn,
  HttpRequest,
} from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, from, switchMap, throwError } from 'rxjs';
import { ApiProblem } from './api-problem';
import {
  AUTH_COOKIES,
  AUTH_SKIP_INTERCEPTOR,
  AuthService,
  readCookie,
} from './auth.service';

const RETRIED = Symbol('auth-retried');
const SAFE_RETRY_METHODS = new Set(['GET', 'HEAD', 'OPTIONS']);
const CSRF_PROTECTED_PATHS = ['/api/v1/auth/refresh', '/api/v1/auth/logout'];

/**
 * Adds the in-memory bearer token, attaches the CSRF header for cookie-authenticated auth
 * endpoints, normalizes failures to Problem Details (`ApiProblem`), and performs a single
 * retry after a single-flight refresh for eligible safe 401 responses. Failed writes (POST,
 * PUT, PATCH, DELETE) are never retried automatically.
 */
export const authInterceptor: HttpInterceptorFn = (request, next) => {
  const auth = inject(AuthService);
  let outgoing = request;

  if (isCsrfProtected(outgoing.url)) {
    const csrf = readCookie(AUTH_COOKIES.csrf);
    const headers: Record<string, string> = {};
    if (csrf) {
      headers[AUTH_COOKIES.csrfHeader] = csrf;
    }

    outgoing = outgoing.clone({
      setHeaders: headers,
      withCredentials: true,
    });
  }

  if (!outgoing.context.get(AUTH_SKIP_INTERCEPTOR)) {
    const token = auth.accessToken();
    if (token) {
      outgoing = outgoing.clone({
        setHeaders: { Authorization: `Bearer ${token}` },
      });
    }
  }

  return next(outgoing).pipe(
    catchError((error: unknown) => {
      const canRefresh =
        error instanceof HttpErrorResponse &&
        error.status === 401 &&
        !outgoing.context.get(AUTH_SKIP_INTERCEPTOR) &&
        !isRetried(outgoing) &&
        SAFE_RETRY_METHODS.has(outgoing.method.toUpperCase()) &&
        !outgoing.url.includes('/api/v1/auth/refresh') &&
        !outgoing.url.includes('/api/v1/auth/logout');

      if (!canRefresh) {
        return throwError(() => ApiProblem.fromHttpError(error));
      }

      return from(auth.refreshSession()).pipe(
        switchMap((newToken) => {
          if (!newToken) {
            return throwError(() => ApiProblem.fromHttpError(error));
          }

          const retried = outgoing.clone({
            setHeaders: { Authorization: `Bearer ${newToken}` },
          });
          markRetried(retried);
          return next(retried).pipe(
            catchError((retryError: unknown) =>
              throwError(() => ApiProblem.fromHttpError(retryError)),
            ),
          );
        }),
      );
    }),
  );
};

function isCsrfProtected(url: string): boolean {
  return CSRF_PROTECTED_PATHS.some((path) => url.endsWith(path) || url.includes(`${path}?`));
}

function markRetried(request: HttpRequest<unknown>): void {
  (request as HttpRequest<unknown> & { [RETRIED]?: boolean })[RETRIED] = true;
}

function isRetried(request: HttpRequest<unknown>): boolean {
  return (request as HttpRequest<unknown> & { [RETRIED]?: boolean })[RETRIED] === true;
}
