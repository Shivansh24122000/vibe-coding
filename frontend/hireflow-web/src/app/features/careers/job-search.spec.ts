import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { JobSearch } from './job-search';

const FILTERS = {
  locations: [
    { id: 1, name: 'Bengaluru' },
    { id: 2, name: 'Pune' },
  ],
  workModes: [{ id: 3, name: 'Hybrid' }],
  skills: [
    { id: 4, name: 'C#' },
    { id: 5, name: 'SQL' },
  ],
};

const JOB = {
  jobId: 11,
  status: 'Published',
  slug: 'senior-software-engineer',
  title: 'Senior Software Engineer',
  locationId: 1,
  locationName: 'Bengaluru',
  workModeId: 3,
  workModeName: 'Hybrid',
  allocatedVacancies: 2,
  deadlineUtc: '2027-03-01T10:00:00Z',
  publishedAtUtc: '2027-01-05T10:00:00Z',
  minExperienceMonths: 24,
  maxExperienceMonths: 48,
  skills: [
    { skillId: 4, name: 'C#', required: true },
    { skillId: 5, name: 'SQL', required: true },
  ],
};

const PAGE = { items: [JOB], page: 1, pageSize: 10, totalRecords: 25, totalPages: 3 };

function setup() {
  TestBed.configureTestingModule({
    imports: [JobSearch],
    providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
  });
  const fixture = TestBed.createComponent(JobSearch);
  const http = TestBed.inject(HttpTestingController);
  return { fixture, http, page: fixture.componentInstance as any };
}

async function loadInitial(http: HttpTestingController, fixture: any, pageData: object = PAGE) {
  const list = http.expectOne((request) => request.url === '/api/v1/public/jobs');
  expect(list.request.params.get('page')).toBe('1');
  expect(list.request.params.get('pageSize')).toBe('10');
  expect(list.request.params.get('sort')).toBe('publishedAtUtc');
  expect(list.request.params.get('direction')).toBe('desc');
  list.flush(pageData);
  const filters = http.expectOne('/api/v1/public/jobs/filters');
  filters.flush(FILTERS);
  fixture.detectChanges();
  await fixture.whenStable();
}

describe('JobSearch', () => {
  it('lists open jobs with search, filters, sorting and deterministic pagination', async () => {
    const { fixture, http, page } = setup();
    await loadInitial(http, fixture);
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('h1')?.textContent).toContain('Open jobs');
    expect(element.textContent).toContain('25 open jobs');
    expect(element.querySelector('.job-card h2 a')?.textContent).toContain(
      'Senior Software Engineer',
    );
    expect(element.querySelector('.job-card h2 a')?.getAttribute('href')).toBe(
      '/careers/jobs/senior-software-engineer',
    );
    expect(element.textContent).toContain('Bengaluru');
    expect(element.textContent).toContain('Hybrid');
    expect(element.textContent).toContain('C#');
    expect(element.querySelectorAll('#job-search-location option').length).toBe(3);
    expect(element.querySelectorAll('#job-search-skill option').length).toBe(3);

    const nextButton = Array.from(element.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Next',
    );
    nextButton!.click();
    const pageTwo = http.expectOne((request) => request.url === '/api/v1/public/jobs');
    expect(pageTwo.request.params.get('page')).toBe('2');
    expect(pageTwo.request.params.get('sort')).toBe('publishedAtUtc');
    pageTwo.flush({ ...PAGE, page: 2, items: [] });
    fixture.detectChanges();
    await fixture.whenStable();

    const searchInput = element.querySelector('input[type="search"]') as HTMLInputElement;
    searchInput.value = '  bengaluru  ';
    searchInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    await fixture.whenStable();
    element.querySelector('form')!.dispatchEvent(new Event('submit'));
    const searched = http.expectOne((request) => request.url === '/api/v1/public/jobs');
    expect(searched.request.params.get('search')).toBe('bengaluru');
    expect(searched.request.params.get('page')).toBe('1');
    searched.flush(PAGE);
    fixture.detectChanges();

    page.changeSort('deadlineUtc:asc');
    const sorted = http.expectOne((request) => request.url === '/api/v1/public/jobs');
    expect(sorted.request.params.get('sort')).toBe('deadlineUtc');
    expect(sorted.request.params.get('direction')).toBe('asc');
    sorted.flush(PAGE);
    fixture.detectChanges();

    page.changeFilter('location', 2);
    const filtered = http.expectOne((request) => request.url === '/api/v1/public/jobs');
    expect(filtered.request.params.get('locationId')).toBe('2');
    expect(filtered.request.params.get('page')).toBe('1');
    filtered.flush({ ...PAGE, items: [], totalRecords: 0, totalPages: 0 });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.textContent).toContain('No open jobs match your search.');

    page.clearFilters();
    const cleared = http.expectOne((request) => request.url === '/api/v1/public/jobs');
    expect(cleared.request.params.get('search')).toBeNull();
    expect(cleared.request.params.get('locationId')).toBeNull();
    expect(cleared.request.params.get('sort')).toBe('publishedAtUtc');
    cleared.flush(PAGE);
    fixture.detectChanges();
    http.verify();
  });

  it('shows an error with retry when the public listing is unavailable', async () => {
    const { fixture, http } = setup();
    const list = http.expectOne((request) => request.url === '/api/v1/public/jobs');
    list.flush(
      {
        title: 'Server error',
        status: 500,
        code: 'INTERNAL_ERROR',
        detail: 'The careers portal is temporarily unavailable.',
      },
      { status: 500, statusText: 'Server Error' },
    );
    http.expectOne('/api/v1/public/jobs/filters').flush(FILTERS);
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('[role="alert"]')?.textContent).toContain(
      'The careers portal is temporarily unavailable.',
    );
    const retry = Array.from(element.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Try again',
    );
    retry!.click();
    const second = http.expectOne((request) => request.url === '/api/v1/public/jobs');
    second.flush({ ...PAGE, items: [], totalRecords: 0, totalPages: 0 });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.textContent).toContain('No open jobs match your search.');
    http.verify();
  });
});
