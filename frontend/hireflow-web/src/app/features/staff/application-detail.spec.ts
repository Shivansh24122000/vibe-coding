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
import { vi } from 'vitest';
import { ApplicationDetailPage } from './application-detail';

const ETAG = '"AAAAAAAAAAA="';
const NEXT_ETAG = '"AQEBAQEBAQE="';

const DETAIL = {
  applicationId: 31,
  applicationNo: 'APP-2027-0001',
  jobId: 11,
  jobNo: 'JOB-2027-0003',
  jobTitle: 'Senior Software Engineer',
  jobSlug: 'senior-software-engineer',
  jobStatus: 'Published',
  deadlineUtc: '2027-03-01T10:00:00Z',
  candidateId: 7,
  candidateName: 'Cara Candidate',
  status: 'Applied',
  source: 'CareerPortal',
  appliedAtUtc: '2027-01-03T10:05:00Z',
  selectedAtUtc: null,
  updatedAtUtc: null,
  resume: {
    documentId: 12,
    versionNo: 2,
    originalName: 'resume-v2.pdf',
    byteSize: 4096,
    scanStatus: 'Ready',
    uploadedAtUtc: '2027-01-02T10:00:00Z',
  },
  profileSnapshot: {
    version: 1,
    fullName: 'Cara Candidate',
    phone: '+91 9000000000',
    location: 'Bengaluru',
    currentDesignation: 'Engineer',
    experienceMonths: 36,
    noticeDays: 30,
    portfolioUrl: null,
    linkedInUrl: null,
    education: [
      { degree: 'B.Tech', institution: 'Synthetic University', passingYear: 2022 },
    ],
    experience: [
      {
        company: 'Synthetic Labs',
        designation: 'Engineer',
        startDate: '2022-06-01',
        endDate: null,
      },
    ],
    skills: [{ skillId: 4, name: 'C#' }],
  },
  jobRequirements: {
    version: 1,
    title: 'Senior Software Engineer',
    description: 'Build the hiring platform.',
    locationId: 1,
    locationName: 'Bengaluru',
    workModeId: 2,
    workModeName: 'Hybrid',
    minExperienceMonths: 24,
    maxExperienceMonths: 48,
    skills: [{ skillId: 4, name: 'C#', required: true }],
  },
  actions: {
    canScreen: true,
    canShortlist: false,
    canReject: false,
    canSelect: false,
    canAddNote: true,
  },
};

const NOTES = [
  {
    noteId: 1,
    applicationId: 31,
    authorUserId: '11111111-1111-4111-8111-111111111111',
    authorName: 'Rita Recruiter',
    body: 'Strong profile, schedule a call.',
    createdAtUtc: '2027-01-04T09:00:00Z',
  },
];

const HISTORY = {
  candidateSafe: false,
  internal: [
    {
      historyId: 1,
      fromStatus: null,
      toStatus: 'Applied',
      actorUserId: '22222222-2222-4222-8222-222222222222',
      reason: null,
      occurredAtUtc: '2027-01-03T10:05:00Z',
    },
  ],
  candidate: [],
};

function setup(id = '31', detail: typeof DETAIL = DETAIL, notes: typeof NOTES = NOTES) {
  TestBed.configureTestingModule({
    imports: [ApplicationDetailPage],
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
  const fixture = TestBed.createComponent(ApplicationDetailPage);
  const http = TestBed.inject(HttpTestingController);
  fixture.detectChanges();

  const get = http.expectOne(`/api/v1/applications/${id}`);
  expect(get.request.method).toBe('GET');
  get.flush(detail, { headers: { ETag: ETAG } });
  http.expectOne(`/api/v1/applications/${id}/notes`).flush(notes);
  http.expectOne(`/api/v1/applications/${id}/history`).flush(HISTORY);
  fixture.detectChanges();
  return { fixture, http, page: fixture.componentInstance as any };
}

describe('ApplicationDetailPage', () => {
  it('renders internal detail, frozen snapshots, notes and history', async () => {
    const { fixture, http } = setup();
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('h1')?.textContent).toContain('Cara Candidate');
    expect(element.textContent).toContain('APP-2027-0001');
    expect(element.textContent).toContain('CareerPortal');
    expect(element.textContent).toContain('resume-v2.pdf');
    expect(element.textContent).toContain('Synthetic Labs');
    expect(element.textContent).toContain('Synthetic University');
    expect(element.textContent).toContain('C# (required)');
    expect(element.textContent).toContain('Strong profile, schedule a call.');
    expect(element.textContent).toContain('Applied');
    expect(element.textContent).not.toContain('Select candidate');
    expect(element.textContent).not.toContain('Shortlist');
    http.verify();
  });

  it('renders untrusted note and candidate text literally (XSS-safe, TC-08)', async () => {
    const hostile = 'Synthetic <img src=x onerror="window.pwned=1"> <script>window.pwned=1</script>';
    const { fixture, http } = setup('31', { ...DETAIL, candidateName: hostile }, [
      { ...NOTES[0], body: hostile },
    ]);
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.textContent).toContain(hostile);
    expect(element.querySelector('.notes img')).toBeNull();
    expect(element.querySelector('.notes script')).toBeNull();
    expect(element.querySelector('h1 img')).toBeNull();
    expect((window as unknown as { pwned?: number }).pwned).toBeUndefined();
    http.verify();
  });

  it('screens with If-Match {}, rotates the ETag and reloads history', async () => {
    const { fixture, http, page } = setup();
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    page.openDialog('screen');
    fixture.detectChanges();
    expect(element.querySelector('#application-dialog-title')?.textContent).toContain(
      'Move to screening?',
    );
    page.confirmDialog();
    const screen = http.expectOne('/api/v1/applications/31/screen');
    expect(screen.request.method).toBe('POST');
    expect(screen.request.headers.get('If-Match')).toBe(ETAG);
    expect(screen.request.body).toEqual({});
    screen.flush(
      {
        ...DETAIL,
        status: 'Screening',
        actions: { ...DETAIL.actions, canScreen: false, canShortlist: true, canReject: true },
      },
      { headers: { ETag: NEXT_ETAG } },
    );
    http.expectOne('/api/v1/applications/31/history').flush({
      candidateSafe: false,
      internal: [
        ...HISTORY.internal,
        {
          historyId: 2,
          fromStatus: 'Applied',
          toStatus: 'Screening',
          actorUserId: '11111111-1111-4111-8111-111111111111',
          reason: null,
          occurredAtUtc: '2027-01-04T10:00:00Z',
        },
      ],
      candidate: [],
    });
    fixture.detectChanges();
    await fixture.whenStable();

    expect(element.textContent).toContain('Application moved to Screening.');
    expect(element.textContent).toContain('Applied → Screening');
    expect(
      Array.from(element.querySelectorAll('button')).some(
        (button) => button.textContent?.trim() === 'Shortlist',
      ),
    ).toBe(true);
    http.verify();
  });

  it('requires a rejection reason locally and shows stale ETag conflicts for reload', async () => {
    const { fixture, http, page } = setup('31', {
      ...DETAIL,
      status: 'Shortlisted',
      actions: { ...DETAIL.actions, canScreen: false, canReject: true },
    });
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    page.openDialog('reject');
    page.dialogReason = '   ';
    page.confirmDialog();
    fixture.detectChanges();
    expect(element.querySelector('#application-dialog-error')?.textContent).toContain(
      'Enter a reason for rejecting this application.',
    );
    http.expectNone('/api/v1/applications/31/reject');

    page.dialogReason = 'Does not meet the required experience';
    page.confirmDialog();
    const reject = http.expectOne('/api/v1/applications/31/reject');
    expect(reject.request.headers.get('If-Match')).toBe(ETAG);
    expect(reject.request.body).toEqual({ reason: 'Does not meet the required experience' });
    reject.flush(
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
    expect(element.textContent).toContain(
      'This application changed. Reload it before trying again.',
    );
    http.verify();
  });

  it('selects, adds internal notes and downloads the assigned resume', async () => {
    const { fixture, http, page } = setup('31', {
      ...DETAIL,
      status: 'Interviewing',
      actions: {
        canScreen: false,
        canShortlist: false,
        canReject: false,
        canSelect: true,
        canAddNote: true,
      },
    });
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    page.openDialog('select');
    page.dialogReason = 'Best fit for the role';
    page.confirmDialog();
    const select = http.expectOne('/api/v1/applications/31/select');
    expect(select.request.body).toEqual({ reason: 'Best fit for the role' });
    expect(select.request.headers.get('If-Match')).toBe(ETAG);
    select.flush(
      {
        ...DETAIL,
        status: 'Selected',
        selectedAtUtc: '2027-01-05T11:00:00Z',
        actions: { ...DETAIL.actions, canSelect: false },
      },
      { headers: { ETag: NEXT_ETAG } },
    );
    http.expectOne('/api/v1/applications/31/history').flush(HISTORY);
    fixture.detectChanges();
    expect(element.textContent).toContain('Candidate selected.');

    page.noteBody = '  Panel feedback looks good.  ';
    page.addNote();
    const addNote = http.expectOne('/api/v1/applications/31/notes');
    expect(addNote.request.method).toBe('POST');
    expect(addNote.request.body).toEqual({ body: 'Panel feedback looks good.' });
    addNote.flush(
      {
        noteId: 2,
        applicationId: 31,
        authorUserId: '11111111-1111-4111-8111-111111111111',
        authorName: 'Rita Recruiter',
        body: 'Panel feedback looks good.',
        createdAtUtc: '2027-01-05T11:05:00Z',
      },
      { status: 201, statusText: 'Created' },
    );
    http.expectOne('/api/v1/applications/31/notes').flush([
      ...NOTES,
      {
        noteId: 2,
        applicationId: 31,
        authorUserId: '11111111-1111-4111-8111-111111111111',
        authorName: 'Rita Recruiter',
        body: 'Panel feedback looks good.',
        createdAtUtc: '2027-01-05T11:05:00Z',
      },
    ]);
    fixture.detectChanges();
    expect(element.textContent).toContain('Panel feedback looks good.');

    const createObjectUrl = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:resume');
    const revokeObjectUrl = vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => {});
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {});
    page.downloadResume(DETAIL);
    const download = http.expectOne('/api/v1/documents/12/download');
    expect(download.request.responseType).toBe('blob');
    download.flush(new Blob(['%PDF-1.7'], { type: 'application/pdf' }));
    expect(createObjectUrl).toHaveBeenCalledOnce();
    expect(click).toHaveBeenCalledOnce();
    expect(revokeObjectUrl).toHaveBeenCalledWith('blob:resume');
    createObjectUrl.mockRestore();
    revokeObjectUrl.mockRestore();
    click.mockRestore();
    http.verify();
  });

  it('conceals a 404 resume download and validates a missing id', async () => {
    const { fixture, http, page } = setup();
    await fixture.whenStable();
    page.downloadResume(DETAIL);
    http.expectOne('/api/v1/documents/12/download').flush(
      new Blob(
        [
          JSON.stringify({
            title: 'Not found',
            status: 404,
            code: 'DOCUMENT_NOT_FOUND',
            detail: 'The document was not found.',
          }),
        ],
        { type: 'application/problem+json' },
      ),
      { status: 404, statusText: 'Not Found' },
    );
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('This resume is not available for download.');
    http.verify();

    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      imports: [ApplicationDetailPage],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              paramMap: convertToParamMap({ id: 'abc' }),
              params: {},
              queryParamMap: convertToParamMap({}),
            },
          },
        },
      ],
    });
    const badFixture = TestBed.createComponent(ApplicationDetailPage);
    const badHttp = TestBed.inject(HttpTestingController);
    badFixture.detectChanges();
    expect(badFixture.nativeElement.textContent).toContain('Application not found.');
    badHttp.verify();
  });
});
