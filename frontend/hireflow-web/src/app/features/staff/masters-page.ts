import { HttpClient, HttpErrorResponse, HttpResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { finalize } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { PermissionCodes } from '../../core/auth/permissions';

const masterTypes = [
  { key: 'departments', label: 'Departments', coded: true },
  { key: 'designations', label: 'Designations', coded: false },
  { key: 'locations', label: 'Locations', coded: false },
  { key: 'skills', label: 'Skills', coded: false },
  { key: 'employment-types', label: 'Employment types', coded: true },
  { key: 'work-modes', label: 'Work modes', coded: true },
  { key: 'interview-types', label: 'Interview types', coded: true },
  { key: 'rejection-reasons', label: 'Rejection reasons', coded: true },
] as const;

type MasterType = (typeof masterTypes)[number];

interface MasterValue {
  id: number;
  name: string;
  code: string | null;
  isActive: boolean;
}

interface MasterPage {
  items: MasterValue[];
  page: number;
  totalPages: number;
  totalRecords: number;
}

@Component({
  selector: 'app-masters-page',
  imports: [FormsModule],
  template: `
    <section class="card" aria-labelledby="masters-title">
      <h1 id="masters-title">Masters</h1>
      <div class="toolbar">
        <label>Master type
          <select [ngModel]="type()" (ngModelChange)="changeType($event)" [disabled]="busy()">
            @for (entry of types; track entry.key) {
              <option [ngValue]="entry">{{ entry.label }}</option>
            }
          </select>
        </label>
        <form class="search" (ngSubmit)="search()">
          <label>Search
            <input name="search" type="search" [(ngModel)]="searchInput" maxlength="150" />
          </label>
          <button type="submit" [disabled]="busy()">Search</button>
        </form>
        @if (canManage()) {
          <label class="toggle"><input type="checkbox" [ngModel]="includeInactive"
            (ngModelChange)="changeVisibility($event)" [disabled]="busy()" /> Include inactive</label>
          <button type="button" [disabled]="busy()" (click)="create()">Add value</button>
        }
      </div>

      @if (error()) { <p role="alert">{{ error() }}</p> }
      @if (message()) { <p role="status">{{ message() }}</p> }
      @if (loading()) { <p role="status">Loading {{ type().label.toLowerCase() }}…</p> }
      @else if (result(); as page) {
        @if (!page.items.length) {
          <p>No values match your filters.</p>
        } @else {
          <div class="table-wrap">
            <table>
              <caption>{{ type().label }} · {{ page.totalRecords }} {{ page.totalRecords === 1 ? 'value' : 'values' }}</caption>
              <thead>
                <tr>
                  <th scope="col">Name</th>
                  @if (type().coded) { <th scope="col">Code</th> }
                  <th scope="col">Status</th>
                  @if (canManage()) { <th scope="col">Actions</th> }
                </tr>
              </thead>
              <tbody>
                @for (item of page.items; track item.id) {
                  <tr>
                    <td>{{ item.name }}</td>
                    @if (type().coded) { <td>{{ item.code }}</td> }
                    <td>{{ item.isActive ? 'Active' : 'Inactive' }}</td>
                    @if (canManage()) {
                      <td class="row-actions">
                        <button type="button" [disabled]="busy()" (click)="edit(item.id)"
                          [attr.aria-label]="'Edit ' + item.name">Edit</button>
                        <button type="button" [disabled]="busy()" (click)="edit(item.id, true)"
                          [attr.aria-label]="(item.isActive ? 'Deactivate ' : 'Activate ') + item.name">
                          {{ item.isActive ? 'Deactivate' : 'Activate' }}
                        </button>
                      </td>
                    }
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
        @if (page.totalPages > 1) {
          <nav class="toolbar" aria-label="Master value pages">
            <button type="button" [disabled]="busy() || page.page <= 1" (click)="load(page.page - 1)">Previous</button>
            <span>Page {{ page.page }} of {{ page.totalPages }}</span>
            <button type="button" [disabled]="busy() || page.page >= page.totalPages" (click)="load(page.page + 1)">Next</button>
          </nav>
        }
      }

      @if (canManage() && draft; as value) {
        <section class="editor" aria-labelledby="master-editor-title">
          @if (statusOnly) {
            <h2 id="master-editor-title">{{ value.isActive ? 'Deactivate' : 'Activate' }} {{ value.name }}</h2>
            <p>{{ value.isActive ? 'Existing references will be preserved.' : 'This value will become available in lookups.' }}</p>
            <button type="button" [disabled]="busy()" (click)="save(!value.isActive)">
              {{ value.isActive ? 'Deactivate' : 'Activate' }}
            </button>
            <button type="button" [disabled]="busy()" (click)="closeEditor()">Cancel</button>
          } @else {
            <h2 id="master-editor-title">{{ value.id ? 'Edit value' : 'Add value' }}</h2>
            <form #editor="ngForm" class="editor-form" (ngSubmit)="save(value.isActive)">
              <label>Name <input name="name" [(ngModel)]="value.name" required maxlength="100" /></label>
              @if (type().coded) {
                <label>Code <input name="code" [(ngModel)]="value.code" required maxlength="40"
                  pattern="[A-Za-z0-9_.\-]+" /></label>
              }
              <div class="row-actions">
                <button type="submit" [disabled]="editor.invalid || busy()">Save</button>
                <button type="button" [disabled]="busy()" (click)="closeEditor()">Cancel</button>
              </div>
            </form>
          }
        </section>
      }
    </section>
  `,
  styles: `
    .toolbar, .search, .row-actions { display: flex; flex-wrap: wrap; gap: .6rem; align-items: end; }
    .toolbar { margin: .8rem 0 1rem; }
    label { display: grid; gap: .25rem; }
    .toggle { display: flex; align-items: center; gap: .35rem; align-self: center; }
    input, select { font: inherit; padding: .48rem; }
    .table-wrap { overflow-x: auto; }
    table { border-collapse: collapse; width: 100%; text-align: left; }
    caption { text-align: left; margin-bottom: .45rem; }
    th, td { padding: .6rem .7rem .6rem 0; border-bottom: 1px solid #d9e0e7; }
    .editor { margin-top: 1.2rem; padding-top: .8rem; border-top: 1px solid #d9e0e7; }
    .editor-form { display: grid; gap: .6rem; max-width: 27rem; }
    .editor > button + button { margin-left: .55rem; }
  `,
})
export class MastersPage {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly types = masterTypes;
  protected readonly type = signal<MasterType>(masterTypes[0]);
  protected readonly result = signal<MasterPage | null>(null);
  protected readonly loading = signal(false);
  protected readonly working = signal(false);
  protected readonly error = signal('');
  protected readonly message = signal('');
  protected searchInput = '';
  protected includeInactive = false;
  protected draft: MasterValue | null = null;
  protected statusOnly = false;
  private searchTerm = '';
  private etag = '';

  constructor() {
    this.load(1);
  }

  protected canManage(): boolean { return this.auth.hasPermission(PermissionCodes.MastersManage); }
  protected busy(): boolean { return this.loading() || this.working(); }

  protected changeType(type: MasterType): void {
    this.type.set(type);
    this.closeEditor();
    this.searchInput = '';
    this.searchTerm = '';
    this.message.set('');
    this.result.set(null);
    this.load(1);
  }

  protected search(): void {
    this.searchTerm = this.searchInput.trim();
    this.load(1);
  }

  protected changeVisibility(includeInactive: boolean): void {
    this.includeInactive = includeInactive;
    this.load(1);
  }

  protected load(page: number): void {
    if (this.loading()) return;
    this.loading.set(true);
    this.error.set('');
    this.http.get<MasterPage>(this.url(), {
      params: { page, search: this.searchTerm, includeInactive: this.includeInactive },
    }).pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.loading.set(false))).subscribe({
      next: data => {
        this.result.set(data);
        if (data.page > 1 && data.page > data.totalPages) {
          queueMicrotask(() => this.load(Math.max(1, data.totalPages)));
        }
      },
      error: error => this.report(error),
    });
  }

  protected create(): void {
    this.closeEditor();
    this.message.set('');
    this.draft = { id: 0, name: '', code: null, isActive: true };
  }

  protected edit(id: number, statusOnly = false): void {
    this.closeEditor();
    this.message.set('');
    this.working.set(true);
    this.http.get<MasterValue>(`${this.url()}/${id}`, { observe: 'response' }).pipe(
      takeUntilDestroyed(this.destroyRef), finalize(() => this.working.set(false)),
    ).subscribe({
      next: response => {
        this.draft = response.body;
        this.etag = response.headers.get('ETag') ?? '';
        this.statusOnly = statusOnly;
      },
      error: error => this.report(error),
    });
  }

  protected save(isActive: boolean): void {
    const item = this.draft;
    if (!item || this.busy()) return;
    this.working.set(true);
    this.error.set('');
    const body = { name: item.name.trim(), code: this.type().coded ? item.code?.trim() : null };
    const request = item.id
      ? this.http.put<MasterValue>(`${this.url()}/${item.id}`, { ...body, isActive }, {
        observe: 'response', headers: { 'If-Match': this.etag },
      })
      : this.http.post<MasterValue>(this.url(), body, { observe: 'response' });

    request.pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.working.set(false))).subscribe({
      next: (response: HttpResponse<MasterValue>) => {
        this.message.set(!item.id ? 'Value added.' : this.statusOnly
          ? (response.body?.isActive ? 'Value activated.' : 'Value deactivated.') : 'Changes saved.');
        this.closeEditor();
        this.load(this.result()?.page ?? 1);
      },
      error: error => this.report(error),
    });
  }

  protected closeEditor(): void {
    this.draft = null;
    this.etag = '';
    this.statusOnly = false;
    this.error.set('');
  }

  private url(): string { return '/api/v1/masters/' + this.type().key; }

  private report(failure: HttpErrorResponse): void {
    const errors = Object.values(failure.error?.errors ?? {}).flat().join(' ');
    this.error.set(failure.status === 412 ? 'This value changed. Close the editor and reopen it before saving.'
      : errors || failure.error?.detail || 'The master data request failed.');
  }
}
