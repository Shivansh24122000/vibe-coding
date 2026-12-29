import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '../../core/auth/auth.service';
import { PermissionCodes } from '../../core/auth/permissions';
import { MastersPage } from './masters-page';

const PAGE = {
  items: [{ id: 1, name: 'Engineering', code: 'ENG', isActive: true }],
  page: 1,
  totalPages: 2,
  totalRecords: 21,
};

const FIRST_ETAG = '"AAAAAAAAAAA="';
const SECOND_ETAG = '"AQEBAQEBAQE="';

function setup(permissions: readonly string[]) {
  TestBed.configureTestingModule({
    imports: [MastersPage],
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      {
        provide: AuthService,
        useValue: { hasPermission: (code: string) => permissions.includes(code) },
      },
    ],
  });
  const fixture = TestBed.createComponent(MastersPage);
  const http = TestBed.inject(HttpTestingController);
  return { fixture, http, page: fixture.componentInstance as any };
}

describe('MastersPage', () => {
  it('renders active lookup values read-only with search, type switching and pagination', async () => {
    const { fixture, http, page } = setup([PermissionCodes.MastersRead]);
    const initial = http.expectOne((request) => request.url === '/api/v1/masters/departments');
    expect(initial.request.params.get('page')).toBe('1');
    expect(initial.request.params.get('search')).toBe('');
    expect(initial.request.params.get('includeInactive')).toBe('false');
    initial.flush(PAGE);
    fixture.detectChanges();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('tbody tr')?.textContent).toContain('Engineering');
    expect(element.querySelector('caption')?.textContent).toContain('21 values');
    expect(element.textContent).not.toContain('Add value');
    expect(element.textContent).not.toContain('Edit');
    expect(element.textContent).not.toContain('Deactivate');
    expect(element.textContent).not.toContain('Include inactive');

    const next = Array.from(element.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Next',
    );
    next!.click();
    const pageTwo = http.expectOne((request) => request.url === '/api/v1/masters/departments');
    expect(pageTwo.request.params.get('page')).toBe('2');
    pageTwo.flush({ ...PAGE, page: 2, items: [] });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.textContent).toContain('No values match your filters.');

    const searchInput = element.querySelector('input[type="search"]') as HTMLInputElement;
    searchInput.value = ' eng ';
    searchInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    await fixture.whenStable();
    element.querySelector('form')!.dispatchEvent(new Event('submit'));
    const search = http.expectOne((request) => request.url === '/api/v1/masters/departments');
    expect(search.request.params.get('page')).toBe('1');
    expect(search.request.params.get('search')).toBe('eng');
    search.flush({ ...PAGE, totalPages: 1, page: 1 });
    fixture.detectChanges();
    await fixture.whenStable();

    const skillType = page.types.find((entry: any) => entry.key === 'skills');
    page.changeType(skillType);
    const skills = http.expectOne((request) => request.url === '/api/v1/masters/skills');
    expect(skills.request.params.get('includeInactive')).toBe('false');
    skills.flush({ items: [], page: 1, totalPages: 0, totalRecords: 0 });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.querySelector('caption')).toBeNull();
    http.verify();
  });

  it('creates, deactivates and re-filters master values with ETags for managers', async () => {
    const { fixture, http, page } = setup([
      PermissionCodes.MastersRead,
      PermissionCodes.MastersManage,
    ]);
    const initial = http.expectOne((request) => request.url === '/api/v1/masters/departments');
    initial.flush(PAGE);
    fixture.detectChanges();
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;
    expect(element.textContent).toContain('Add value');
    expect(element.textContent).toContain('Include inactive');

    page.changeVisibility(true);
    const inactive = http.expectOne((request) => request.url === '/api/v1/masters/departments');
    expect(inactive.request.params.get('includeInactive')).toBe('true');
    inactive.flush(PAGE);
    fixture.detectChanges();
    await fixture.whenStable();

    page.create();
    fixture.detectChanges();
    page.draft = { id: 0, name: 'Finance', code: 'FIN', isActive: true };
    fixture.detectChanges();
    page.save(true);
    const create = http.expectOne('/api/v1/masters/departments');
    expect(create.request.method).toBe('POST');
    expect(create.request.body).toEqual({ name: 'Finance', code: 'FIN' });
    create.flush(
      { id: 2, name: 'Finance', code: 'FIN', isActive: true },
      { status: 201, statusText: 'Created', headers: { ETag: FIRST_ETAG } },
    );
    const reloadAfterCreate = http.expectOne((request) => request.url === '/api/v1/masters/departments');
    expect(reloadAfterCreate.request.params.get('includeInactive')).toBe('true');
    reloadAfterCreate.flush(PAGE);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(page.message()).toBe('Value added.');

    const deactivate = Array.from(element.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Deactivate',
    );
    deactivate!.click();
    const existing = http.expectOne('/api/v1/masters/departments/1');
    expect(existing.request.method).toBe('GET');
    existing.flush(PAGE.items[0], { headers: { ETag: FIRST_ETAG } });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.textContent).toContain('Deactivate Engineering');
    expect(element.textContent).toContain('Existing references will be preserved.');

    const confirm = Array.from(element.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Deactivate' && button.getAttribute('aria-label') === null,
    );
    confirm!.click();
    const update = http.expectOne('/api/v1/masters/departments/1');
    expect(update.request.method).toBe('PUT');
    expect(update.request.headers.get('If-Match')).toBe(FIRST_ETAG);
    expect(update.request.body).toEqual({ name: 'Engineering', code: 'ENG', isActive: false });
    update.flush(
      { id: 1, name: 'Engineering', code: 'ENG', isActive: false },
      { status: 200, statusText: 'OK', headers: { ETag: SECOND_ETAG } },
    );
    const reloadAfterUpdate = http.expectOne((request) => request.url === '/api/v1/masters/departments');
    reloadAfterUpdate.flush(PAGE);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(page.message()).toBe('Value deactivated.');
    http.verify();
  });

  it('keeps the editor open and explains stale ETags', async () => {
    const { fixture, http, page } = setup([
      PermissionCodes.MastersRead,
      PermissionCodes.MastersManage,
    ]);
    http.expectOne((request) => request.url === '/api/v1/masters/departments').flush(PAGE);
    fixture.detectChanges();
    await fixture.whenStable();

    page.edit(1);
    http.expectOne('/api/v1/masters/departments/1').flush(PAGE.items[0], {
      headers: { ETag: FIRST_ETAG },
    });
    fixture.detectChanges();
    page.save(false);
    const update = http.expectOne('/api/v1/masters/departments/1');
    update.flush(
      { title: 'Precondition Failed', status: 412 },
      { status: 412, statusText: 'Precondition Failed' },
    );
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).querySelector('[role="alert"]')?.textContent).toContain(
      'This value changed',
    );
    expect(page.draft).not.toBeNull();
    http.verify();
  });
});
