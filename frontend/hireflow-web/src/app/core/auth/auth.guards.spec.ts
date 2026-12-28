import { provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import {
  ActivatedRouteSnapshot,
  provideRouter,
  Router,
  RouterStateSnapshot,
  UrlTree,
} from '@angular/router';
import { signal } from '@angular/core';
import {
  authGuard,
  candidateGuard,
  guestGuard,
  permissionGuard,
  roleGuard,
  staffGuard,
} from './auth.guards';
import { AuthService } from './auth.service';
import { filterMenuItems, STAFF_MENU } from './menu';
import { PermissionCodes } from './permissions';

class FakeAuthService {
  readonly initialized = signal(true);
  readonly isAuthenticated = signal(false);
  readonly isCandidate = signal(false);
  readonly isStaff = signal(false);
  readonly roles = signal<readonly string[]>([]);
  readonly permissions = signal<readonly string[]>([]);

  initialize(): Promise<void> {
    return Promise.resolve();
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
    return this.isCandidate() ? '/candidate' : '/staff';
  }
}

describe('auth guards', () => {
  let auth: FakeAuthService;
  let router: Router;

  const route = {} as ActivatedRouteSnapshot;
  const stateFor = (url: string): RouterStateSnapshot => ({ url }) as RouterStateSnapshot;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(),
        { provide: AuthService, useValue: new FakeAuthService() },
      ],
    });
    auth = TestBed.inject(AuthService) as unknown as FakeAuthService;
    router = TestBed.inject(Router);
  });

  function run<T>(guard: () => T | Promise<T>): Promise<T> | T {
    return TestBed.runInInjectionContext(guard);
  }

  it('redirects unauthenticated visitors to login with a returnUrl', async () => {
    const result = await run(() => authGuard(route, stateFor('/staff/users')));
    expect(result).toBeInstanceOf(UrlTree);
    expect(router.serializeUrl(result as UrlTree)).toBe(
      '/auth/login?returnUrl=%2Fstaff%2Fusers',
    );
  });

  it('allows authenticated users and sends them away from auth pages', async () => {
    auth.isAuthenticated.set(true);
    auth.isCandidate.set(true);

    await expect(run(() => authGuard(route, stateFor('/candidate')))).resolves.toBe(true);
    const guest = await run(() => guestGuard(route, stateFor('/auth/login')));
    expect(router.serializeUrl(guest as UrlTree)).toBe('/candidate');
  });

  it('separates candidate and staff shells by account scope', async () => {
    auth.isAuthenticated.set(true);

    auth.isStaff.set(true);
    await expect(run(() => staffGuard(route, stateFor('/staff')))).resolves.toBe(true);
    const wrongShell = await run(() => candidateGuard(route, stateFor('/candidate')));
    expect(router.serializeUrl(wrongShell as UrlTree)).toBe('/forbidden');

    auth.isStaff.set(false);
    auth.isCandidate.set(true);
    await expect(run(() => candidateGuard(route, stateFor('/candidate')))).resolves.toBe(true);
    const staffDenied = await run(() => staffGuard(route, stateFor('/staff')));
    expect(router.serializeUrl(staffDenied as UrlTree)).toBe('/candidate');
  });

  it('denies routes when /auth/me permissions do not include the required code', async () => {
    auth.isAuthenticated.set(true);
    auth.permissions.set([PermissionCodes.ApplicationRead, PermissionCodes.ReportRead]);

    await expect(
      run(() => permissionGuard(PermissionCodes.OfferApprove)(route, stateFor('/staff/offers'))),
    ).resolves.toSatisfy((result: unknown) => {
      expect(result).toBeInstanceOf(UrlTree);
      expect(router.serializeUrl(result as UrlTree)).toBe('/forbidden');
      return true;
    });

    await expect(
      run(() => permissionGuard(PermissionCodes.ReportRead)(route, stateFor('/staff/reports'))),
    ).resolves.toBe(true);

    await expect(
      run(() =>
        permissionGuard(
          [PermissionCodes.ReportRead, PermissionCodes.UsersManage],
          'all',
        )(route, stateFor('/staff/users')),
      ),
    ).resolves.toSatisfy((result: unknown) => result instanceof UrlTree);
  });

  it('checks roles from /auth/me', async () => {
    auth.isAuthenticated.set(true);
    auth.roles.set(['Interviewer']);

    await expect(
      run(() => roleGuard('Interviewer')(route, stateFor('/staff/interviews'))),
    ).resolves.toBe(true);
    await expect(
      run(() => roleGuard(['Admin', 'HR Head'])(route, stateFor('/staff/roles'))),
    ).resolves.toSatisfy((result: unknown) => result instanceof UrlTree);
  });

  it('shows only menu items whose permissions are present', () => {
    const permissionSet = new Set<string>([
      PermissionCodes.ApplicationRead,
      PermissionCodes.InterviewEvaluate,
      PermissionCodes.ReportRead,
    ]);
    const labels = filterMenuItems(STAFF_MENU, (permission) => permissionSet.has(permission)).map(
      (item) => item.label,
    );

    expect(labels).toEqual(['Dashboard', 'Applications', 'Interviews', 'Reports']);
  });
});
