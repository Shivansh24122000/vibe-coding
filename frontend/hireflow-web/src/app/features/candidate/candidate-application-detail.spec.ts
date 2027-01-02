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
import { CandidateApplicationDetailPage } from './candidate-application-detail';

const ETAG = '"AAAAAAAAAAA="';
const NEXT_ETAG = '"AQEBAQEBAQE="';

const DETAIL = {
  applicationId: 31,
  applicationNo: 'APP-2027-0001',
  jobId: 11,
  jobTitle: 'Senior Software Engineer',
  jobSlug: 'senior-software-engineer',
  status: 'Under review',
  appliedAtUtc: '2027-01-03T10:05:00Z',
  updatedAtUtc: null,
  resume: {
    documentId: 12,
    versionNo: 2,
    originalName: 'resume-v2.pdf',
    byteSize: 4096,
    scanStatus: 'Ready',
    uploadedAtUtc: '2027-01-02T10:00:00Z',
  },
  actions: { canWithdraw: true },
};

const HISTORY = {
  candidateSafe: true,
  internal: [],
  candidate: [
    { fromStatus: null, toStatus: 'Submitted', occurredAtUtc: '2027-01-03T10:05:00Z' },
    { fromStatus: 'Submitted', toStatus: 'Under review', occurredAtUtc: '2027-01-04T08:15:00Z' },
  ],
};

function setup(id = '31', detail: typeof DETAIL = DETAIL) {
  TestBed.configureTestingModule({
    imports: [CandidateApplicationDetailPage],
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideRouter([]),
      {
        provide: ActivatedRoute,
        useValue: {
          snapshot: {
            paramMap: convertToParamMap({ id }),
            params: {},
            queryParamMap: convertToParamMap({}),
          },
        },
      },
    ],
  });
  const fixture = TestBed.createComponent(CandidateApplicationDetailPage);
  const http = TestBed.inject(HttpTestingController);
  fixture.detectChanges();

  const get = http.expectOne(`/api/v1/applications/${id}`);
  expect(get.request.method).toBe('GET');
  get.flush(detail, { headers: { ETag: ETAG } });
  http.expectOne(`/api/v1/applications/${id}/history`).flush(HISTORY);
  fixture.detectChanges();
  return { fixture, http, page: fixture.componentInstance as any };
}

describe('CandidateApplicationDetailPage', () => {
  it('renders safe detail, history and submitted resume metadata', async () => {
    const { fixture, http } = setup();
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('h1')?.textContent).toContain('Senior Software Engineer');
    expect(element.textContent).toContain('APP-2027-0001');
    expect(element.textContent).toContain('Under review');
    expect(element.textContent).toContain('resume-v2.pdf');
    expect(element.textContent).toContain('Submitted → Under review');
    expect(element.textContent).not.toContain('Recruiter note');
    expect(element.textContent).not.toContain('Rejection reason');
    expect(element.querySelector('a[href="/careers/jobs/senior-software-engineer"]')).not.toBeNull();
    http.verify();
  });

  it('withdraws with the current ETag and an optional reason', async () => {
    const { fixture, http, page } = setup();
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    page.openWithdrawDialog();
    fixture.detectChanges();
    const dialog = element.querySelector('[role="dialog"]');
    expect(dialog).not.toBeNull();
    page.withdrawReason = 'Accepted another offer';
    page.confirmWithdraw();

    const withdraw = http.expectOne('/api/v1/applications/31/withdraw');
    expect(withdraw.request.method).toBe('POST');
    expect(withdraw.request.headers.get('If-Match')).toBe(ETAG);
    expect(withdraw.request.body).toEqual({ reason: 'Accepted another offer' });
    withdraw.flush(
      { ...DETAIL, status: 'Withdrawn', actions: { canWithdraw: false } },
      { headers: { ETag: NEXT_ETAG } },
    );
    http.expectOne('/api/v1/applications/31/history').flush({
      candidateSafe: true,
      internal: [],
      candidate: [
        ...HISTORY.candidate,
        { fromStatus: 'Under review', toStatus: 'Withdrawn', occurredAtUtc: '2027-01-05T09:00:00Z' },
      ],
    });
    fixture.detectChanges();
    await fixture.whenStable();

    expect(element.textContent).toContain('Application withdrawn.');
    expect(element.textContent).toContain('Withdrawn');
    expect(element.querySelector('[role="dialog"]')).toBeNull();
    expect(
      Array.from(element.querySelectorAll('button')).some(
        (button) => button.textContent?.trim() === 'Withdraw application',
      ),
    ).toBe(false);
    http.verify();
  });

  it('handles a stale ETag on withdrawal by closing the dialog and asking to reload', async () => {
    const { fixture, http, page } = setup();
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    page.openWithdrawDialog();
    page.confirmWithdraw();
    const withdraw = http.expectOne('/api/v1/applications/31/withdraw');
    expect(withdraw.request.body).toEqual({ reason: null });
    withdraw.flush(
      {
        title: 'Precondition failed',
        status: 412,
        code: 'PRECONDITION_FAILED',
        detail: 'Use the current application ETag.',
      },
      { status: 412, statusText: 'Precondition Failed' },
    );
    fixture.detectChanges();

    expect(element.querySelector('[role="dialog"]')).toBeNull();
    expect(element.textContent).toContain('This application changed. Reload it before trying again.');
    const reload = Array.from(element.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Reload application',
    );
    reload!.click();
    http.expectOne('/api/v1/applications/31').flush(
      { ...DETAIL, status: 'Rejected', actions: { canWithdraw: false } },
      { headers: { ETag: NEXT_ETAG } },
    );
    http.expectOne('/api/v1/applications/31/history').flush(HISTORY);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.textContent).toContain('Rejected');
    http.verify();
  });

  it('hides withdrawal for terminal applications and validates a missing id', async () => {
    const { fixture, http } = setup('31', {
      ...DETAIL,
      status: 'Offer accepted',
      actions: { canWithdraw: false },
    });
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;
    expect(element.textContent).not.toContain('Withdraw application');
    expect(element.querySelector('#withdraw-heading')).toBeNull();
    http.verify();

    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      imports: [CandidateApplicationDetailPage],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              paramMap: convertToParamMap({ id: 'not-a-number' }),
              params: {},
              queryParamMap: convertToParamMap({}),
            },
          },
        },
      ],
    });
    const badFixture = TestBed.createComponent(CandidateApplicationDetailPage);
    const badHttp = TestBed.inject(HttpTestingController);
    badFixture.detectChanges();
    expect(badFixture.nativeElement.textContent).toContain('Application not found.');
    badHttp.verify();
  });
});
