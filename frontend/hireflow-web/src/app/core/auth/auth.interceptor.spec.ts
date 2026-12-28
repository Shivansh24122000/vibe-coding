import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { ApiProblem } from './api-problem';
import { authInterceptor } from './auth.interceptor';
import { AUTH_COOKIES, AuthService } from './auth.service';
import { AuthMe, LoginResponse } from './auth.models';

const ME: AuthMe = {
  userId: '22222222-2222-4222-8222-222222222222',
  displayName: 'Test Recruiter',
  roles: ['Recruiter'],
  permissions: ['Job.Read', 'Application.Screen', 'CandidateDocument.Read'],
  scope: { candidateOnly: false },
};

const LOGIN: LoginResponse = {
  accessToken: 'token-old',
  expiresIn: 600,
  user: { userId: ME.userId, displayName: ME.displayName, roles: ME.roles },
};

function settle(): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, 0));
}

describe('authInterceptor', () => {
  let client: HttpClient;
  let auth: AuthService;
  let http: HttpTestingController;

  beforeEach(async () => {
    document.cookie = `${AUTH_COOKIES.csrf}=csrf-token; path=/`;
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    client = TestBed.inject(HttpClient);
    auth = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);

    const signingIn = auth.login('recruiter@example.test', 'a long passphrase');
    http.expectOne('/api/v1/auth/login').flush(LOGIN);
    await settle();
    http.expectOne('/api/v1/auth/me').flush(ME);
    await signingIn;
  });

  afterEach(() => {
    document.cookie = `${AUTH_COOKIES.csrf}=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/`;
    http.verify();
  });

  it('adds the in-memory bearer token to API requests', async () => {
    const response = firstValueFrom(client.get<{ ok: boolean }>('/api/v1/staff/ping'));
    const request = http.expectOne('/api/v1/staff/ping');
    expect(request.request.headers.get('Authorization')).toBe('Bearer token-old');
    request.flush({ ok: true });

    await expect(response).resolves.toEqual({ ok: true });
  });

  it('maps Problem Details failures to ApiProblem with code, traceId and field errors', async () => {
    const response = firstValueFrom(client.post('/api/v1/staff/requisitions', { title: '' }));
    const request = http.expectOne('/api/v1/staff/requisitions');
    request.flush(
      {
        type: 'about:blank',
        title: 'One or more validation errors occurred.',
        status: 400,
        detail: 'Please correct the highlighted fields.',
        code: 'VALIDATION_FAILED',
        traceId: 'trace-400',
        errors: { title: ['Title is required.'] },
      },
      { status: 400, statusText: 'Bad Request' },
    );

    await expect(response).rejects.toSatisfy((error: unknown) => {
      expect(error).toBeInstanceOf(ApiProblem);
      const problem = error as ApiProblem;
      expect(problem.code).toBe('VALIDATION_FAILED');
      expect(problem.traceId).toBe('trace-400');
      expect(problem.fieldErrors('title')).toEqual(['Title is required.']);
      return true;
    });
  });

  it('refreshes once for concurrent safe 401 responses and retries each request once', async () => {
    const first = firstValueFrom(client.get<{ id: number }>('/api/v1/jobs/1'));
    const second = firstValueFrom(client.get<{ id: number }>('/api/v1/jobs/2'));

    const unauthorized = [http.expectOne('/api/v1/jobs/1'), http.expectOne('/api/v1/jobs/2')];
    for (const request of unauthorized) {
      expect(request.request.headers.get('Authorization')).toBe('Bearer token-old');
      request.flush(
        { status: 401, code: 'UNAUTHENTICATED', title: 'Unauthorized', traceId: 'trace-a' },
        { status: 401, statusText: 'Unauthorized' },
      );
    }

    const refresh = http.expectOne('/api/v1/auth/refresh');
    expect(refresh.request.headers.get(AUTH_COOKIES.csrfHeader)).toBe('csrf-token');
    refresh.flush({ accessToken: 'token-new', expiresIn: 600 });
    await settle();

    const retriedOne = http.expectOne('/api/v1/jobs/1');
    const retriedTwo = http.expectOne('/api/v1/jobs/2');
    expect(retriedOne.request.headers.get('Authorization')).toBe('Bearer token-new');
    expect(retriedTwo.request.headers.get('Authorization')).toBe('Bearer token-new');
    retriedOne.flush({ id: 1 });
    retriedTwo.flush({ id: 2 });

    await expect(Promise.all([first, second])).resolves.toEqual([{ id: 1 }, { id: 2 }]);
    expect(auth.accessToken()).toBe('token-new');
  });

  it('never retries a failed write after a 401 and does not refresh the session', async () => {
    const write = firstValueFrom(client.post('/api/v1/offers/5/accept', {}));
    const request = http.expectOne('/api/v1/offers/5/accept');
    expect(request.request.headers.get('Authorization')).toBe('Bearer token-old');
    request.flush(
      { status: 401, code: 'UNAUTHENTICATED', title: 'Unauthorized', traceId: 'trace-write' },
      { status: 401, statusText: 'Unauthorized' },
    );

    await expect(write).rejects.toBeInstanceOf(ApiProblem);
    http.expectNone('/api/v1/auth/refresh');
    http.expectNone('/api/v1/offers/5/accept');
    expect(auth.accessToken()).toBe('token-old');
  });

  it('stops after one retry when a safe request is still unauthorized', async () => {
    const read = firstValueFrom(client.get('/api/v1/jobs/9'));
    http.expectOne('/api/v1/jobs/9').flush(
      { status: 401, code: 'UNAUTHENTICATED', title: 'Unauthorized', traceId: 'trace-1' },
      { status: 401, statusText: 'Unauthorized' },
    );

    const refresh = http.expectOne('/api/v1/auth/refresh');
    refresh.flush({ accessToken: 'token-new', expiresIn: 600 });
    await settle();

    http.expectOne('/api/v1/jobs/9').flush(
      { status: 401, code: 'UNAUTHENTICATED', title: 'Unauthorized', traceId: 'trace-2' },
      { status: 401, statusText: 'Unauthorized' },
    );

    await expect(read).rejects.toBeInstanceOf(ApiProblem);
    http.expectNone('/api/v1/auth/refresh');
    http.expectNone('/api/v1/jobs/9');
  });

  it('clears the session when refresh fails and does not retry the original request', async () => {
    const read = firstValueFrom(client.get('/api/v1/jobs/3'));
    http.expectOne('/api/v1/jobs/3').flush(
      { status: 401, code: 'UNAUTHENTICATED', title: 'Unauthorized', traceId: 'trace-3' },
      { status: 401, statusText: 'Unauthorized' },
    );

    const refresh = http.expectOne('/api/v1/auth/refresh');
    refresh.flush(
      { status: 401, code: 'INVALID_REFRESH_TOKEN', title: 'Unauthorized', traceId: 'trace-4' },
      { status: 401, statusText: 'Unauthorized' },
    );

    await expect(read).rejects.toBeInstanceOf(ApiProblem);
    http.expectNone('/api/v1/jobs/3');
    expect(auth.accessToken()).toBeNull();
    expect(auth.isAuthenticated()).toBe(false);
  });
});
