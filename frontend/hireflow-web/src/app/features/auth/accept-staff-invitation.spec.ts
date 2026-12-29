import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AcceptStaffInvitation } from './accept-staff-invitation';

const USER_ID = '11111111-1111-4111-8111-111111111111';
const TOKEN = 'encoded-invitation-token';

function setup() {
  TestBed.configureTestingModule({
    imports: [AcceptStaffInvitation],
    providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
  });
  const fixture = TestBed.createComponent(AcceptStaffInvitation);
  const http = TestBed.inject(HttpTestingController);
  return { fixture, http, component: fixture.componentInstance as any };
}

describe('AcceptStaffInvitation', () => {
  afterEach(() => {
    window.history.replaceState({}, '', '/');
  });

  it('prompts for the email link when the hash is missing', () => {
    window.history.replaceState({}, '', '/auth/accept-invitation');
    const { fixture, http } = setup();
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('[role="alert"]')?.textContent).toContain(
      'Open the setup link',
    );
    expect(element.querySelector('form')).toBeNull();
    http.verify();
  });

  it('clears the fragment, submits the invitation once and completes setup', async () => {
    window.history.replaceState(
      {},
      '',
      `/auth/accept-invitation#userId=${USER_ID}&token=${TOKEN}`,
    );
    const { fixture, http, component } = setup();
    fixture.detectChanges();
    await fixture.whenStable();
    expect(window.location.hash).toBe('');
    expect(window.location.pathname).toBe('/auth/accept-invitation');

    const element = fixture.nativeElement as HTMLElement;
    const password = element.querySelector('#staff-password') as HTMLInputElement;
    password.value = 'a sufficiently long passphrase';
    password.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    await fixture.whenStable();
    expect(component.password).toBe('a sufficiently long passphrase');
    component.accept();

    const request = http.expectOne('/api/v1/auth/accept-invitation');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      userId: USER_ID,
      token: TOKEN,
      password: 'a sufficiently long passphrase',
    });
    request.flush(null, { status: 204, statusText: 'No Content' });
    fixture.detectChanges();
    expect(component.complete()).toBe(true);
    expect(element.textContent).toContain('Your account is ready');
    expect(component.password).toBe('');
    expect(element.querySelector('a')?.getAttribute('href')).toBe('/auth/login');
    http.verify();
  });

  it('shows field errors from a rejected invitation', () => {
    window.history.replaceState(
      {},
      '',
      `/auth/accept-invitation#userId=${USER_ID}&token=${TOKEN}`,
    );
    const { fixture, http, component } = setup();
    component.password = 'too short';
    component.accept();
    const request = http.expectOne('/api/v1/auth/accept-invitation');
    request.flush(
      {
        title: 'Validation failed',
        status: 400,
        code: 'VALIDATION_FAILED',
        errors: { password: ['Password must be at least 15 characters.'] },
      },
      { status: 400, statusText: 'Bad Request' },
    );
    fixture.detectChanges();
    const alert = (fixture.nativeElement as HTMLElement).querySelector('[role="alert"]');
    expect(alert?.textContent).toContain('Password must be at least 15 characters.');
    expect(component.complete()).toBe(false);
    expect(component.saving()).toBe(false);
    http.verify();
  });
});
