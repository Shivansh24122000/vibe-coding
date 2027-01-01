import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { CandidateProfilePage } from './candidate-profile';

const PROFILE = {
  fullName: 'Existing Candidate',
  phone: '+91 1234567890',
  location: 'Bengaluru',
  currentDesignation: 'Developer',
  experienceMonths: 24,
  expectedSalary: null,
  currency: null,
  noticeDays: 30,
  portfolioUrl: null,
  linkedInUrl: null,
  education: [],
  experience: [],
  skills: [{ skillId: 4, name: 'C#' }],
};
const ETAG = '"AAAAAAAAAAA="';

const READY_DOC = {
  documentId: 10,
  versionNo: 1,
  originalName: 'resume.pdf',
  contentType: 'application/pdf',
  byteSize: 2048,
  sha256: 'ab'.repeat(32),
  scanStatus: 'Ready',
  uploadedAtUtc: '2027-01-01T10:00:00Z',
};
const QUARANTINED_DOC = { ...READY_DOC, documentId: 11, versionNo: 2, scanStatus: 'Quarantined' };
const REJECTED_DOC = { ...READY_DOC, documentId: 12, versionNo: 3, scanStatus: 'Rejected' };
const SKILL_PAGE = { items: [{ id: 4, name: 'C#' }, { id: 5, name: 'SQL' }], page: 1, totalPages: 1 };

function setup(documents: readonly unknown[] = []) {
  TestBed.configureTestingModule({
    imports: [CandidateProfilePage],
    providers: [provideHttpClient(), provideHttpClientTesting()],
  });
  const fixture = TestBed.createComponent(CandidateProfilePage);
  const http = TestBed.inject(HttpTestingController);
  fixture.detectChanges();

  const profile = http.expectOne('/api/v1/candidates/me');
  expect(profile.request.method).toBe('GET');
  profile.flush(PROFILE, { headers: { ETag: ETAG } });

  const skills = http.expectOne((request) => request.url === '/api/v1/masters/skills');
  skills.flush(SKILL_PAGE);

  const docs = http.expectOne('/api/v1/candidates/me/documents');
  docs.flush(documents);

  fixture.detectChanges();
  return { fixture, http, page: fixture.componentInstance as any };
}

describe('CandidateProfilePage', () => {
  it('renders resume versions and exposes download only for ready versions', async () => {
    const { fixture, http, page } = setup([READY_DOC, QUARANTINED_DOC, REJECTED_DOC]);
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.textContent).toContain('Version 1');
    expect(element.textContent).toContain('resume.pdf');
    expect(element.textContent).toContain('Ready');
    expect(element.textContent).toContain('Scan pending');
    expect(element.textContent).toContain('Rejected by scan');
    const downloadButtons = Array.from(element.querySelectorAll('button')).filter(
      (button) => button.textContent?.includes('Download'),
    );
    expect(downloadButtons).toHaveLength(1);
    expect(downloadButtons[0].textContent).toContain('Download version 1');

    const createObjectUrl = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:resume');
    const revokeObjectUrl = vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => {});
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {});
    page.download(READY_DOC);
    fixture.detectChanges();
    const download = http.expectOne('/api/v1/documents/10/download');
    expect(download.request.method).toBe('GET');
    expect(download.request.responseType).toBe('blob');
    download.flush(new Blob(['%PDF-1.7'], { type: 'application/pdf' }));
    expect(createObjectUrl).toHaveBeenCalledOnce();
    expect(click).toHaveBeenCalledOnce();
    expect(revokeObjectUrl).toHaveBeenCalledWith('blob:resume');
    expect(page.documentsError()).toBe('');
    createObjectUrl.mockRestore();
    revokeObjectUrl.mockRestore();
    click.mockRestore();

    http.verify();
  });

  it('uploads a PDF as multipart, reloads versions and reports scan state', async () => {
    const { fixture, http, page } = setup([]);
    const element = fixture.nativeElement as HTMLElement;
    expect(element.textContent).toContain('No resumes uploaded yet.');

    const file = new File(['%PDF-1.7'], 'resume.pdf', { type: 'application/pdf' });
    page.onFileSelected({ target: { files: [file] } } as unknown as Event);
    fixture.detectChanges();
    page.upload({ value: 'resume.pdf' } as HTMLInputElement);
    fixture.detectChanges();

    const upload = http.expectOne('/api/v1/candidates/me/documents');
    expect(upload.request.method).toBe('POST');
    expect(upload.request.body instanceof FormData).toBe(true);
    const sent = (upload.request.body as FormData).get('file');
    expect(sent instanceof File).toBe(true);
    expect((sent as File).name).toBe('resume.pdf');
    upload.flush({ ...READY_DOC, versionNo: 2, documentId: 20 }, { status: 201, statusText: 'Created' });

    const reload = http.expectOne('/api/v1/candidates/me/documents');
    expect(reload.request.method).toBe('GET');
    reload.flush([{ ...READY_DOC, versionNo: 2, documentId: 20 }, READY_DOC]);
    fixture.detectChanges();
    await fixture.whenStable();

    expect(page.uploadMessage()).toBe('Resume version 2 uploaded and ready.');
    expect(element.textContent).toContain('Resume version 2 uploaded and ready.');
    expect(element.textContent).toContain('Version 2');

    const resume = new File(['%PDF-1.7'], 'resume-v2.pdf', { type: 'application/pdf' });
    page.onFileSelected({ target: { files: [resume] } } as unknown as Event);
    page.upload({ value: 'resume-v2.pdf' } as HTMLInputElement);
    const quarantined = http.expectOne('/api/v1/candidates/me/documents');
    quarantined.flush({ ...QUARANTINED_DOC, versionNo: 3, documentId: 21 }, { status: 201, statusText: 'Created' });
    http.expectOne('/api/v1/candidates/me/documents').flush([
      { ...QUARANTINED_DOC, versionNo: 3, documentId: 21 },
      { ...READY_DOC, versionNo: 2, documentId: 20 },
      READY_DOC,
    ]);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(page.uploadMessage()).toBe('Resume version 3 uploaded and is awaiting a security scan.');

    http.verify();
  });

  it('shows clear validation and download errors from Problem Details', async () => {
    const { fixture, http, page } = setup([READY_DOC]);
    const element = fixture.nativeElement as HTMLElement;
    const file = new File(['not a pdf'], 'resume.pdf', { type: 'application/pdf' });
    page.onFileSelected({ target: { files: [file] } } as unknown as Event);

    page.upload({ value: 'resume.pdf' } as HTMLInputElement);
    http.expectOne('/api/v1/candidates/me/documents').flush(
      {
        type: 'https://httpstatuses.io/413',
        title: 'Payload too large',
        status: 413,
        code: 'CANDIDATE_DOCUMENT_TOO_LARGE',
        traceId: 'trace-1',
      },
      { status: 413, statusText: 'Payload Too Large' },
    );
    fixture.detectChanges();
    expect(element.textContent).toContain('The resume must be 5 MB or smaller.');

    page.upload({ value: 'resume.pdf' } as HTMLInputElement);
    http.expectOne('/api/v1/candidates/me/documents').flush(
      {
        type: 'https://httpstatuses.io/415',
        title: 'Unsupported media type',
        status: 415,
        detail: 'The uploaded file does not have a valid PDF signature.',
        code: 'CANDIDATE_DOCUMENT_UNSUPPORTED',
        traceId: 'trace-2',
      },
      { status: 415, statusText: 'Unsupported Media Type' },
    );
    fixture.detectChanges();
    expect(element.textContent).toContain('The uploaded file does not have a valid PDF signature.');

    page.download(READY_DOC);
    http.expectOne('/api/v1/documents/10/download').flush(
      new Blob(
        [JSON.stringify({
          type: 'https://httpstatuses.io/404',
          title: 'Not found',
          status: 404,
          code: 'DOCUMENT_NOT_READY',
          traceId: 'trace-3',
        })],
        { type: 'application/problem+json' },
      ),
      { status: 404, statusText: 'Not Found' },
    );
    fixture.detectChanges();
    expect(element.textContent).toContain('This resume is not available for download.');

    http.verify();
  });

  it('saves the profile with If-Match and reloads after a stale ETag', async () => {
    const { fixture, http, page } = setup([]);
    const element = fixture.nativeElement as HTMLElement;
    const current = page.profile();
    current.fullName = 'Updated Candidate';
    page.save(current);

    const update = http.expectOne('/api/v1/candidates/me');
    expect(update.request.method).toBe('PUT');
    expect(update.request.headers.get('If-Match')).toBe(ETAG);
    expect(update.request.body.fullName).toBe('Updated Candidate');
    update.flush(
      { ...PROFILE, fullName: 'Updated Candidate' },
      { headers: { ETag: '"AQEBAQEBAQE="' } },
    );
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.textContent).toContain('Profile saved.');

    page.profile().fullName = 'Stale edit';
    page.save(page.profile());
    const stale = http.expectOne('/api/v1/candidates/me');
    stale.flush(
      {
        type: 'https://httpstatuses.io/412',
        title: 'Precondition failed',
        status: 412,
        code: 'PRECONDITION_FAILED',
        traceId: 'trace-4',
      },
      { status: 412, statusText: 'Precondition Failed' },
    );
    fixture.detectChanges();
    expect(element.textContent).toContain('This profile changed. Reload the saved profile before editing again.');
    expect(page.etag).toBe('');

    http.verify();
  });
});
