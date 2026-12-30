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
import { JobFormPage } from './job-form';

const FIRST_ETAG = '"AAAAAAAAAAA="';
const SECOND_ETAG = '"AQEBAQEBAQE="';

const MASTER_PAGE = (items: { id: number; name: string; code: string | null }[]) => ({
  items: items.map((item) => ({ ...item, isActive: true })),
  page: 1,
  pageSize: 100,
  totalRecords: items.length,
  totalPages: 1,
});

const REQUISITION_PAGE = {
  items: [
    {
      requisitionId: 42,
      requestNo: 'REQ-2026-0001',
      status: 'Approved',
      departmentId: 10,
      departmentName: 'Engineering',
      designationId: 2,
      designationName: 'Senior Engineer',
      employmentTypeId: 3,
      employmentTypeName: 'Full Time',
      requestedByEmployeeId: 7,
      requestedByName: 'Mona Manager',
      vacancyCount: 3,
      priority: 'High',
      expectedJoiningDate: '2027-06-01',
      approvedAtUtc: '2026-12-29T10:20:00Z',
      createdAtUtc: '2026-12-29T10:00:00Z',
      updatedAtUtc: '2026-12-29T10:20:00Z',
    },
  ],
  page: 1,
  pageSize: 100,
  totalRecords: 1,
  totalPages: 1,
};

const RECRUITERS = [
  { employeeId: 21, fullName: 'Rita Recruiter' },
  { employeeId: 22, fullName: 'Ravi Recruiter' },
];

const DETAIL = {
  jobId: 8,
  jobNo: 'JOB-2026-0001',
  requisitionId: 42,
  requestNo: 'REQ-2026-0001',
  requisitionStatus: 'Approved',
  departmentName: 'Engineering',
  designationName: 'Senior Engineer',
  employmentTypeName: 'Full Time',
  minExperienceMonths: 24,
  maxExperienceMonths: 48,
  title: 'Senior Software Engineer',
  slug: 'senior-software-engineer',
  description: 'Build the hiring platform.',
  status: 'Draft',
  locationId: 1,
  locationName: 'Bengaluru',
  workModeId: 2,
  workModeName: 'Hybrid',
  allocatedVacancies: 2,
  deadlineUtc: '2027-03-01T10:00:00Z',
  publishedAtUtc: null,
  createdAtUtc: '2026-12-30T10:00:00Z',
  updatedAtUtc: null,
  skills: [
    { skillId: 4, name: 'C#', required: true },
    { skillId: 5, name: 'SQL', required: true },
  ],
  recruiters: [{ employeeId: 21, fullName: 'Rita Recruiter' }],
  actions: { canEdit: true, canPublish: true, canHold: false, canResume: false, canClose: false, canCancel: true },
};

function setup(routeId?: string) {
  TestBed.configureTestingModule({
    imports: [JobFormPage],
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideRouter([]),
      {
        provide: ActivatedRoute,
        useValue: {
          snapshot: {
            paramMap: convertToParamMap(routeId ? { id: routeId } : {}),
            params: {},
            queryParamMap: convertToParamMap({}),
          },
        },
      },
    ],
  });
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  const fixture = TestBed.createComponent(JobFormPage);
  const http = TestBed.inject(HttpTestingController);
  return { fixture, http, navigate, page: fixture.componentInstance as any };
}

function flushLookups(http: HttpTestingController): void {
  const locations = http.expectOne((request) => request.url === '/api/v1/masters/locations');
  expect(locations.request.params.get('pageSize')).toBe('100');
  expect(locations.request.params.get('includeInactive')).toBe('false');
  locations.flush(MASTER_PAGE([{ id: 1, name: 'Bengaluru', code: null }]));

  const workModes = http.expectOne((request) => request.url === '/api/v1/masters/work-modes');
  workModes.flush(MASTER_PAGE([{ id: 2, name: 'Hybrid', code: 'HYB' }]));

  const skills = http.expectOne((request) => request.url === '/api/v1/masters/skills');
  skills.flush(
    MASTER_PAGE([
      { id: 4, name: 'C#', code: null },
      { id: 5, name: 'SQL', code: null },
    ]),
  );

  const requisitions = http.expectOne((request) => request.url === '/api/v1/requisitions');
  expect(requisitions.request.params.get('status')).toBe('Approved');
  expect(requisitions.request.params.get('pageSize')).toBe('100');
  requisitions.flush(REQUISITION_PAGE);

  const recruiters = http.expectOne('/api/v1/jobs/recruiter-options');
  recruiters.flush(RECRUITERS);
}

describe('JobFormPage', () => {
  it('creates a draft job for an approved requisition and navigates to its detail', async () => {
    const { fixture, http, navigate, page } = setup();
    flushLookups(http);
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('h1')?.textContent).toContain('New job');
    expect(element.textContent).toContain('REQ-2026-0001 · Senior Engineer · Engineering');
    expect(element.textContent).toContain('Rita Recruiter');

    page.form = {
      ...page.form,
      requisitionId: 42,
      title: 'Senior Software Engineer',
      slug: 'senior-software-engineer',
      description: '  Build the hiring platform.  ',
      locationId: 1,
      workModeId: 2,
      allocatedVacancies: 2,
      deadlineLocal: '2027-03-01T15:30',
    };
    page.selectedSkillIds = new Set([5, 4]);
    page.selectedRecruiterIds = new Set([21]);
    page.submit();

    const create = http.expectOne('/api/v1/jobs');
    expect(create.request.method).toBe('POST');
    expect(create.request.headers.get('If-Match')).toBeNull();
    expect(create.request.body).toEqual({
      requisitionId: 42,
      title: 'Senior Software Engineer',
      slug: 'senior-software-engineer',
      description: 'Build the hiring platform.',
      locationId: 1,
      workModeId: 2,
      allocatedVacancies: 2,
      deadlineUtc: new Date('2027-03-01T15:30').toISOString(),
      skillIds: [4, 5],
      recruiterIds: [21],
    });
    create.flush({ ...DETAIL, jobId: 77 }, { status: 201, statusText: 'Created', headers: { ETag: FIRST_ETAG } });
    await fixture.whenStable();
    expect(navigate).toHaveBeenCalledWith(['/staff/jobs', 77]);
    http.verify();
  });

  it('edits a job with If-Match, keeps the requisition immutable and reloads on stale ETag', async () => {
    const { fixture, http, navigate, page } = setup('8');
    flushLookups(http);
    const detail = http.expectOne('/api/v1/jobs/8');
    expect(detail.request.method).toBe('GET');
    detail.flush(DETAIL, { headers: { ETag: FIRST_ETAG } });
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('h1')?.textContent).toContain('Edit job');
    expect(page.form.title).toBe('Senior Software Engineer');
    expect(page.form.requisitionId).toBe(42);
    expect(page.form.allocatedVacancies).toBe(2);
    expect(Array.from(page.selectedSkillIds).sort()).toEqual([4, 5]);
    expect(Array.from(page.selectedRecruiterIds)).toEqual([21]);
    expect((element.querySelector('#job-requisition') as HTMLSelectElement).disabled).toBe(true);

    page.form.title = 'Staff Software Engineer';
    page.form.allocatedVacancies = 1;
    page.submit();
    const staleUpdate = http.expectOne('/api/v1/jobs/8');
    expect(staleUpdate.request.method).toBe('PUT');
    expect(staleUpdate.request.headers.get('If-Match')).toBe(FIRST_ETAG);
    expect(staleUpdate.request.body.title).toBe('Staff Software Engineer');
    expect(staleUpdate.request.body.requisitionId).toBe(42);
    staleUpdate.flush(
      {
        title: 'Precondition failed',
        status: 412,
        code: 'PRECONDITION_FAILED',
        detail: 'Use the current job ETag.',
      },
      { status: 412, statusText: 'Precondition Failed' },
    );
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.querySelector('[role="alert"]')?.textContent).toContain('changed. Reload it before saving.');

    page.loadData();
    flushLookups(http);
    const reloaded = http.expectOne('/api/v1/jobs/8');
    reloaded.flush(
      { ...DETAIL, title: 'Staff Software Engineer', allocatedVacancies: 1 },
      { headers: { ETag: SECOND_ETAG } },
    );
    fixture.detectChanges();
    await fixture.whenStable();

    page.form.description = 'Updated description.';
    page.submit();
    const update = http.expectOne('/api/v1/jobs/8');
    expect(update.request.method).toBe('PUT');
    expect(update.request.headers.get('If-Match')).toBe(SECOND_ETAG);
    expect(update.request.body.description).toBe('Updated description.');
    update.flush(
      { ...DETAIL, title: 'Staff Software Engineer', description: 'Updated description.' },
      { headers: { ETag: '"AQEBAQEBAQE="' } },
    );
    await fixture.whenStable();
    expect(navigate).toHaveBeenCalledWith(['/staff/jobs', 8]);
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
      requisitionId: 42,
      title: 'Senior Software Engineer',
      slug: 'Bad Slug!',
      description: 'Build the hiring platform.',
      locationId: 1,
      workModeId: 2,
      allocatedVacancies: 1,
      deadlineLocal: '2027-03-01T15:30',
    };
    page.selectedSkillIds = new Set([4]);
    page.selectedRecruiterIds = new Set([21]);
    page.submit();

    const create = http.expectOne('/api/v1/jobs');
    create.flush(
      {
        type: 'https://httpstatuses.io/400',
        title: 'Validation failed',
        status: 400,
        code: 'JOB_INVALID',
        detail: 'One or more job fields are invalid.',
        errors: {
          slug: ['Slug must contain lowercase letters, digits and single hyphens only.'],
        },
      },
      { status: 400, statusText: 'Bad Request' },
    );
    fixture.detectChanges();
    await fixture.whenStable();

    expect(element.querySelector('#job-slug-error')?.textContent).toContain('Slug must contain lowercase');
    expect(element.querySelector('[role="alert"]')?.textContent).toContain('Slug must contain lowercase');
    expect(navigate).not.toHaveBeenCalled();
    http.verify();
  });
});
