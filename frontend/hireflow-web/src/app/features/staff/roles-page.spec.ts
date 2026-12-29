import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '../../core/auth/auth.service';
import { PermissionCodes } from '../../core/auth/permissions';
import { RolesPage } from './roles-page';

const ROLE_ID = '11111111-1111-4111-8111-111111111111';
const FIRST_ETAG = `"${'11111111-1111-4111-8111-111111111111'}"`;
const SECOND_ETAG = `"${'22222222-2222-4222-8222-222222222222'}"`;

const ROLES = [{ id: ROLE_ID, name: 'Recruiter', permissionCount: 1 }];
const PERMISSIONS = [
  { id: 1, code: 'Users.Read', description: 'Read internal users', isActive: true },
  { id: 2, code: 'Report.Read', description: 'Read reports', isActive: true },
  { id: 3, code: 'Users.Manage', description: 'Manage internal users', isActive: true },
];
const DETAILS = {
  id: ROLE_ID,
  name: 'Recruiter',
  permissionIds: [1],
  allowedPermissionIds: [1, 2],
  requiredPermissionIds: [],
};
const HISTORY = {
  items: [
    {
      id: 10,
      actorUserId: null,
      occurredAtUtc: '2026-12-28T10:00:00Z',
      permissionCode: 'Users.Read',
      granted: true,
      traceId: 'trace-1',
    },
  ],
  nextBefore: null,
};

function setup(permissions: readonly string[], hasRole: (role: string) => boolean = () => false) {
  let loadMeCalls = 0;
  const auth = {
    hasPermission: (code: string) => permissions.includes(code),
    hasRole,
    loadMe: () => {
      loadMeCalls++;
      return Promise.resolve();
    },
  };
  TestBed.configureTestingModule({
    imports: [RolesPage],
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      { provide: AuthService, useValue: auth },
    ],
  });
  const fixture = TestBed.createComponent(RolesPage);
  const http = TestBed.inject(HttpTestingController);
  return { fixture, http, loadMeCalls: () => loadMeCalls };
}

async function loadPage(
  fixture: Awaited<ReturnType<typeof setup>>['fixture'],
  http: HttpTestingController,
  options: { audit: boolean },
): Promise<HTMLElement> {
  const roles = http.expectOne('/api/v1/roles');
  const permissions = http.expectOne('/api/v1/permissions');
  roles.flush(ROLES);
  permissions.flush(PERMISSIONS);
  const details = http.expectOne(`/api/v1/roles/${ROLE_ID}/permissions`);
  expect(details.request.method).toBe('GET');
  details.flush(DETAILS, { headers: { ETag: FIRST_ETAG } });
  if (options.audit) {
    http.expectOne(`/api/v1/roles/${ROLE_ID}/permission-history`).flush(HISTORY);
  }
  fixture.detectChanges();
  await fixture.whenStable();
  return fixture.nativeElement as HTMLElement;
}

describe('RolesPage', () => {
  it('loads roles, enforces allowed permissions, saves changes with If-Match and shows history', async () => {
    const { fixture, http } = setup([
      PermissionCodes.RolesManage,
      PermissionCodes.AuditRead,
    ]);
    const element = await loadPage(fixture, http, { audit: true });

    expect(element.textContent).toContain('Recruiter permissions');
    expect(element.textContent).toContain('Users.Read');
    const inputs = Array.from(
      element.querySelectorAll('input[type="checkbox"]'),
    ) as HTMLInputElement[];
    expect(inputs).toHaveLength(3);
    expect(inputs[0].checked).toBe(true);
    expect(inputs[1].checked).toBe(false);
    expect(inputs[1].disabled).toBe(false);
    expect(inputs[2].disabled).toBe(true);
    expect(element.textContent).toContain('Unavailable for this role');
    expect(element.querySelector('table tbody tr')?.textContent).toContain('Users.Read');

    inputs[1].checked = true;
    inputs[1].dispatchEvent(new Event('change'));
    fixture.detectChanges();
    const saveButton = Array.from(element.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Save permissions',
    ) as HTMLButtonElement;
    expect(saveButton.disabled).toBe(false);
    saveButton.click();

    const update = http.expectOne(`/api/v1/roles/${ROLE_ID}/permissions`);
    expect(update.request.method).toBe('PUT');
    expect(update.request.headers.get('If-Match')).toBe(FIRST_ETAG);
    expect(update.request.body).toEqual({ permissionIds: [1, 2] });
    update.flush(
      { ...DETAILS, permissionIds: [1, 2] },
      { headers: { ETag: SECOND_ETAG } },
    );
    const history = http.expectOne(`/api/v1/roles/${ROLE_ID}/permission-history`);
    history.flush({
      items: [
        {
          id: 11,
          actorUserId: '99999999-9999-4999-8999-999999999999',
          occurredAtUtc: '2026-12-28T11:00:00Z',
          permissionCode: 'Report.Read',
          granted: true,
          traceId: 'trace-2',
        },
        ...HISTORY.items,
      ],
      nextBefore: null,
    });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.textContent).toContain('Permissions saved for Recruiter.');
    expect(element.querySelector('table')?.textContent).toContain('Report.Read');
    expect(saveButton.disabled).toBe(true);
    http.verify();
  });

  it('updates the local session when editing an assigned role', async () => {
    const { fixture, http, loadMeCalls } = setup(
      [PermissionCodes.RolesManage, PermissionCodes.AuditRead],
      (role) => role === 'Recruiter',
    );
    const element = await loadPage(fixture, http, { audit: true });
    const inputs = Array.from(
      element.querySelectorAll('input[type="checkbox"]'),
    ) as HTMLInputElement[];
    inputs[1].checked = true;
    inputs[1].dispatchEvent(new Event('change'));
    fixture.detectChanges();
    const saveButton = Array.from(element.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Save permissions',
    ) as HTMLButtonElement;
    saveButton.click();
    http.expectOne(`/api/v1/roles/${ROLE_ID}/permissions`).flush(
      { ...DETAILS, permissionIds: [1, 2] },
      { headers: { ETag: SECOND_ETAG } },
    );
    await fixture.whenStable();
    expect(loadMeCalls()).toBe(1);
    http.expectOne(`/api/v1/roles/${ROLE_ID}/permission-history`).flush(HISTORY);
    http.verify();
  });

  it('omits history without Audit.Read and handles stale ETags by requiring a reload', async () => {
    const { fixture, http } = setup([PermissionCodes.RolesManage]);
    const element = await loadPage(fixture, http, { audit: false });
    http.expectNone(`/api/v1/roles/${ROLE_ID}/permission-history`);
    expect(element.textContent).not.toContain('Permission changes');

    const inputs = Array.from(
      element.querySelectorAll('input[type="checkbox"]'),
    ) as HTMLInputElement[];
    inputs[1].checked = true;
    inputs[1].dispatchEvent(new Event('change'));
    fixture.detectChanges();
    const saveButton = Array.from(element.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Save permissions',
    ) as HTMLButtonElement;
    saveButton.click();
    http.expectOne(`/api/v1/roles/${ROLE_ID}/permissions`).flush(
      { title: 'Precondition Failed', detail: 'Stale role version' },
      { status: 412, statusText: 'Precondition Failed' },
    );
    fixture.detectChanges();
    expect(element.querySelector('[role="alert"]')?.textContent).toContain(
      'Another administrator changed this role',
    );
    const reload = Array.from(element.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Reload role',
    );
    expect(reload).toBeTruthy();
    reload!.click();
    const refreshed = http.expectOne(`/api/v1/roles/${ROLE_ID}/permissions`);
    refreshed.flush(DETAILS, { headers: { ETag: SECOND_ETAG } });
    fixture.detectChanges();
    expect(saveButton.disabled).toBe(true);
    http.verify();
  });
});
