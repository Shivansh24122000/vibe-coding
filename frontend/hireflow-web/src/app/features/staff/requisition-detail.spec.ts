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
import { RequisitionDetailPage } from './requisition-detail';

const FIRST_ETAG = '"AAAAAAAAAAA="';
const SECOND_ETAG = '"AQEBAQEBAQE="';

const DRAFT_DETAIL = {
  requisitionId: 42,
  requestNo: 'REQ-2026-0001',
  status: 'Draft',
  departmentId: 10,
  departmentName: 'Engineering',
  designationId: 2,
  designationName: 'Senior Engineer',
  employmentTypeId: 3,
  employmentTypeName: 'Full Time',
  requestedByEmployeeId: 7,
  requestedByName: 'Mona Manager',
  requestVersion: 1,
  vacancyCount: 3,
  minExperienceMonths: 24,
  maxExperienceMonths: 48,
  salaryMin: 600000,
  salaryMax: 1000000,
  currency: 'INR',
  priority: 'High',
  reason: 'Team expansion',
  expectedJoiningDate: '2027-06-01',
  approvedAtUtc: null,
  submittedAtUtc: null,
  createdAtUtc: '2026-12-29T10:00:00Z',
  updatedAtUtc: null,
  skills: [
    { skillId: 4, name: 'C#', required: true },
    { skillId: 5, name: 'SQL', required: true },
  ],
  actions: { canEdit: true, canSubmit: true, canReview: false, canCancel: true },
};

const SUBMITTED_DETAIL = {
  ...DRAFT_DETAIL,
  status: 'Submitted',
  submittedAtUtc: '2026-12-29T10:05:00Z',
  actions: { canEdit: false, canSubmit: false, canReview: true, canCancel: false },
};

const SUBMITTED_HISTORY = {
  items: [
    {
      approvalId: 1,
      requestVersion: 1,
      decision: 'Submitted',
      reason: null,
      actorUserId: '33333333-3333-4333-8333-333333333333',
      actorName: 'Mona Manager',
      actedAtUtc: '2026-12-29T10:05:00Z',
    },
  ],
};

function setup() {
  TestBed.configureTestingModule({
    imports: [RequisitionDetailPage],
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideRouter([]),
      {
        provide: ActivatedRoute,
        useValue: {
          parent: null,
          snapshot: {
            paramMap: convertToParamMap({ id: '42' }),
            params: {},
            queryParamMap: convertToParamMap({}),
          },
        },
      },
    ],
  });
  const fixture = TestBed.createComponent(RequisitionDetailPage);
  const http = TestBed.inject(HttpTestingController);
  return { fixture, http, page: fixture.componentInstance as any };
}

async function loadInitial(
  http: HttpTestingController,
  fixture: { detectChanges: () => void; whenStable: () => Promise<unknown> },
  detail: object,
  history: object,
): Promise<void> {
  const detailRequest = http.expectOne('/api/v1/requisitions/42');
  expect(detailRequest.request.method).toBe('GET');
  detailRequest.flush(detail, { headers: { ETag: FIRST_ETAG } });
  const historyRequest = http.expectOne('/api/v1/requisitions/42/history');
  expect(historyRequest.request.method).toBe('GET');
  historyRequest.flush(history);
  fixture.detectChanges();
  await fixture.whenStable();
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

describe('RequisitionDetailPage', () => {
  it('shows manager draft actions and submits with confirmation, ETag and refreshed history', async () => {
    const { fixture, http, page } = setup();
    await loadInitial(http, fixture, DRAFT_DETAIL, { items: [] });
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('h1')?.textContent).toContain('REQ-2026-0001');
    expect(element.querySelector('.status')?.textContent).toContain('Draft');
    expect(element.textContent).toContain('Senior Engineer');
    expect(element.textContent).toContain('Engineering');
    expect(element.textContent).toContain('600,000');
    expect(element.textContent).toContain('INR');
    expect(element.textContent).toContain('C#');
    expect(element.textContent).toContain('No workflow history yet.');
    expect(element.querySelector('a[href="/staff/requisitions/42/edit"]')).not.toBeNull();
    expect(element.querySelector('.actions')?.textContent).toContain('Submit for approval');
    expect(element.querySelector('.actions')?.textContent).toContain('Cancel requisition');
    expect(element.querySelector('.actions')?.textContent).not.toContain('Approve');
    expect(element.querySelector('.actions')?.textContent).not.toContain('Return');
    expect(element.querySelector('.actions')?.textContent).not.toContain('Reject');

    findButton(element, 'Submit for approval').click();
    fixture.detectChanges();
    await fixture.whenStable();
    const panel = dialog(element);
    expect(panel.textContent).toContain('Once submitted');
    expect(panel.textContent).toContain('cannot be edited unless HR returns it');

    findButton(panel, 'Submit for approval').click();
    fixture.detectChanges();
    const submit = http.expectOne('/api/v1/requisitions/42/submit');
    expect(submit.request.method).toBe('POST');
    expect(submit.request.headers.get('If-Match')).toBe(FIRST_ETAG);
    submit.flush(
      {
        ...DRAFT_DETAIL,
        status: 'Submitted',
        submittedAtUtc: '2026-12-29T10:05:00Z',
        actions: { canEdit: false, canSubmit: false, canReview: false, canCancel: false },
      },
      { headers: { ETag: SECOND_ETAG } },
    );
    const historyRequest = http.expectOne('/api/v1/requisitions/42/history');
    historyRequest.flush(SUBMITTED_HISTORY);
    fixture.detectChanges();
    await fixture.whenStable();

    expect(element.querySelector('.status')?.textContent).toContain('Submitted');
    expect(element.querySelector('[role="status"]')?.textContent).toContain('Requisition submitted for review.');
    expect(element.querySelector('[role="dialog"]')).toBeNull();
    expect(element.querySelector('a[href="/staff/requisitions/42/edit"]')).toBeNull();
    expect(element.querySelector('.actions')?.textContent?.trim()).toBe('');
    expect(element.querySelector('tbody tr')?.textContent).toContain('Submitted');
    expect(element.querySelector('tbody tr')?.textContent).toContain('Mona Manager');
    expect(page.detail().status).toBe('Submitted');
    http.verify();
  });

  it('approves with an optional comment, then allows HR to cancel with a required reason', async () => {
    const { fixture, http } = setup();
    await loadInitial(http, fixture, SUBMITTED_DETAIL, SUBMITTED_HISTORY);
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('.actions')?.textContent).toContain('Approve');
    expect(element.querySelector('.actions')?.textContent).toContain('Return');
    expect(element.querySelector('.actions')?.textContent).toContain('Reject');
    expect(element.querySelector('.actions')?.textContent).not.toContain('Edit requisition');
    expect(element.querySelector('.actions')?.textContent).not.toContain('Cancel requisition');

    findButton(element, 'Approve').click();
    fixture.detectChanges();
    await fixture.whenStable();
    let panel = dialog(element);
    expect(panel.textContent).toContain('Approved requisitions are immutable');
    expect(panel.textContent).toContain('Approval comment (optional)');
    findButton(panel, 'Approve requisition').click();
    fixture.detectChanges();
    const approve = http.expectOne('/api/v1/requisitions/42/approve');
    expect(approve.request.method).toBe('POST');
    expect(approve.request.headers.get('If-Match')).toBe(FIRST_ETAG);
    expect(approve.request.body).toEqual({ comment: null });
    approve.flush(
      {
        ...SUBMITTED_DETAIL,
        status: 'Approved',
        approvedAtUtc: '2026-12-29T10:15:00Z',
        actions: { canEdit: false, canSubmit: false, canReview: false, canCancel: true },
      },
      { headers: { ETag: SECOND_ETAG } },
    );
    http.expectOne('/api/v1/requisitions/42/history').flush({
      items: [
        ...SUBMITTED_HISTORY.items,
        {
          approvalId: 2,
          requestVersion: 1,
          decision: 'Approved',
          reason: null,
          actorUserId: '44444444-4444-4444-8444-444444444444',
          actorName: 'Hana HR',
          actedAtUtc: '2026-12-29T10:15:00Z',
        },
      ],
    });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.querySelector('.status')?.textContent).toContain('Approved');
    expect(element.textContent).toContain('Requisition approved.');
    expect(element.querySelector('.actions')?.textContent).toContain('Cancel requisition');
    expect(element.querySelector('.actions')?.textContent).not.toContain('Edit requisition');
    expect(element.querySelector('tbody tr:nth-child(2)')?.textContent).toContain('Approved');

    findButton(element, 'Cancel requisition').click();
    fixture.detectChanges();
    await fixture.whenStable();
    panel = dialog(element);
    findButton(panel, 'Cancel requisition').click();
    fixture.detectChanges();
    expect(panel.textContent).toContain('Enter a reason for cancelling.');
    expect(http.match((request) => request.url.endsWith('/cancel')).length).toBe(0);

    pageDialogReason(fixture, 'Headcount withdrawn');
    findButton(panel, 'Cancel requisition').click();
    fixture.detectChanges();
    const cancel = http.expectOne('/api/v1/requisitions/42/cancel');
    expect(cancel.request.method).toBe('POST');
    expect(cancel.request.headers.get('If-Match')).toBe(SECOND_ETAG);
    expect(cancel.request.body).toEqual({ reason: 'Headcount withdrawn' });
    cancel.flush(
      {
        ...SUBMITTED_DETAIL,
        status: 'Cancelled',
        approvedAtUtc: '2026-12-29T10:15:00Z',
        actions: { canEdit: false, canSubmit: false, canReview: false, canCancel: false },
      },
      { headers: { ETag: '"AQEBAQEBAQE="' } },
    );
    http.expectOne('/api/v1/requisitions/42/history').flush(SUBMITTED_HISTORY);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.querySelector('.status')?.textContent).toContain('Cancelled');
    expect(element.textContent).toContain('Requisition cancelled.');
    expect(element.querySelector('.actions')?.textContent?.trim()).toBe('');
    http.verify();
  });

  it('requires a return reason and sends return with If-Match', async () => {
    const { fixture, http } = setup();
    await loadInitial(http, fixture, SUBMITTED_DETAIL, SUBMITTED_HISTORY);
    const element = fixture.nativeElement as HTMLElement;

    findButton(element, 'Return').click();
    fixture.detectChanges();
    await fixture.whenStable();
    const panel = dialog(element);
    findButton(panel, 'Return requisition').click();
    fixture.detectChanges();
    expect(panel.textContent).toContain('Enter a reason for returning.');
    expect(http.match((request) => request.url.endsWith('/return')).length).toBe(0);

    pageDialogReason(fixture, '  Clarify salary band  ');
    findButton(panel, 'Return requisition').click();
    fixture.detectChanges();
    const returned = http.expectOne('/api/v1/requisitions/42/return');
    expect(returned.request.method).toBe('POST');
    expect(returned.request.headers.get('If-Match')).toBe(FIRST_ETAG);
    expect(returned.request.body).toEqual({ reason: 'Clarify salary band' });
    returned.flush(
      {
        ...SUBMITTED_DETAIL,
        status: 'Returned',
        actions: { canEdit: false, canSubmit: false, canReview: false, canCancel: false },
      },
      { headers: { ETag: SECOND_ETAG } },
    );
    http.expectOne('/api/v1/requisitions/42/history').flush({
      items: [
        ...SUBMITTED_HISTORY.items,
        {
          approvalId: 2,
          requestVersion: 1,
          decision: 'Returned',
          reason: 'Clarify salary band',
          actorUserId: '44444444-4444-4444-8444-444444444444',
          actorName: 'Hana HR',
          actedAtUtc: '2026-12-29T10:12:00Z',
        },
      ],
    });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.querySelector('.status')?.textContent).toContain('Returned');
    expect(element.textContent).toContain('Requisition returned to the manager.');
    expect(element.querySelector('tbody tr:nth-child(2)')?.textContent).toContain('Clarify salary band');
    expect(element.querySelector('tbody tr:nth-child(2)')?.textContent).toContain('Hana HR');
    http.verify();
  });

  it('validates reject reasons and reloads after a stale ETag conflict', async () => {
    const { fixture, http } = setup();
    await loadInitial(http, fixture, SUBMITTED_DETAIL, SUBMITTED_HISTORY);
    const element = fixture.nativeElement as HTMLElement;

    findButton(element, 'Reject').click();
    fixture.detectChanges();
    await fixture.whenStable();
    const panel = dialog(element);
    findButton(panel, 'Reject requisition').click();
    fixture.detectChanges();
    expect(panel.textContent).toContain('Enter a reason for rejecting.');
    expect(http.match((request) => request.url.endsWith('/reject')).length).toBe(0);

    pageDialogReason(fixture, 'No budget');
    findButton(panel, 'Reject requisition').click();
    fixture.detectChanges();
    const reject = http.expectOne('/api/v1/requisitions/42/reject');
    expect(reject.request.method).toBe('POST');
    expect(reject.request.headers.get('If-Match')).toBe(FIRST_ETAG);
    expect(reject.request.body).toEqual({ reason: 'No budget' });
    reject.flush(
      {
        title: 'Precondition failed',
        status: 412,
        code: 'PRECONDITION_FAILED',
        detail: 'Use the current requisition ETag.',
      },
      { status: 412, statusText: 'Precondition Failed' },
    );
    fixture.detectChanges();
    await fixture.whenStable();

    expect(element.querySelector('[role="dialog"]')).toBeNull();
    expect(element.querySelector('[role="alert"]')?.textContent).toContain(
      'This requisition changed. Reload it before trying again.',
    );

    findButton(element, 'Reload requisition').click();
    fixture.detectChanges();
    const reloadedDetail = http.expectOne('/api/v1/requisitions/42');
    reloadedDetail.flush(
      {
        ...SUBMITTED_DETAIL,
        status: 'Approved',
        approvedAtUtc: '2026-12-29T10:20:00Z',
        actions: { canEdit: false, canSubmit: false, canReview: false, canCancel: false },
      },
      { headers: { ETag: SECOND_ETAG } },
    );
    http.expectOne('/api/v1/requisitions/42/history').flush(SUBMITTED_HISTORY);
    fixture.detectChanges();
    await fixture.whenStable();

    expect(element.querySelector('.status')?.textContent).toContain('Approved');
    expect(element.querySelector('.actions')?.textContent?.trim()).toBe('');
    http.verify();
  });
});

function pageDialogReason(
  fixture: { componentInstance: unknown; detectChanges: () => void },
  value: string,
): void {
  (fixture.componentInstance as { dialogReason: string }).dialogReason = value;
  fixture.detectChanges();
}
