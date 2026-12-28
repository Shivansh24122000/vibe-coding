import { inject } from '@angular/core';
import {
  ActivatedRouteSnapshot,
  CanActivateFn,
  Router,
  RouterStateSnapshot,
  UrlTree,
} from '@angular/router';
import { AuthService } from './auth.service';

async function ensureInitialized(auth: AuthService): Promise<void> {
  if (!auth.initialized()) {
    await auth.initialize();
  }
}

function requireLogin(
  auth: AuthService,
  router: Router,
  state: RouterStateSnapshot,
): UrlTree | null {
  if (auth.isAuthenticated()) {
    return null;
  }

  return router.createUrlTree(['/auth/login'], {
    queryParams: { returnUrl: state.url },
  });
}

/**
 * Allows authenticated users only. Unauthenticated visitors are sent to /auth/login with a
 * returnUrl; the API still enforces every protected call.
 */
export const authGuard: CanActivateFn = async (_route, state) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  await ensureInitialized(auth);
  return requireLogin(auth, router, state) ?? true;
};

/** Keeps signed-in users away from /auth/login and /auth/register. */
export const guestGuard: CanActivateFn = async () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  await ensureInitialized(auth);
  if (!auth.isAuthenticated()) {
    return true;
  }

  return router.createUrlTree([auth.homeRoute()]);
};

/** Candidate portal guard: requires authentication and the candidate-only profile. */
export const candidateGuard: CanActivateFn = async (_route, state) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  await ensureInitialized(auth);
  const login = requireLogin(auth, router, state);
  if (login) {
    return login;
  }

  return auth.isCandidate() ? true : router.createUrlTree(['/forbidden']);
};

/** Internal staff shell guard: requires authentication and a non-candidate-only profile. */
export const staffGuard: CanActivateFn = async (_route, state) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  await ensureInitialized(auth);
  const login = requireLogin(auth, router, state);
  if (login) {
    return login;
  }

  return auth.isStaff() ? true : router.createUrlTree(['/candidate']);
};

/**
 * Permission guard driven by `/auth/me` permissions. Supports "any" (default) or "all" matching.
 */
export function permissionGuard(
  required: string | readonly string[],
  mode: 'any' | 'all' = 'any',
): CanActivateFn {
  const codes = Array.isArray(required) ? required : [required];

  return async (_route: ActivatedRouteSnapshot, state: RouterStateSnapshot) => {
    const auth = inject(AuthService);
    const router = inject(Router);
    await ensureInitialized(auth);
    const login = requireLogin(auth, router, state);
    if (login) {
      return login;
    }

    const allowed =
      mode === 'all' ? auth.hasAllPermissions(codes) : auth.hasAnyPermission(codes);
    return allowed ? true : router.createUrlTree(['/forbidden']);
  };
}

/** Role guard for routes restricted to a set of roles. */
export function roleGuard(roles: string | readonly string[]): CanActivateFn {
  const allowedRoles = Array.isArray(roles) ? roles : [roles];

  return async (_route: ActivatedRouteSnapshot, state: RouterStateSnapshot) => {
    const auth = inject(AuthService);
    const router = inject(Router);
    await ensureInitialized(auth);
    const login = requireLogin(auth, router, state);
    if (login) {
      return login;
    }

    return allowedRoles.some((role) => auth.hasRole(role))
      ? true
      : router.createUrlTree(['/forbidden']);
  };
}
