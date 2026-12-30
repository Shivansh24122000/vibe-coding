import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { CareersHome } from './careers-home';

const PAGE = {
  items: [
    {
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
      skills: [],
    },
  ],
  page: 1,
  pageSize: 3,
  totalRecords: 1,
  totalPages: 1,
};

function setup() {
  TestBed.configureTestingModule({
    imports: [CareersHome],
    providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
  });
  const fixture = TestBed.createComponent(CareersHome);
  const http = TestBed.inject(HttpTestingController);
  return { fixture, http };
}

describe('CareersHome', () => {
  it('shows the hero and the latest open roles', async () => {
    const { fixture, http } = setup();
    const request = http.expectOne((candidate) => candidate.url === '/api/v1/public/jobs');
    expect(request.request.params.get('page')).toBe('1');
    expect(request.request.params.get('pageSize')).toBe('3');
    expect(request.request.params.get('sort')).toBe('publishedAtUtc');
    expect(request.request.params.get('direction')).toBe('desc');
    request.flush(PAGE);
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('h1')?.textContent).toContain('Build your career with HireFlow');
    expect(element.querySelector('.preview-card h3 a')?.textContent).toContain(
      'Senior Software Engineer',
    );
    expect(element.querySelector('.preview-card h3 a')?.getAttribute('href')).toBe(
      '/careers/jobs/senior-software-engineer',
    );
    expect(element.querySelector('a[href="/careers/jobs"]')).not.toBeNull();
    http.verify();
  });

  it('keeps the hero usable when the latest roles preview fails', async () => {
    const { fixture, http } = setup();
    http.expectOne((candidate) => candidate.url === '/api/v1/public/jobs').flush(
      {
        title: 'Server error',
        status: 500,
        code: 'INTERNAL_ERROR',
        detail: 'Unavailable',
      },
      { status: 500, statusText: 'Server Error' },
    );
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('h1')?.textContent).toContain('Build your career with HireFlow');
    expect(element.textContent).toContain('Latest roles could not be loaded.');
    expect(element.querySelector('a[href="/careers/jobs"]')).not.toBeNull();
    http.verify();
  });
});
