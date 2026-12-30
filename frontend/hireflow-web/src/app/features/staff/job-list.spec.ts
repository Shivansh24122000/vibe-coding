import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { PermissionCodes } from '../../core/auth/permissions';
import { JobListPage } from './job-list';

const ITEM = {
  jobId: 8,
  jobNo: 'JOB-2026-0001',
  requisitionId: 42,
  requestNo: 'REQ-2026-0001',
  title: 'Senior Software Engineer',
  slug: 'senior-software-engineer',
  status: 'Published',
  locationId: 1,
  locationName: 'Bengaluru',
  workModeId: 2,
  workModeName: 'Hybrid',
  allocatedVacancies: 2,
  deadlineUtc: '2027-03-01T10:00:00Z',
  publishedAtUtc: '2027-01-05T10:00:00Z',
  createdAtUtc: '2026-12-30T10:00:00Z',
  updatedAtUtc: '2026-12-30T10:30:00Z',
};

const PAGE = { items: [ITEM], page: 1, pageSize: 20, totalRecords: 25, totalPages: 2 };

function setup(permissions: readonly string[]) {
  TestBed.configureTestingModule({
    imports: [JobListPage],
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideRouter([]),
      {
        provide: AuthService,
        useValue: { hasPermission: (code: string) => permissions.includes(code) },
      },
    ],
  });
  const fixture = TestBed.createComponent(JobListPage);
  const http = TestBed.inject(HttpTestingController);
  return { fixture, http, page: fixture.componentInstance as any };
}

describe('JobListPage', () => {
  it('lists jobs with search, status, sorting and pagination for recruiters', async () => {
    const { fixture, http, page } = setup([
      PermissionCodes.JobRead,
      PermissionCodes.JobManage,
    ]);
    const initial = http.expectOne((request) => request.url === '/api/v1/jobs');
    expect(initial.request.params.get('page')).toBe('1');
    expect(initial.request.params.get('pageSize')).toBe('20');
    expect(initial.request.params.get('sort')).toBe('createdAtUtc');
    expect(initial.request.params.get('direction')).toBe('desc');
    expect(initial.request.params.get('status')).toBeNull();
    initial.flush(PAGE);
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('tbody tr')?.textContent).toContain('JOB-2026-0001');
    expect(element.querySelector('tbody tr')?.textContent).toContain('Senior Software Engineer');
    expect(element.querySelector('tbody tr')?.textContent).toContain('REQ-2026-0001');
    expect(element.querySelector('tbody tr')?.textContent).toContain('Bengaluru');
    expect(element.querySelector('tbody tr')?.textContent).toContain('Published');
    expect(element.querySelector('caption')?.textContent).toContain('25 jobs');
    expect(element.querySelector('a[href="/staff/jobs/new"]')).not.toBeNull();
    expect(element.querySelector('a[href="/staff/jobs/8"]')).not.toBeNull();

    const nextButton = Array.from(element.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Next',
    );
    nextButton!.click();
    const pageTwo = http.expectOne((request) => request.url === '/api/v1/jobs');
    expect(pageTwo.request.params.get('page')).toBe('2');
    pageTwo.flush({ ...PAGE, page: 2, items: [] });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.textContent).toContain('No jobs match your filters.');

    page.changeStatus('OnHold');
    const statusFilter = http.expectOne((request) => request.url === '/api/v1/jobs');
    expect(statusFilter.request.params.get('status')).toBe('OnHold');
    expect(statusFilter.request.params.get('page')).toBe('1');
    statusFilter.flush(PAGE);
    fixture.detectChanges();

    page.changeSort('deadlineUtc:asc');
    const sorted = http.expectOne((request) => request.url === '/api/v1/jobs');
    expect(sorted.request.params.get('sort')).toBe('deadlineUtc');
    expect(sorted.request.params.get('direction')).toBe('asc');
    sorted.flush(PAGE);

    const searchInput = element.querySelector('input[type="search"]') as HTMLInputElement;
    searchInput.value = '  senior  ';
    searchInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    await fixture.whenStable();
    element.querySelector('form')!.dispatchEvent(new Event('submit'));
    const searched = http.expectOne((request) => request.url === '/api/v1/jobs');
    expect(searched.request.params.get('search')).toBe('senior');
    expect(searched.request.params.get('page')).toBe('1');
    searched.flush(PAGE);
    fixture.detectChanges();
    http.verify();
  });

  it('hides create controls for read-only job viewers and shows retry on load failure', async () => {
    const { fixture, http } = setup([PermissionCodes.JobRead]);
    const initial = http.expectOne((request) => request.url === '/api/v1/jobs');
    initial.flush(
      {
        title: 'Server error',
        status: 500,
        code: 'INTERNAL_ERROR',
        detail: 'Could not load jobs.',
      },
      { status: 500, statusText: 'Server Error' },
    );
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.textContent).not.toContain('New job');
    expect(element.querySelector('[role="alert"]')?.textContent).toContain('Could not load jobs.');

    const retry = Array.from(element.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Retry',
    );
    retry!.click();
    const second = http.expectOne((request) => request.url === '/api/v1/jobs');
    second.flush({ ...PAGE, items: [], totalRecords: 0, totalPages: 0 });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.textContent).toContain('No jobs match your filters.');
    http.verify();
  });
});
