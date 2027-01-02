import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { CandidateApplicationsPage } from './candidate-application-list';

const PAGE = {
  items: [
    {
      applicationId: 31,
      applicationNo: 'APP-2027-0001',
      jobId: 11,
      jobTitle: 'Senior Software Engineer',
      jobSlug: 'senior-software-engineer',
      status: 'Under review',
      appliedAtUtc: '2027-01-03T10:05:00Z',
      canWithdraw: true,
    },
    {
      applicationId: 32,
      applicationNo: 'APP-2027-0002',
      jobId: 12,
      jobTitle: 'Product Designer',
      jobSlug: 'product-designer',
      status: 'Not proceeding',
      appliedAtUtc: '2027-01-01T09:00:00Z',
      canWithdraw: false,
    },
  ],
  page: 1,
  pageSize: 20,
  totalRecords: 2,
  totalPages: 1,
};

function setup() {
  TestBed.configureTestingModule({
    imports: [CandidateApplicationsPage],
    providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
  });
  const fixture = TestBed.createComponent(CandidateApplicationsPage);
  const http = TestBed.inject(HttpTestingController);
  fixture.detectChanges();
  return { fixture, http };
}

describe('CandidateApplicationsPage', () => {
  it('lists only the public-safe candidate projection with progress links', async () => {
    const { fixture, http } = setup();
    const request = http.expectOne(
      (req) => req.url === '/api/v1/applications/me',
    );
    expect(request.request.method).toBe('GET');
    expect(request.request.params.get('page')).toBe('1');
    expect(request.request.params.get('pageSize')).toBe('20');
    expect(request.request.params.get('sort')).toBe('appliedAtUtc');
    expect(request.request.params.get('direction')).toBe('desc');
    request.flush(PAGE);
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.textContent).toContain('2 applications');
    expect(element.textContent).toContain('Under review');
    expect(element.textContent).toContain('Not proceeding');
    expect(element.textContent).not.toContain('Rejected');
    const detailLink = element.querySelector('a[href="/candidate/applications/31"]');
    expect(detailLink?.textContent).toContain('APP-2027-0001');
    expect(element.querySelector('a[href="/careers/jobs/product-designer"]')?.textContent).toContain(
      'Product Designer',
    );
    expect(element.querySelector('a[href="/candidate/applications/32"]')).not.toBeNull();
    http.verify();
  });

  it('shows an empty state with a link to open jobs', async () => {
    const { fixture, http } = setup();
    http.expectOne((req) => req.url === '/api/v1/applications/me').flush({
      items: [],
      page: 1,
      pageSize: 20,
      totalRecords: 0,
      totalPages: 0,
    });
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.textContent).toContain('You have not applied to any jobs yet.');
    expect(element.querySelector('a[href="/careers/jobs"]')).not.toBeNull();
    http.verify();
  });

  it('recovers from a transient error with retry', async () => {
    const { fixture, http } = setup();
    http.expectOne((req) => req.url === '/api/v1/applications/me').flush(
      {
        title: 'Server error',
        status: 500,
        code: 'INTERNAL_ERROR',
        detail: 'Could not load your applications.',
      },
      { status: 500, statusText: 'Server Error' },
    );
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('[role="alert"]')?.textContent).toContain(
      'Could not load your applications.',
    );
    const retry = Array.from(element.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Retry',
    );
    retry!.click();
    http.expectOne((req) => req.url === '/api/v1/applications/me').flush(PAGE);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.textContent).toContain('APP-2027-0001');
    http.verify();
  });
});
