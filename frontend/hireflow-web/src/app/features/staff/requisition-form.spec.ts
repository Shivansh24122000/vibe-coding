import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import {
  ActivatedRoute,
  Router,
  convertToParamMap,
  provideRouter,
} from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { PermissionCodes } from '../../core/auth/permissions';
import { RequisitionFormPage } from './requisition-form';

const FIRST_ETAG = '"AAAAAAAAAAA="';
const SECOND_ETAG = '"AQEBAQEBAQE="';

const MASTER_PAGE = (items: { id: number; name: string; code: string | null }[]) => ({
  items: items.map((item) => ({ ...item, isActive: true })),
  page: 1,
  pageSize: 100,
  totalRecords: items.length,
  totalPages: 1,
});

const DETAIL = {
  requisitionId: 42,
  requestNo: 'REQ-2026-0001',
  status: 'Draft',
  departmentId: 10,
  departmentName: 'Engineering',
  designationId: 2,
  designationName: 'Senior Engineer',
  employmentTypeId: 3,
  employmentTypeName: 'Full Time',
  requestedByEmployeeId: 7,
  requestedByName: 'Mona Manager',
  requestVersion: 1,
  vacancyCount: 3,
  minExperienceMonths: 24,
  maxExperienceMonths: 48,
  salaryMin: 600000,
  salaryMax: 1000000,
  currency: 'INR',
  priority: 'High',
  reason: 'Team expansion',
  expectedJoiningDate: '2027-06-01',
  approvedAtUtc: null,
  submittedAtUtc: null,
  createdAtUtc: '2026-12-29T10:00:00Z',
  updatedAtUtc: null,
  skills: [
    { skillId: 4, name: 'C#', required: true },
    { skillId: 5, name: 'SQL', required: true },
  ],
  actions: { canEdit: true, canSubmit: true, canReview: false, canCancel: true },
};

function setup(params: Record<string, string> = {}) {
  TestBed.configureTestingModule({
    imports: [RequisitionFormPage],
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideRouter([]),
      {
        provide: ActivatedRoute,
        useValue: {
          parent: null,
          snapshot: {
            paramMap: convertToParamMap(params),
            params: {},
            queryParamMap: convertToParamMap({}),
          },
        },
      },
      {
        provide: AuthService,
        useValue: {
          hasPermission: (code: string) => code === PermissionCodes.RequisitionCreate,
          me: () => ({
            userId: '33333333-3333-4333-8333-333333333333',
            displayName: 'Mona Manager',
            roles: ['Manager'],
            permissions: [PermissionCodes.RequisitionRead, PermissionCodes.RequisitionCreate],
            scope: { candidateOnly: false, departmentId: 10 },
          }),
        },
      },
    ],
  });
  const fixture = TestBed.createComponent(RequisitionFormPage);
  const http = TestBed.inject(HttpTestingController);
  const router = TestBed.inject(Router);
  const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
  return { fixture, http, router, navigate, page: fixture.componentInstance as any };
}

function flushLookups(http: HttpTestingController): void {
  const departments = http.expectOne((request) => request.url === '/api/v1/masters/departments');
  expect(departments.request.params.get('pageSize')).toBe('100');
  expect(departments.request.params.get('includeInactive')).toBe('false');
  departments.flush(MASTER_PAGE([{ id: 10, name: 'Engineering', code: 'ENG' }]));

  const designations = http.expectOne((request) => request.url === '/api/v1/masters/designations');
  designations.flush(MASTER_PAGE([{ id: 2, name: 'Senior Engineer', code: null }]));

  const types = http.expectOne((request) => request.url === '/api/v1/masters/employment-types');
  types.flush(MASTER_PAGE([{ id: 3, name: 'Full Time', code: 'FT' }]));

  const skills = http.expectOne((request) => request.url === '/api/v1/masters/skills');
  skills.flush(
    MASTER_PAGE([
      { id: 4, name: 'C#', code: null },
      { id: 5, name: 'SQL', code: null },
    ]),
  );
}

describe('RequisitionFormPage', () => {
  it('creates a requisition for the manager department and navigates to its detail', async () => {
    const { fixture, http, navigate, page } = setup();
    flushLookups(http);
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('h1')?.textContent).toContain('New requisition');
    expect(page.form.departmentId).toBe(10);
    expect((element.querySelector('#req-department') as HTMLSelectElement).disabled).toBe(true);

    page.form = {
      ...page.form,
      designationId: 2,
      employmentTypeId: 3,
      vacancyCount: 2,
      minExperienceMonths: 12,
      maxExperienceMonths: 24,
      salaryMin: 500000,
      salaryMax: 800000,
      currency: 'inr',
      priority: 'High',
      reason: '  Team growth  ',
      expectedJoiningDate: '2027-06-01',
    };
    page.selectedSkillIds = new Set([5, 4]);
    page.submit();

    const create = http.expectOne('/api/v1/requisitions');
    expect(create.request.method).toBe('POST');
    expect(create.request.headers.get('If-Match')).toBeNull();
    expect(create.request.body).toEqual({
      departmentId: 10,
      designationId: 2,
      employmentTypeId: 3,
      vacancyCount: 2,
      minExperienceMonths: 12,
      maxExperienceMonths: 24,
      salaryMin: 500000,
      salaryMax: 800000,
      currency: 'INR',
      priority: 'High',
      reason: 'Team growth',
      expectedJoiningDate: '2027-06-01',
      skillIds: [4, 5],
    });
    create.flush(
      { ...DETAIL, requisitionId: 77, vacancyCount: 2, reason: 'Team growth', status: 'Draft' },
      { status: 201, statusText: 'Created', headers: { ETag: FIRST_ETAG } },
    );
    await fixture.whenStable();
    expect(navigate).toHaveBeenCalledWith(['/staff/requisitions', 77]);
    http.verify();
  });

  it('edits a returned requisition with If-Match and handles a stale ETag by reloading', async () => {
    const { fixture, http, navigate, page } = setup({ id: '42' });
    flushLookups(http);
    const detail = http.expectOne('/api/v1/requisitions/42');
    expect(detail.request.method).toBe('GET');
    detail.flush(DETAIL, { headers: { ETag: FIRST_ETAG } });
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('h1')?.textContent).toContain('Edit requisition');
    expect(page.form.reason).toBe('Team expansion');
    expect(page.form.currency).toBe('INR');
    expect(Array.from(page.selectedSkillIds).sort()).toEqual([4, 5]);
    expect((element.querySelector('#req-department') as HTMLSelectElement).disabled).toBe(true);

    page.form.vacancyCount = 4;
    page.form.reason = 'Clarified band';
    page.submit();
    const staleUpdate = http.expectOne('/api/v1/requisitions/42');
    expect(staleUpdate.request.method).toBe('PUT');
    expect(staleUpdate.request.headers.get('If-Match')).toBe(FIRST_ETAG);
    expect(staleUpdate.request.body.vacancyCount).toBe(4);
    staleUpdate.flush(
      {
        title: 'Precondition failed',
        status: 412,
        code: 'PRECONDITION_FAILED',
        detail: 'Use the current requisition ETag.',
      },
      { status: 412, statusText: 'Precondition Failed' },
    );
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.querySelector('[role="alert"]')?.textContent).toContain('changed. Reload it before saving.');

    page.loadData();
    flushLookups(http);
    const reloaded = http.expectOne('/api/v1/requisitions/42');
    reloaded.flush(DETAIL, { headers: { ETag: SECOND_ETAG } });
    fixture.detectChanges();
    await fixture.whenStable();

    page.form.reason = 'Clarified band';
    page.submit();
    const update = http.expectOne('/api/v1/requisitions/42');
    expect(update.request.method).toBe('PUT');
    expect(update.request.headers.get('If-Match')).toBe(SECOND_ETAG);
    expect(update.request.body.reason).toBe('Clarified band');
    update.flush(
      { ...DETAIL, requestVersion: 3, reason: 'Clarified band', status: 'Returned' },
      { headers: { ETag: '"AQEBAQEBAQE="' } },
    );
    await fixture.whenStable();
    expect(navigate).toHaveBeenCalledWith(['/staff/requisitions', 42]);
    http.verify();
  });

  it('renders server field errors without navigating away', async () => {
    const { fixture, http, navigate, page } = setup();
    flushLookups(http);
    fixture.detectChanges();
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    page.form = {
      ...page.form,
      designationId: 2,
      employmentTypeId: 3,
      vacancyCount: 1,
      minExperienceMonths: 0,
      maxExperienceMonths: 12,
      salaryMin: 900000,
      salaryMax: 500000,
      currency: 'INR',
      priority: 'Medium',
      reason: 'Invalid range',
      expectedJoiningDate: '2027-06-01',
    };
    page.selectedSkillIds = new Set([4]);
    page.submit();
    const create = http.expectOne('/api/v1/requisitions');
    create.flush(
      {
        type: 'https://httpstatuses.io/400',
        title: 'Validation failed',
        status: 400,
        code: 'REQUISITION_INVALID',
        detail: 'One or more requisition fields are invalid.',
        errors: {
          salaryMax: ['Maximum salary must be positive and greater than or equal to minimum salary.'],
        },
      },
      { status: 400, statusText: 'Bad Request' },
    );
    fixture.detectChanges();
    await fixture.whenStable();

    expect(element.querySelector('#req-salary-max-error')?.textContent).toContain('Maximum salary must be positive');
    expect(element.querySelector('[role="alert"]')?.textContent).toContain('Maximum salary must be positive');
    expect(navigate).not.toHaveBeenCalled();
    http.verify();
  });
});
