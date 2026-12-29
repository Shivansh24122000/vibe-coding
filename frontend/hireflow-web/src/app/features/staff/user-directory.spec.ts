import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '../../core/auth/auth.service';
import { PermissionCodes } from '../../core/auth/permissions';
import { UserDirectory } from './user-directory';

const PAGE_ONE = {
  items: [
    {
      userId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa',
      email: 'morgan@example.test',
      isActive: true,
      roles: ['Recruiter'],
      employeeProfile: { fullName: 'Morgan Reed', employeeCode: 'EMP-1', departmentName: 'Engineering' },
    },
  ],
  page: 1,
  totalPages: 2,
  totalRecords: 21,
};

function setup(permissions: readonly string[]) {
  TestBed.configureTestingModule({
    imports: [UserDirectory],
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      {
        provide: AuthService,
        useValue: { hasPermission: (code: string) => permissions.includes(code) },
      },
    ],
  });
  const fixture = TestBed.createComponent(UserDirectory);
  const http = TestBed.inject(HttpTestingController);
  return { fixture, http };
}

describe('UserDirectory', () => {
  it('renders a read-only directory for Users.Read without Users.Manage', async () => {
    const { fixture, http } = setup([PermissionCodes.UsersRead]);
    const initial = http.expectOne((request) => request.url === '/api/v1/users');
    expect(initial.request.params.get('page')).toBe('1');
    expect(initial.request.params.get('search')).toBe('');
    initial.flush(PAGE_ONE);

    fixture.detectChanges();
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('tbody tr')?.textContent).toContain('Morgan Reed');
    expect(element.querySelector('tbody tr')?.textContent).toContain('Engineering');
    expect(element.querySelector('caption')?.textContent).toContain('21 staff accounts');
    expect(element.textContent).not.toContain('Invite staff');
    expect(element.textContent).not.toContain('Manage');
    expect(element.querySelector('app-staff-account-editor')).toBeNull();
    http.verify();
  });

  it('supports search, pagination and manager actions when Users.Manage is granted', async () => {
    const { fixture, http } = setup([PermissionCodes.UsersRead, PermissionCodes.UsersManage]);
    const initial = http.expectOne((request) => request.url === '/api/v1/users');
    expect(initial.request.params.get('pageSize')).toBeNull();
    initial.flush(PAGE_ONE);
    fixture.detectChanges();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.textContent).toContain('Invite staff');
    expect(element.querySelector('app-staff-account-editor')).not.toBeNull();

    const next = Array.from(element.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Next',
    );
    next!.click();
    const pageTwo = http.expectOne((request) => request.url === '/api/v1/users');
    expect(pageTwo.request.params.get('page')).toBe('2');
    pageTwo.flush({ ...PAGE_ONE, page: 2, items: [] });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.textContent).toContain('No staff accounts match your search.');

    const input = element.querySelector('#staff-search') as HTMLInputElement;
    input.value = '  morgan  ';
    element.querySelector('form')!.dispatchEvent(new Event('submit'));
    const search = http.expectOne((request) => request.url === '/api/v1/users');
    expect(search.request.params.get('page')).toBe('1');
    expect(search.request.params.get('search')).toBe('morgan');
    search.flush({ ...PAGE_ONE, totalPages: 1, page: 1 });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.querySelector('tbody tr')?.textContent).toContain('morgan@example.test');
    http.verify();
  });

  it('shows an error state and retries the current page', async () => {
    const { fixture, http } = setup([PermissionCodes.UsersRead]);
    const initial = http.expectOne((request) => request.url === '/api/v1/users');
    initial.flush(
      { title: 'Server error', detail: 'Directory unavailable' },
      { status: 500, statusText: 'Server Error' },
    );
    fixture.detectChanges();
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('[role="alert"]')?.textContent).toContain(
      'Could not load staff accounts.',
    );

    const retry = Array.from(element.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Retry',
    );
    retry!.click();
    const second = http.expectOne((request) => request.url === '/api/v1/users');
    expect(second.request.params.get('page')).toBe('1');
    second.flush(PAGE_ONE);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.querySelector('[role="alert"]')).toBeNull();
    expect(element.querySelector('tbody tr')?.textContent).toContain('morgan@example.test');
    http.verify();
  });
});
