import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import {
  ActivatedRoute,
  convertToParamMap,
  provideRouter,
} from '@angular/router';
import { JobDetailPage } from './job-detail';

const FIRST_ETAG = '"AAAAAAAAAAA="';
const SECOND_ETAG = '"AQEBAQEBAQE="';

const DRAFT_DETAIL = {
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

const PUBLISHED_DETAIL = {
  ...DRAFT_DETAIL,
  status: 'Published',
  publishedAtUtc: '2026-12-30T11:00:00Z',
  actions: { canEdit: true, canPublish: false, canHold: true, canResume: false, canClose: true, canCancel: true },
};

function setup(routeId = '8') {
  TestBed.configureTestingModule({
    imports: [JobDetailPage],
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideRouter([]),
      {
        provide: ActivatedRoute,
        useValue: {
          snapshot: {
            paramMap: convertToParamMap({ id: routeId }),
            params: {},
            queryParamMap: convertToParamMap({}),
          },
        },
      },
    ],
  });
  const fixture = TestBed.createComponent(JobDetailPage);
  const http = TestBed.inject(HttpTestingController);
  return { fixture, http, page: fixture.componentInstance as any };
}

function findButton(root: ParentNode, text: string): HTMLButtonElement {
  const button = Array.from(root.querySelectorAll('button')).find(
    (candidate) => candidate.textContent?.trim() === text,
  );
  if (!button) throw new Error(`Button not found: ${text}`);
  return button as HTMLButtonElement;
}

function dialog(element: HTMLElement): HTMLElement {
  const panel = element.querySelector('[role="dialog"]') as HTMLElement | null;
  if (!panel) throw new Error('Dialog not open');
  return panel;
}

function pageDialogReason(
  fixture: { componentInstance: unknown; detectChanges: () => void },
  value: string,
): void {
  (fixture.componentInstance as { dialogReason: string }).dialogReason = value;
  fixture.detectChanges();
}

async function loadInitial(
  http: HttpTestingController,
  fixture: { detectChanges: () => void; whenStable: () => Promise<unknown> },
  detail: object,
): Promise<void> {
  const request = http.expectOne('/api/v1/jobs/8');
  expect(request.request.method).toBe('GET');
  request.flush(detail, { headers: { ETag: FIRST_ETAG } });
  fixture.detectChanges();
  await fixture.whenStable();
}

describe('JobDetailPage', () => {
  it('shows draft job details and publishes with If-Match', async () => {
    const { fixture, http } = setup();
    await loadInitial(http, fixture, DRAFT_DETAIL);
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('h1')?.textContent).toContain('Senior Software Engineer');
    expect(element.querySelector('.status')?.textContent).toContain('Draft');
    expect(element.textContent).toContain('JOB-2026-0001');
    expect(element.textContent).toContain('REQ-2026-0001');
    expect(element.textContent).toContain('Engineering');
    expect(element.textContent).toContain('Build the hiring platform.');
    expect(element.textContent).toContain('C#');
    expect(element.textContent).toContain('Rita Recruiter');
    expect(element.querySelector('a[href="/staff/jobs/8/edit"]')).not.toBeNull();
    expect(element.querySelector('.actions')?.textContent).toContain('Publish job');
    expect(element.querySelector('.actions')?.textContent).toContain('Cancel job');
    expect(element.querySelector('.actions')?.textContent).not.toContain('Put on hold');

    findButton(element, 'Publish job').click();
    fixture.detectChanges();
    await fixture.whenStable();
    const panel = dialog(element);
    findButton(panel, 'Publish job').click();
    fixture.detectChanges();

    const publish = http.expectOne('/api/v1/jobs/8/publish');
    expect(publish.request.method).toBe('POST');
    expect(publish.request.headers.get('If-Match')).toBe(FIRST_ETAG);
    expect(publish.request.body).toBeNull();
    publish.flush(PUBLISHED_DETAIL, { headers: { ETag: SECOND_ETAG } });
    fixture.detectChanges();
    await fixture.whenStable();

    expect(element.querySelector('.status')?.textContent).toContain('Published');
    expect(element.textContent).toContain('Job published to the careers portal.');
    expect(element.querySelector('.actions')?.textContent).toContain('Put on hold');
    expect(element.querySelector('.actions')?.textContent).not.toContain('Publish job');
    http.verify();
  });

  it('requires a hold reason and handles a stale ETag conflict by reloading', async () => {
    const { fixture, http } = setup();
    await loadInitial(http, fixture, PUBLISHED_DETAIL);
    const element = fixture.nativeElement as HTMLElement;

    findButton(element, 'Put on hold').click();
    fixture.detectChanges();
    await fixture.whenStable();
    const panel = dialog(element);
    findButton(panel, 'Hold job').click();
    fixture.detectChanges();
    expect(panel.textContent).toContain('Enter a reason for holding this job.');
    expect(http.match((request) => request.url.endsWith('/hold')).length).toBe(0);

    pageDialogReason(fixture, '  Hiring freeze  ');
    findButton(panel, 'Hold job').click();
    fixture.detectChanges();

    const hold = http.expectOne('/api/v1/jobs/8/hold');
    expect(hold.request.method).toBe('POST');
    expect(hold.request.headers.get('If-Match')).toBe(FIRST_ETAG);
    expect(hold.request.body).toEqual({ reason: 'Hiring freeze' });
    hold.flush(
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

    expect(element.querySelector('[role="dialog"]')).toBeNull();
    expect(element.querySelector('[role="alert"]')?.textContent).toContain(
      'This job changed. Reload it before trying again.',
    );

    findButton(element, 'Reload job').click();
    fixture.detectChanges();
    const reloaded = http.expectOne('/api/v1/jobs/8');
    reloaded.flush(
      {
        ...PUBLISHED_DETAIL,
        status: 'OnHold',
        actions: { canEdit: true, canPublish: false, canHold: false, canResume: true, canClose: true, canCancel: true },
      },
      { headers: { ETag: SECOND_ETAG } },
    );
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.querySelector('.status')?.textContent).toContain('OnHold');
    expect(element.querySelector('.actions')?.textContent).toContain('Resume job');

    findButton(element, 'Cancel job').click();
    fixture.detectChanges();
    await fixture.whenStable();
    const cancelPanel = dialog(element);
    findButton(cancelPanel, 'Cancel job').click();
    fixture.detectChanges();
    expect(cancelPanel.textContent).toContain('Enter a reason for cancelling this job.');

    pageDialogReason(fixture, 'Role withdrawn');
    findButton(cancelPanel, 'Cancel job').click();
    fixture.detectChanges();
    const cancel = http.expectOne('/api/v1/jobs/8/cancel');
    expect(cancel.request.method).toBe('POST');
    expect(cancel.request.headers.get('If-Match')).toBe(SECOND_ETAG);
    expect(cancel.request.body).toEqual({ reason: 'Role withdrawn' });
    cancel.flush(
      {
        ...PUBLISHED_DETAIL,
        status: 'Cancelled',
        actions: { canEdit: false, canPublish: false, canHold: false, canResume: false, canClose: false, canCancel: false },
      },
      { headers: { ETag: '"AQEBAQEBAQE="' } },
    );
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.querySelector('.status')?.textContent).toContain('Cancelled');
    expect(element.querySelector('.actions')?.textContent?.trim()).toBe('');
    http.verify();
  });

  it('surfaces lifecycle conflicts in the dialog and lets the user retry after reloading', async () => {
    const { fixture, http } = setup();
    await loadInitial(http, fixture, DRAFT_DETAIL);
    const element = fixture.nativeElement as HTMLElement;

    findButton(element, 'Publish job').click();
    fixture.detectChanges();
    await fixture.whenStable();
    const panel = dialog(element);
    findButton(panel, 'Publish job').click();
    fixture.detectChanges();
    const publish = http.expectOne('/api/v1/jobs/8/publish');
    publish.flush(
      {
        title: 'Conflict',
        status: 409,
        code: 'JOB_DEADLINE_EXPIRED',
        detail: 'The job deadline must be in the future before publishing.',
      },
      { status: 409, statusText: 'Conflict' },
    );
    fixture.detectChanges();
    await fixture.whenStable();

    expect(element.querySelector('[role="dialog"]')).toBeNull();
    expect(element.querySelector('[role="alert"]')?.textContent).toContain(
      'The job deadline must be in the future before publishing.',
    );
    expect(element.querySelector('[role="alert"]')?.textContent).toContain('Reload it before trying again.');
    http.verify();
  });
});
