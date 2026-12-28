import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ApiProblem } from './api-problem';
import { authInterceptor } from './auth.interceptor';
import { AUTH_COOKIES, AUTH_SKIP_INTERCEPTOR, AuthService } from './auth.service';
import { AuthMe, LoginResponse } from './auth.models';
import { PermissionCodes } from './permissions';

const CANDIDATE_ME: AuthMe = {
  userId: '11111111-1111-4111-8111-111111111111',
  displayName: 'Test Candidate',
  roles: ['Candidate'],
  permissions: [
    PermissionCodes.ApplicationApply,
    PermissionCodes.CandidateDocumentRead,
    PermissionCodes.InterviewConfirm,
    PermissionCodes.OfferAccept,
  ],
  scope: { candidateOnly: true },
};

const LOGIN_RESPONSE: LoginResponse = {
  accessToken: 'access-token-1',
  expiresIn: 600,
  user: {
    userId: CANDIDATE_ME.userId,
    displayName: CANDIDATE_ME.displayName,
    roles: CANDIDATE_ME.roles,
  },
};

function clearCookies(): void {
  document.cookie = `${AUTH_COOKIES.csrf}=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/`;
}

/** Lets promise continuations (for example login -> /auth/me) start their next request. */
function settle(): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, 0));
}

describe('AuthService', () => {
  let auth: AuthService;
  let http: HttpTestingController;

  beforeEach(() => {
    clearCookies();
    localStorage.clear();
    sessionStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    auth = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    clearCookies();
    http.verify();
  });

  it('keeps the access token only in memory and exposes /auth/me permissions', async () => {
    const loginPromise = auth.login('candidate@example.test', 'a long passphrase');
    const loginRequest = http.expectOne('/api/v1/auth/login');
    expect(loginRequest.request.method).toBe('POST');
    expect(loginRequest.request.withCredentials).toBe(true);
    loginRequest.flush(LOGIN_RESPONSE);
    await settle();

    const meRequest = http.expectOne('/api/v1/auth/me');
    expect(meRequest.request.headers.get('Authorization')).toBe('Bearer access-token-1');
    meRequest.flush(CANDIDATE_ME);

    const me = await loginPromise;
    expect(me.permissions).toContain(PermissionCodes.OfferAccept);
    expect(auth.accessToken()).toBe('access-token-1');
    expect(auth.isAuthenticated()).toBe(true);
    expect(auth.isCandidate()).toBe(true);
    expect(auth.isStaff()).toBe(false);
    expect(auth.homeRoute()).toBe('/candidate');
    expect(auth.hasPermission(PermissionCodes.OfferAccept)).toBe(true);
    expect(auth.hasPermission(PermissionCodes.UsersManage)).toBe(false);

    expect(JSON.stringify({ ...localStorage })).not.toContain('access-token-1');
    expect(JSON.stringify({ ...sessionStorage })).not.toContain('access-token-1');
    expect(localStorage.getItem('accessToken')).toBeNull();
    expect(sessionStorage.getItem('accessToken')).toBeNull();
    expect(document.cookie).not.toContain('access-token-1');
  });

  it('shares one refresh request across concurrent callers and sends the CSRF header', async () => {
    document.cookie = `${AUTH_COOKIES.csrf}=csrf-token-1; path=/`;

    const first = auth.refreshSession();
    const second = auth.refreshSession();

    const refresh = http.expectOne('/api/v1/auth/refresh');
    expect(refresh.request.method).toBe('POST');
    expect(refresh.request.withCredentials).toBe(true);
    expect(refresh.request.headers.get(AUTH_COOKIES.csrfHeader)).toBe('csrf-token-1');
    expect(refresh.request.context.get(AUTH_SKIP_INTERCEPTOR)).toBe(true);
    refresh.flush({ accessToken: 'access-token-2', expiresIn: 600 });

    const results = await Promise.all([first, second]);
    expect(results).toEqual(['access-token-2', 'access-token-2']);
    expect(auth.accessToken()).toBe('access-token-2');
    http.expectNone('/api/v1/auth/refresh');
  });

  it('clears the session and returns null when refresh is rejected', async () => {
    document.cookie = `${AUTH_COOKIES.csrf}=stale-csrf; path=/`;
    const refreshing = auth.refreshSession();

    const refresh = http.expectOne('/api/v1/auth/refresh');
    refresh.flush(
      { status: 401, code: 'INVALID_REFRESH_TOKEN', title: 'Unauthorized', traceId: 'trace-1' },
      { status: 401, statusText: 'Unauthorized' },
    );

    await expect(refreshing).resolves.toBeNull();
    expect(auth.accessToken()).toBeNull();
    expect(auth.isAuthenticated()).toBe(false);
  });

  it('does not attempt refresh during initialize without a CSRF cookie', async () => {
    await auth.initialize();
    expect(auth.initialized()).toBe(true);
    expect(auth.isAuthenticated()).toBe(false);
    http.expectNone('/api/v1/auth/refresh');
  });

  it('restores a session during initialize when the CSRF cookie is present', async () => {
    TestBed.resetTestingModule();
    document.cookie = `${AUTH_COOKIES.csrf}=csrf-token-2; path=/`;
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    const restored = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);

    const restoring = restored.initialize();
    const refresh = http.expectOne('/api/v1/auth/refresh');
    expect(refresh.request.headers.get(AUTH_COOKIES.csrfHeader)).toBe('csrf-token-2');
    refresh.flush({ accessToken: 'access-token-3', expiresIn: 600 });
    await settle();

    const me = http.expectOne('/api/v1/auth/me');
    expect(me.request.headers.get('Authorization')).toBe('Bearer access-token-3');
    me.flush(CANDIDATE_ME);

    await restoring;
    expect(restored.isAuthenticated()).toBe(true);
  });

  it('maps server Problem Details to ApiProblem for failed login', async () => {
    const login = auth.login('candidate@example.test', 'wrong password');
    const request = http.expectOne('/api/v1/auth/login');
    request.flush(
      {
        type: 'about:blank',
        title: 'Invalid email or password.',
        status: 401,
        detail: 'Invalid email or password.',
        code: 'INVALID_CREDENTIALS',
        traceId: 'trace-login',
      },
      { status: 401, statusText: 'Unauthorized' },
    );

    await expect(login).rejects.toSatisfy((error: unknown) => {
      expect(error).toBeInstanceOf(ApiProblem);
      const problem = error as ApiProblem;
      expect(problem.status).toBe(401);
      expect(problem.code).toBe('INVALID_CREDENTIALS');
      expect(problem.traceId).toBe('trace-login');
      return true;
    });
  });

  it('sends the CSRF header on logout and clears local state', async () => {
    document.cookie = `${AUTH_COOKIES.csrf}=csrf-token-3; path=/`;
    const logout = auth.logout();

    const request = http.expectOne('/api/v1/auth/logout');
    expect(request.request.headers.get(AUTH_COOKIES.csrfHeader)).toBe('csrf-token-3');
    request.flush(null, { status: 204, statusText: 'No Content' });

    await logout;
    expect(auth.accessToken()).toBeNull();
    expect(auth.me()).toBeNull();
  });
});
