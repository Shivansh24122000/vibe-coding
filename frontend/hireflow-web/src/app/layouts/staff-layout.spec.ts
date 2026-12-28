import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../core/auth/auth.service';
import { authInterceptor } from '../core/auth/auth.interceptor';
import { PermissionCodes } from '../core/auth/permissions';
import { StaffLayout } from './staff-layout';

describe('StaffLayout', () => {
  it('builds navigation from /auth/me permissions and excludes forbidden modules', async () => {
    TestBed.configureTestingModule({
      imports: [StaffLayout],
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    const fixture = TestBed.createComponent(StaffLayout);
    const auth = TestBed.inject(AuthService);
    const http = TestBed.inject(HttpTestingController);

    const signingIn = auth.login('manager@example.test', 'a long passphrase');
    http.expectOne('/api/v1/auth/login').flush({
      accessToken: 'manager-token',
      expiresIn: 600,
      user: { userId: '33333333-3333-4333-8333-333333333333', displayName: 'Mona Manager', roles: ['Manager'] },
    });
    await new Promise((resolve) => setTimeout(resolve, 0));
    http.expectOne('/api/v1/auth/me').flush({
      userId: '33333333-3333-4333-8333-333333333333',
      displayName: 'Mona Manager',
      roles: ['Manager'],
      permissions: [
        PermissionCodes.RequisitionCreate,
        PermissionCodes.RequisitionRead,
        PermissionCodes.ReportRead,
        PermissionCodes.CandidateDocumentRead,
      ],
      scope: { candidateOnly: false },
    });
    await signingIn;

    fixture.detectChanges();
    await fixture.whenStable();
    const links = Array.from(
      (fixture.nativeElement as HTMLElement).querySelectorAll('.subnav a'),
    ).map((link) => link.textContent?.trim());

    expect(links).toContain('Dashboard');
    expect(links).toContain('Requisitions');
    expect(links).toContain('Reports');
    expect(links).not.toContain('Offers');
    expect(links).not.toContain('Users');
    expect(links).not.toContain('Roles');
    expect((fixture.nativeElement as HTMLElement).querySelector('.account-name')?.textContent).toContain(
      'Mona Manager',
    );
    http.verify();
  });
});
