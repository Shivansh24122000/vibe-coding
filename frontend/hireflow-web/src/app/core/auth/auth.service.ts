import { HttpClient, HttpContext, HttpContextToken, HttpHeaders } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ApiProblem } from './api-problem';
import { AuthMe, LoginResponse, RefreshResponse } from './auth.models';

export const AUTH_SKIP_INTERCEPTOR = new HttpContextToken<boolean>(() => false);

export const AUTH_COOKIES = {
  csrf: 'hf_csrf',
  csrfHeader: 'X-CSRF-Token',
} as const;

export function readCookie(name: string): string | null {
  if (typeof document === 'undefined') {
    return null;
  }

  const prefix = `${name}=`;
  for (const part of document.cookie.split(';')) {
    const trimmed = part.trim();
    if (trimmed.startsWith(prefix)) {
      return decodeURIComponent(trimmed.slice(prefix.length));
    }
  }

  return null;
}

/**
 * Session state holder. The access token lives only in this in-memory signal and is never
 * written to localStorage, sessionStorage or a query string. Refresh and CSRF tokens stay in
 * HttpOnly/readable cookies managed by the API.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly accessTokenSignal = signal<string | null>(null);
  private readonly meSignal = signal<AuthMe | null>(null);
  private readonly initializedSignal = signal(false);
  private refreshInFlight: Promise<string | null> | null = null;
  private initializeInFlight: Promise<void> | null = null;

  readonly accessToken = this.accessTokenSignal.asReadonly();
  readonly me = this.meSignal.asReadonly();
  readonly initialized = this.initializedSignal.asReadonly();
  readonly roles = computed(() => this.meSignal()?.roles ?? []);
  readonly permissions = computed(() => this.meSignal()?.permissions ?? []);
  readonly displayName = computed(() => this.meSignal()?.displayName ?? '');
  readonly isAuthenticated = computed(
    () => this.accessTokenSignal() !== null && this.meSignal() !== null,
  );
  readonly isCandidate = computed(() => this.meSignal()?.scope.candidateOnly ?? false);
  readonly isStaff = computed(
    () => (this.meSignal()?.roles.length ?? 0) > 0 && !this.isCandidate(),
  );

  /**
   * Restores a session from the refresh cookie (if a CSRF cookie is present) during application
   * bootstrap. Failures leave the visitor anonymous.
   */
  initialize(): Promise<void> {
    if (this.initializedSignal()) {
      return Promise.resolve();
    }

    if (this.initializeInFlight) {
      return this.initializeInFlight;
    }

    this.initializeInFlight = (async () => {
      try {
        if (readCookie(AUTH_COOKIES.csrf)) {
          const token = await this.refreshSession();
          if (token) {
            await this.loadMe();
          }
        }
      } catch {
        this.clearSession();
      } finally {
        this.initializedSignal.set(true);
        this.initializeInFlight = null;
      }
    })();

    return this.initializeInFlight;
  }

  async login(email: string, password: string): Promise<AuthMe> {
    const response = await firstValueFrom(
      this.http.post<LoginResponse>(
        '/api/v1/auth/login',
        { email, password },
        {
          context: new HttpContext().set(AUTH_SKIP_INTERCEPTOR, true),
          withCredentials: true,
        },
      ),
    );
    this.accessTokenSignal.set(response.accessToken);
    return this.loadMe();
  }

  async register(
    fullName: string,
    email: string,
    password: string,
  ): Promise<{ userId: string }> {
    return firstValueFrom(
      this.http.post<{ userId: string }>(
        '/api/v1/auth/register',
        { fullName, email, password },
        { context: new HttpContext().set(AUTH_SKIP_INTERCEPTOR, true) },
      ),
    );
  }

  async loadMe(): Promise<AuthMe> {
    const me = await firstValueFrom(this.http.get<AuthMe>('/api/v1/auth/me'));
    if (!me || !Array.isArray(me.permissions) || !Array.isArray(me.roles)) {
      this.clearSession();
      throw new ApiProblem({
        status: 500,
        code: 'AUTH_PROFILE_INVALID',
        title: 'Session error',
        detail: 'The account profile could not be loaded.',
      });
    }

    this.meSignal.set(me);
    return me;
  }

  /**
   * Single-flight refresh: concurrent callers share one refresh request and promise. The CSRF
   * header is attached by the auth interceptor from the readable hf_csrf cookie.
   */
  refreshSession(): Promise<string | null> {
    if (this.refreshInFlight) {
      return this.refreshInFlight;
    }

    this.refreshInFlight = (async () => {
      try {
        const response = await firstValueFrom(
          this.http.post<RefreshResponse>(
            '/api/v1/auth/refresh',
            {},
            {
              context: new HttpContext().set(AUTH_SKIP_INTERCEPTOR, true),
              withCredentials: true,
            },
          ),
        );
        this.accessTokenSignal.set(response.accessToken);
        return response.accessToken;
      } catch {
        this.clearSession();
        return null;
      } finally {
        this.refreshInFlight = null;
      }
    })();

    return this.refreshInFlight;
  }

  async logout(): Promise<void> {
    try {
      await firstValueFrom(
        this.http.post<void>(
          '/api/v1/auth/logout',
          {},
          {
            context: new HttpContext().set(AUTH_SKIP_INTERCEPTOR, true),
            withCredentials: true,
          },
        ),
      );
    } catch {
      // Clear local state even when the server session was already revoked or unreachable.
    } finally {
      this.clearSession();
    }
  }

  clearSession(): void {
    this.accessTokenSignal.set(null);
    this.meSignal.set(null);
  }

  hasPermission(permission: string): boolean {
    return this.permissions().includes(permission);
  }

  hasAnyPermission(permissions: readonly string[]): boolean {
    return permissions.some((permission) => this.hasPermission(permission));
  }

  hasAllPermissions(permissions: readonly string[]): boolean {
    return permissions.every((permission) => this.hasPermission(permission));
  }

  hasRole(role: string): boolean {
    return this.roles().includes(role);
  }

  homeRoute(): string {
    const me = this.meSignal();
    if (!me) {
      return '/careers';
    }

    return me.scope.candidateOnly ? '/candidate' : '/staff';
  }

  csrfHeaders(): HttpHeaders {
    const csrf = readCookie(AUTH_COOKIES.csrf);
    return csrf ? new HttpHeaders({ [AUTH_COOKIES.csrfHeader]: csrf }) : new HttpHeaders();
  }
}
