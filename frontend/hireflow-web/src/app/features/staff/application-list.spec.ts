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
import { ApplicationListPage } from './application-list';

const PAGE = {
  items: [
    {
      applicationId: 31,
      applicationNo: 'APP-2027-0001',
      jobId: 11,
      jobNo: 'JOB-2027-0003',
      jobTitle: 'Senior Software Engineer',
      candidateId: 7,
      candidateName: 'Cara Candidate',
      status: 'Applied',
      appliedAtUtc: '2027-01-03T10:05:00Z',
      updatedAtUtc: null,
    },
    {
      applicationId: 32,
      applicationNo: 'APP-2027-0002',
      jobId: 11,
      jobNo: 'JOB-2027-0003',
      jobTitle: 'Senior Software Engineer',
      candidateId: 8,
      candidateName: 'Dev Candidate',
      status: 'Shortlisted',
      appliedAtUtc: '2027-01-02T10:05:00Z',
      updatedAtUtc: '2027-01-04T10:05:00Z',
    },
  ],
  page: 1,
  pageSize: 20,
  totalRecords: 2,
  totalPages: 1,
};

function setup(query: Record<string, string> = {}) {
  TestBed.configureTestingModule({
    imports: [ApplicationListPage],
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideRouter([]),
      {
        provide: ActivatedRoute,
        useValue: {
          snapshot: {
            paramMap: convertToParamMap({}),
            params: {},
            queryParamMap: convertToParamMap(query),
          },
        },
      },
    ],
  });
  const fixture = TestBed.createComponent(ApplicationListPage);
  const http = TestBed.inject(HttpTestingController);
  fixture.detectChanges();
  return { fixture, http, page: fixture.componentInstance as any };
}

describe('ApplicationListPage', () => {
  it('lists scoped applications and filters by status, search, sort and jobId', async () => {
    const { fixture, http, page } = setup({ jobId: '11' });
    const first = http.expectOne((req) => req.url === '/api/v1/applications');
    expect(first.request.params.get('page')).toBe('1');
    expect(first.request.params.get('pageSize')).toBe('20');
    expect(first.request.params.get('sort')).toBe('appliedAtUtc');
    expect(first.request.params.get('direction')).toBe('desc');
    expect(first.request.params.get('jobId')).toBe('11');
    first.flush(PAGE);
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.textContent).toContain('Showing applications for job #11 only.');
    expect(element.textContent).toContain('2 applications');
    expect(element.textContent).toContain('Cara Candidate');
    expect(element.textContent).toContain('Shortlisted');
    expect(element.querySelector('a[href="/staff/applications/31"]')?.textContent).toContain(
      'APP-2027-0001',
    );
    expect(element.querySelector('a[href="/staff/jobs/11"]')?.textContent).toContain(
      'JOB-2027-0003',
    );

    page.statusFilter = 'Shortlisted';
    page.changeStatus('Shortlisted');
    const filtered = http.expectOne((req) => req.url === '/api/v1/applications');
    expect(filtered.request.params.get('status')).toBe('Shortlisted');
    expect(filtered.request.params.get('jobId')).toBe('11');
    filtered.flush({ ...PAGE, totalRecords: 1, items: [PAGE.items[1]] });

    page.searchInput = '  Cara  ';
    page.search();
    const searched = http.expectOne((req) => req.url === '/api/v1/applications');
    expect(searched.request.params.get('search')).toBe('Cara');
    expect(searched.request.params.get('status')).toBe('Shortlisted');
    searched.flush(PAGE);

    page.changeSort('applicationNo:asc');
    const sorted = http.expectOne((req) => req.url === '/api/v1/applications');
    expect(sorted.request.params.get('sort')).toBe('applicationNo');
    expect(sorted.request.params.get('direction')).toBe('asc');
    sorted.flush(PAGE);
    fixture.detectChanges();
    http.verify();
  });

  it('shows an empty state and retries after a transient error', async () => {
    const { fixture, http } = setup();
    const element = fixture.nativeElement as HTMLElement;
    http.expectOne((req) => req.url === '/api/v1/applications').flush(
      {
        title: 'Forbidden',
        status: 403,
        code: 'FORBIDDEN',
        detail: 'You do not have access to these applications.',
      },
      { status: 403, statusText: 'Forbidden' },
    );
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.querySelector('[role="alert"]')?.textContent).toContain(
      'You do not have access to these applications.',
    );
    const retry = Array.from(element.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Retry',
    );
    retry!.click();
    http.expectOne((req) => req.url === '/api/v1/applications').flush({
      items: [],
      page: 1,
      pageSize: 20,
      totalRecords: 0,
      totalPages: 0,
    });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.textContent).toContain('No applications match your filters.');
    http.verify();
  });
});
