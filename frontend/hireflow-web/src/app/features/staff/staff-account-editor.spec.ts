import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { StaffAccountEditor } from './staff-account-editor';

const REFERENCE_DATA = {
  roles: ['Admin', 'HR Head', 'Interviewer', 'Manager', 'Recruiter'],
  departments: [{ departmentId: 1, name: 'Engineering' }],
  designations: [{ designationId: 2, name: 'Engineer' }],
  managers: [{ employeeId: 7, fullName: 'Existing Manager', employeeCode: 'EMP-7' }],
};

const EXISTING_ACCOUNT = {
  userId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa',
  email: 'staff@example.test',
  roles: ['Recruiter'],
  isActive: true,
  employeeProfile: {
    employeeId: 9,
    fullName: 'Existing Staff',
    employeeCode: 'EMP-9',
    departmentId: 1,
    designationId: 2,
    managerId: null,
  },
};

const FIRST_ETAG = '"AAAAAAAAAAA="';
const SECOND_ETAG = '"AQEBAQEBAQE="';

function setup() {
  TestBed.configureTestingModule({
    imports: [StaffAccountEditor],
    providers: [provideHttpClient(), provideHttpClientTesting()],
  });
  const fixture = TestBed.createComponent(StaffAccountEditor);
  const http = TestBed.inject(HttpTestingController);
  return { fixture, http, editor: fixture.componentInstance as any };
}

describe('StaffAccountEditor', () => {
  it('invites a new staff account with the selected profile and roles', () => {
    const { fixture, http, editor } = setup();
    let changed = 0;
    fixture.componentInstance.changed.subscribe(() => changed++);
    fixture.detectChanges();

    fixture.componentInstance.open();
    http.expectOne('/api/v1/users/reference-data').flush(REFERENCE_DATA);
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Invite staff');

    editor.email = 'invited@example.test';
    editor.profile = {
      fullName: 'Invited Person',
      employeeCode: 'EMP-10',
      departmentId: 1,
      designationId: 2,
      managerId: 7,
    };
    editor.roles = ['Recruiter', 'Interviewer'];
    editor.save();

    const post = http.expectOne('/api/v1/users');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({
      email: 'invited@example.test',
      roles: ['Recruiter', 'Interviewer'],
      employeeProfile: {
        fullName: 'Invited Person',
        employeeCode: 'EMP-10',
        departmentId: 1,
        designationId: 2,
        managerId: 7,
      },
    });
    post.flush(
      { ...EXISTING_ACCOUNT, email: 'invited@example.test', roles: ['Recruiter', 'Interviewer'] },
      { status: 201, statusText: 'Created', headers: { ETag: FIRST_ETAG } },
    );
    fixture.detectChanges();
    expect(editor.message()).toBe('Staff invitation sent.');
    expect(editor.etag).toBe(FIRST_ETAG);
    expect(changed).toBe(1);
    http.verify();
  });

  it('updates status with If-Match and revokes sessions for an existing account', async () => {
    const { fixture, http, editor } = setup();
    fixture.componentInstance.open(EXISTING_ACCOUNT.userId);
    http.expectOne('/api/v1/users/reference-data').flush(REFERENCE_DATA);
    const detail = http.expectOne(`/api/v1/users/${EXISTING_ACCOUNT.userId}`);
    expect(detail.request.method).toBe('GET');
    detail.flush(EXISTING_ACCOUNT, { headers: { ETag: FIRST_ETAG } });
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('h2')?.textContent).toContain('staff@example.test');
    expect(element.querySelector('form')).not.toBeNull();

    editor.changeStatus(false);
    const patch = http.expectOne(`/api/v1/users/${EXISTING_ACCOUNT.userId}/status`);
    expect(patch.request.method).toBe('PATCH');
    expect(patch.request.headers.get('If-Match')).toBe(FIRST_ETAG);
    expect(patch.request.body).toEqual({ isActive: false });
    patch.flush(
      { ...EXISTING_ACCOUNT, isActive: false },
      { headers: { ETag: SECOND_ETAG } },
    );
    fixture.detectChanges();
    expect(editor.message()).toBe('Account deactivated.');
    expect(editor.etag).toBe(SECOND_ETAG);

    editor.revoke();
    const revoke = http.expectOne(
      `/api/v1/users/${EXISTING_ACCOUNT.userId}/revoke-sessions`,
    );
    expect(revoke.request.method).toBe('POST');
    revoke.flush(null, { status: 204, statusText: 'No Content' });
    fixture.detectChanges();
    expect(editor.message()).toContain('Sign-in sessions revoked');
    expect(editor.etag).toBe('');
    expect(element.textContent).toContain('Reload account');
    http.verify();
  });

  it('reports Problem Details returned while loading reference data', () => {
    const { fixture, http, editor } = setup();
    fixture.componentInstance.open();
    http.expectOne('/api/v1/users/reference-data').flush(
      { title: 'Server error', detail: 'Reference data unavailable' },
      { status: 500, statusText: 'Server Error' },
    );
    fixture.detectChanges();
    const alert = (fixture.nativeElement as HTMLElement).querySelector('[role="alert"]');
    expect(alert?.textContent).toContain('Reference data unavailable');
    expect(editor.loading()).toBe(false);
    http.verify();
  });
});
