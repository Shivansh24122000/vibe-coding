import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { PermissionCodes } from '../../core/auth/permissions';
import { RequisitionListPage } from './requisition-list';

const ITEM = {
  requisitionId: 42,
  requestNo: 'REQ-2026-0001',
  status: 'Submitted',
  departmentId: 10,
  departmentName: 'Engineering',
  designationId: 2,
  designationName: 'Senior Engineer',
  employmentTypeId: 3,
  employmentTypeName: 'Full Time',
  requestedByEmployeeId: 7,
  requestedByName: 'Mona Manager',
  vacancyCount: 2,
  priority: 'High',
  expectedJoiningDate: '2027-06-01',
  approvedAtUtc: null,
  createdAtUtc: '2026-12-29T10:00:00Z',
  updatedAtUtc: null,
};

const PAGE = { items: [ITEM], page: 1, pageSize: 20, totalRecords: 25, totalPages: 2 };

function setup(permissions: readonly string[]) {
  TestBed.configureTestingModule({
    imports: [RequisitionListPage],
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
  const fixture = TestBed.createComponent(RequisitionListPage);
  const http = TestBed.inject(HttpTestingController);
  return { fixture, http, page: fixture.componentInstance as any };
}

describe('RequisitionListPage', () => {
  it('lists scoped requisitions with filters, sorting, search and pagination for managers', async () => {
    const { fixture, http, page } = setup([
      PermissionCodes.RequisitionRead,
      PermissionCodes.RequisitionCreate,
    ]);
    const initial = http.expectOne((request) => request.url === '/api/v1/requisitions');
    expect(initial.request.params.get('page')).toBe('1');
    expect(initial.request.params.get('pageSize')).toBe('20');
    expect(initial.request.params.get('status')).toBeNull();
    expect(initial.request.params.get('sort')).toBe('createdAtUtc');
    expect(initial.request.params.get('direction')).toBe('desc');
    initial.flush(PAGE);
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('tbody tr')?.textContent).toContain('REQ-2026-0001');
    expect(element.querySelector('tbody tr')?.textContent).toContain('Engineering');
    expect(element.querySelector('tbody tr')?.textContent).toContain('2');
    expect(element.querySelector('caption')?.textContent).toContain('25 requisitions');
    expect(element.textContent).toContain('New requisition');
    expect(element.textContent).not.toContain('Approval inbox');

    const next = Array.from(element.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Next',
    );
    next!.click();
    const pageTwo = http.expectOne((request) => request.url === '/api/v1/requisitions');
    expect(pageTwo.request.params.get('page')).toBe('2');
    pageTwo.flush({ ...PAGE, page: 2, items: [] });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.textContent).toContain('No requisitions match your filters.');

    page.changeStatus('Returned');
    const statusFilter = http.expectOne((request) => request.url === '/api/v1/requisitions');
    expect(statusFilter.request.params.get('status')).toBe('Returned');
    expect(statusFilter.request.params.get('page')).toBe('1');
    statusFilter.flush(PAGE);
    fixture.detectChanges();

    page.changeSort('requestNo:asc');
    const sorted = http.expectOne((request) => request.url === '/api/v1/requisitions');
    expect(sorted.request.params.get('sort')).toBe('requestNo');
    expect(sorted.request.params.get('direction')).toBe('asc');
    sorted.flush(PAGE);
    fixture.detectChanges();

    const searchInput = element.querySelector('input[type="search"]') as HTMLInputElement;
    searchInput.value = '  senior  ';
    searchInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    await fixture.whenStable();
    element.querySelector('form')!.dispatchEvent(new Event('submit'));
    const searched = http.expectOne((request) => request.url === '/api/v1/requisitions');
    expect(searched.request.params.get('search')).toBe('senior');
    expect(searched.request.params.get('page')).toBe('1');
    searched.flush(PAGE);
    fixture.detectChanges();
    http.verify();
  });

  it('opens the approval inbox by default for pure approvers and shows request states', async () => {
    const { fixture, http } = setup([
      PermissionCodes.RequisitionRead,
      PermissionCodes.RequisitionApprove,
    ]);
    const inboxRequest = http.expectOne((request) => request.url === '/api/v1/requisitions');
    expect(inboxRequest.request.params.get('status')).toBe('Submitted');
    inboxRequest.flush(PAGE);
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('h1')?.textContent).toContain('Requisition approval inbox');
    expect(element.textContent).not.toContain('New requisition');
    expect(element.textContent).toContain('All requisitions');
    expect(element.textContent).toContain('Approval inbox');

    const allTab = Array.from(element.querySelectorAll<HTMLButtonElement>('[role="tab"]')).find(
      (tab) => tab.textContent?.trim() === 'All requisitions',
    );
    allTab!.click();
    const all = http.expectOne((request) => request.url === '/api/v1/requisitions');
    expect(all.request.params.get('status')).toBeNull();
    all.flush({ ...PAGE, items: [] });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.textContent).toContain('No requisitions match your filters.');

    const inboxTab = Array.from(element.querySelectorAll<HTMLButtonElement>('[role="tab"]')).find(
      (tab) => tab.textContent?.trim() === 'Approval inbox',
    );
    inboxTab!.click();
    const inboxAgain = http.expectOne((request) => request.url === '/api/v1/requisitions');
    expect(inboxAgain.request.params.get('status')).toBe('Submitted');
    inboxAgain.flush({ ...PAGE, items: [], totalRecords: 0, totalPages: 0 });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.textContent).toContain('No requisitions are awaiting review.');
    http.verify();
  });
});
