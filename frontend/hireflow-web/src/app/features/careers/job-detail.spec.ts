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
import { AuthService } from '../../core/auth/auth.service';
import { PermissionCodes } from '../../core/auth/permissions';
import { JobDetail } from './job-detail';

const DETAIL = {
  jobId: 11,
  status: 'Published',
  slug: 'senior-software-engineer',
  title: 'Senior Software Engineer',
  description: 'Build the hiring platform.\nWork with product and design.',
  locationId: 1,
  locationName: 'Bengaluru',
  workModeId: 3,
  workModeName: 'Hybrid',
  allocatedVacancies: 2,
  deadlineUtc: '2027-03-01T10:00:00Z',
  publishedAtUtc: '2027-01-05T10:00:00Z',
  minExperienceMonths: 24,
  maxExperienceMonths: 48,
  designationName: 'Senior Engineer',
  employmentTypeName: 'Full Time',
  skills: [
    { skillId: 4, name: 'C#', required: true },
    { skillId: 5, name: 'SQL', required: true },
  ],
};

function setup(
  slug = 'senior-software-engineer',
  auth: {
    authenticated?: boolean;
    candidate?: boolean;
    permissions?: readonly string[];
  } = {},
) {
  const authenticated = auth.authenticated ?? false;
  const candidate = auth.candidate ?? false;
  const permissions = auth.permissions ?? [];
  TestBed.configureTestingModule({
    imports: [JobDetail],
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideRouter([]),
      {
        provide: ActivatedRoute,
        useValue: {
          snapshot: {
            paramMap: convertToParamMap({ slug }),
            params: {},
            queryParamMap: convertToParamMap({}),
          },
        },
      },
      {
        provide: AuthService,
        useValue: {
          isAuthenticated: () => authenticated,
          isCandidate: () => candidate,
          displayName: () => (authenticated ? 'Cara Candidate' : ''),
          hasPermission: (code: string) => permissions.includes(code),
        },
      },
    ],
  });
  const fixture = TestBed.createComponent(JobDetail);
  const http = TestBed.inject(HttpTestingController);
  return { fixture, http };
}

describe('JobDetail', () => {
  it('shows public job details and gates applying behind candidate sign-in', async () => {
    const { fixture, http } = setup();
    const request = http.expectOne('/api/v1/public/jobs/senior-software-engineer');
    expect(request.request.method).toBe('GET');
    request.flush(DETAIL);
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('h1')?.textContent).toContain('Senior Software Engineer');
    expect(element.textContent).toContain('Bengaluru');
    expect(element.textContent).toContain('Hybrid');
    expect(element.textContent).toContain('Senior Engineer');
    expect(element.textContent).toContain('Full Time');
    expect(element.textContent).toContain('24–48 months');
    expect(element.textContent).toContain('Build the hiring platform.');
    expect(element.textContent).toContain('C#');
    expect(element.textContent).not.toContain('Apply now');

    const signIn = Array.from(element.querySelectorAll('a')).find(
      (anchor) => anchor.textContent?.trim() === 'Sign in to apply',
    );
    expect(signIn).toBeTruthy();
    const href = decodeURIComponent(signIn!.getAttribute('href') ?? '');
    expect(href).toContain('/auth/login');
    expect(href).toContain('returnUrl=/careers/jobs/senior-software-engineer');
    expect(element.querySelector('a[href="/auth/register"]')?.textContent).toContain(
      'Create a candidate account',
    );
    http.verify();
  });

  it('lets a signed-in candidate apply with a ready resume and shows the created application', async () => {
    const { fixture, http } = setup('senior-software-engineer', {
      authenticated: true,
      candidate: true,
      permissions: [PermissionCodes.ApplicationApply],
    });
    http.expectOne('/api/v1/public/jobs/senior-software-engineer').flush(DETAIL);
    fixture.detectChanges();
    await fixture.whenStable();

    const documents = http.expectOne('/api/v1/candidates/me/documents');
    expect(documents.request.method).toBe('GET');
    documents.flush([
      {
        documentId: 12,
        versionNo: 2,
        originalName: 'resume-v2.pdf',
        contentType: 'application/pdf',
        byteSize: 4096,
        sha256: 'cd'.repeat(32),
        scanStatus: 'Ready',
        uploadedAtUtc: '2027-01-02T10:00:00Z',
      },
      {
        documentId: 11,
        versionNo: 1,
        originalName: 'resume-v1.pdf',
        contentType: 'application/pdf',
        byteSize: 2048,
        sha256: 'ab'.repeat(32),
        scanStatus: 'Ready',
        uploadedAtUtc: '2027-01-01T10:00:00Z',
      },
      {
        documentId: 13,
        versionNo: 3,
        originalName: 'pending.pdf',
        contentType: 'application/pdf',
        byteSize: 1024,
        sha256: 'ef'.repeat(32),
        scanStatus: 'Quarantined',
        uploadedAtUtc: '2027-01-03T10:00:00Z',
      },
    ]);
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.textContent).toContain('Cara Candidate');
    expect(element.textContent).not.toContain('Sign in to apply');
    const options = Array.from(element.querySelectorAll('#apply-resume option')).map((option) =>
      option.textContent?.trim(),
    );
    expect(options.length).toBe(2);
    expect(options[0]).toContain('Version 2');
    expect(element.textContent).not.toContain('pending.pdf');

    const submit = Array.from(element.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Submit application',
    );
    submit!.click();

    const create = http.expectOne('/api/v1/jobs/11/applications');
    expect(create.request.method).toBe('POST');
    expect(create.request.body).toEqual({ resumeDocumentId: 12, source: 'CareerPortal' });
    create.flush({
      applicationId: 31,
      applicationNo: 'APP-2027-0001',
      jobId: 11,
      status: 'Applied',
      appliedAtUtc: '2027-01-03T10:05:00Z',
    });
    fixture.detectChanges();
    await fixture.whenStable();

    expect(element.textContent).toContain('Application APP-2027-0001 submitted.');
    const view = Array.from(element.querySelectorAll('a')).find((anchor) =>
      anchor.textContent?.includes('View my application'),
    );
    expect(view?.getAttribute('href')).toBe('/candidate/applications/31');
    http.verify();
  });

  it('explains that a ready resume is required before applying', async () => {
    const { fixture, http } = setup('senior-software-engineer', {
      authenticated: true,
      candidate: true,
      permissions: [PermissionCodes.ApplicationApply],
    });
    http.expectOne('/api/v1/public/jobs/senior-software-engineer').flush(DETAIL);
    fixture.detectChanges();
    await fixture.whenStable();

    http.expectOne('/api/v1/candidates/me/documents').flush([
      {
        documentId: 13,
        versionNo: 1,
        originalName: 'pending.pdf',
        contentType: 'application/pdf',
        byteSize: 1024,
        sha256: 'ef'.repeat(32),
        scanStatus: 'Quarantined',
        uploadedAtUtc: '2027-01-03T10:00:00Z',
      },
    ]);
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.textContent).toContain(
      'Upload a PDF resume in your profile before applying',
    );
    expect(element.querySelector('a[href="/candidate/profile"]')?.textContent).toContain(
      'Update profile and resumes',
    );
    http.verify();
  });

  it('shows a duplicate application error from the API', async () => {
    const { fixture, http } = setup('senior-software-engineer', {
      authenticated: true,
      candidate: true,
      permissions: [PermissionCodes.ApplicationApply],
    });
    http.expectOne('/api/v1/public/jobs/senior-software-engineer').flush(DETAIL);
    fixture.detectChanges();
    await fixture.whenStable();

    http.expectOne('/api/v1/candidates/me/documents').flush([
      {
        documentId: 12,
        versionNo: 1,
        originalName: 'resume.pdf',
        contentType: 'application/pdf',
        byteSize: 4096,
        sha256: 'cd'.repeat(32),
        scanStatus: 'Ready',
        uploadedAtUtc: '2027-01-02T10:00:00Z',
      },
    ]);
    fixture.detectChanges();
    await fixture.whenStable();

    const submit = Array.from(
      (fixture.nativeElement as HTMLElement).querySelectorAll('button'),
    ).find((button) => button.textContent?.trim() === 'Submit application');
    submit!.click();
    http.expectOne('/api/v1/jobs/11/applications').flush(
      {
        title: 'Conflict',
        status: 409,
        code: 'APPLICATION_DUPLICATE',
        detail: 'An application for this job already exists for this candidate.',
      },
      { status: 409, statusText: 'Conflict' },
    );
    fixture.detectChanges();
    await fixture.whenStable();

    expect(fixture.nativeElement.textContent).toContain('You have already applied for this job.');
    http.verify();
  });

  it('treats a concealed non-accepting job (404) as not available', async () => {
    const { fixture, http } = setup('held-job');
    http.expectOne('/api/v1/public/jobs/held-job').flush(
      {
        title: 'Not found',
        status: 404,
        code: 'JOB_NOT_FOUND',
        detail: 'The job was not found.',
      },
      { status: 404, statusText: 'Not Found' },
    );
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('h1')?.textContent).toContain('Job not available');
    expect(element.textContent).toContain('no longer accepting applications');
    expect(element.querySelector('a[href="/careers/jobs"]')).not.toBeNull();
    http.verify();
  });

  it('recovers from a transient load error with retry', async () => {
    const { fixture, http } = setup();
    http.expectOne('/api/v1/public/jobs/senior-software-engineer').flush(
      {
        title: 'Server error',
        status: 500,
        code: 'INTERNAL_ERROR',
        detail: 'Could not load this job.',
      },
      { status: 500, statusText: 'Server Error' },
    );
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('[role="alert"]')?.textContent).toContain('Could not load this job.');
    const retry = Array.from(element.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Try again',
    );
    retry!.click();
    const second = http.expectOne('/api/v1/public/jobs/senior-software-engineer');
    second.flush(DETAIL);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.querySelector('h1')?.textContent).toContain('Senior Software Engineer');
    http.verify();
  });
});
