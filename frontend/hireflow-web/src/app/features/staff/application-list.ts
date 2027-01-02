import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import {
  APPLICATION_STATUSES,
  StaffApplicationPage,
  applicationProblem,
} from '../applications/application.models';

/**
 * Internal application pipeline list (FR-08). Scope is applied server-side before count and
 * pagination: recruiters see assigned jobs, managers see their department, HR Head sees all.
 */
@Component({
  selector: 'app-application-list',
  imports: [FormsModule, RouterLink, DatePipe],
  template: `
    <section class="card" aria-labelledby="applications-title">
      <div class="heading">
        <div>
          <h1 id="applications-title">Applications</h1>
          <p class="muted">Applications you are scoped to review, screen and progress.</p>
        </div>
        @if (jobId) {
          <a class="button-link" routerLink="/staff/jobs">Back to jobs</a>
        }
      </div>

      <form class="toolbar" (ngSubmit)="search()">
        <label>Search
          <input name="search" type="search" [(ngModel)]="searchInput" maxlength="150"
            placeholder="Application no or candidate name" />
        </label>
        <label>Status
          <select name="statusFilter" [ngModel]="statusFilter" (ngModelChange)="changeStatus($event)">
            <option value="">All statuses</option>
            @for (status of statuses; track status) {
              <option [value]="status">{{ status }}</option>
            }
          </select>
        </label>
        <label>Sort
          <select name="sort" [ngModel]="sortValue" (ngModelChange)="changeSort($event)">
            <option value="appliedAtUtc:desc">Newest first</option>
            <option value="appliedAtUtc:asc">Oldest first</option>
            <option value="status:asc">Status A–Z</option>
            <option value="applicationNo:asc">Application number</option>
          </select>
        </label>
        <button type="submit" [disabled]="loading()">Search</button>
      </form>

      @if (jobId) {
        <p class="muted">Showing applications for job #{{ jobId }} only.</p>
      }

      @if (loading()) {
        <p role="status">Loading applications…</p>
      } @else if (error()) {
        <p role="alert">{{ error() }}</p>
        <button type="button" (click)="load(result()?.page ?? 1)">Retry</button>
      } @else if (result(); as page) {
        @if (!page.items.length) {
          <p>No applications match your filters.</p>
        } @else {
          <div class="table-wrap">
            <table>
              <caption>
                {{ page.totalRecords }} {{ page.totalRecords === 1 ? 'application' : 'applications' }}
              </caption>
              <thead>
                <tr>
                  <th scope="col">Application</th>
                  <th scope="col">Candidate</th>
                  <th scope="col">Job</th>
                  <th scope="col">Status</th>
                  <th scope="col">Applied</th>
                  <th scope="col">Updated</th>
                </tr>
              </thead>
              <tbody>
                @for (item of page.items; track item.applicationId) {
                  <tr>
                    <td>
                      <a [routerLink]="['/staff/applications', item.applicationId]">{{ item.applicationNo }}</a>
                    </td>
                    <td>{{ item.candidateName }}</td>
                    <td>
                      @if (item.jobNo) {
                        <a [routerLink]="['/staff/jobs', item.jobId]">{{ item.jobNo }} — {{ item.jobTitle }}</a>
                      } @else {
                        {{ item.jobTitle }}
                      }
                    </td>
                    <td><span class="status" [attr.data-status]="item.status">{{ item.status }}</span></td>
                    <td>
                      <time [attr.datetime]="item.appliedAtUtc">{{ item.appliedAtUtc | date: 'medium' }}</time>
                    </td>
                    <td>
                      @if (item.updatedAtUtc) {
                        <time [attr.datetime]="item.updatedAtUtc">{{ item.updatedAtUtc | date: 'medium' }}</time>
                      } @else {
                        <span class="muted">—</span>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          @if (page.totalPages > 1) {
            <nav class="pager" aria-label="Application pages">
              <button type="button" [disabled]="loading() || page.page <= 1" (click)="load(page.page - 1)">
                Previous
              </button>
              <span>Page {{ page.page }} of {{ page.totalPages }}</span>
              <button type="button" [disabled]="loading() || page.page >= page.totalPages"
                (click)="load(page.page + 1)">
                Next
              </button>
            </nav>
          }
        }
      }
    </section>
  `,
  styles: `
    .card { max-width: 72rem; }
    .heading { display: flex; flex-wrap: wrap; align-items: flex-start; justify-content: space-between; gap: .75rem; }
    .heading h1 { margin: 0 0 .3rem; }
    .heading p { margin: 0; }
    .toolbar { display: flex; flex-wrap: wrap; align-items: end; gap: .6rem; margin: .8rem 0 1rem; }
    label { display: grid; gap: .25rem; }
    input, select { font: inherit; padding: .48rem; }
    .pager { display: flex; flex-wrap: wrap; align-items: center; gap: .75rem; margin-top: .75rem; }
    .button-link { display: inline-block; padding: .5rem .8rem; border: 1px solid #1f4e79;
      border-radius: .25rem; color: #1f4e79; text-decoration: none; }
    .table-wrap { overflow-x: auto; }
    table { border-collapse: collapse; width: 100%; text-align: left; }
    caption { text-align: left; margin-bottom: .45rem; }
    th, td { padding: .6rem .7rem .6rem 0; border-bottom: 1px solid #d9e0e7; vertical-align: top; }
    .status { display: inline-block; padding: .2rem .55rem; border-radius: 999px; background: #e8eef5;
      font-weight: 600; }
  `,
})
export class ApplicationListPage {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly statuses = APPLICATION_STATUSES;
  protected readonly result = signal<StaffApplicationPage | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly jobId = this.readJobId();
  protected searchInput = '';
  protected statusFilter = '';
  protected sortValue = 'appliedAtUtc:desc';
  private searchTerm = '';

  constructor() {
    this.load(1);
  }

  protected changeStatus(status: string): void {
    this.statusFilter = status;
    this.load(1);
  }

  protected changeSort(value: string): void {
    this.sortValue = value;
    this.load(1);
  }

  protected search(): void {
    this.searchTerm = this.searchInput.trim();
    this.load(1);
  }

  protected load(page: number): void {
    if (this.loading()) return;
    this.loading.set(true);
    this.error.set('');
    const [sort, direction] = this.sortValue.split(':');
    const params: Record<string, string | number> = { page, pageSize: 20, sort, direction };
    if (this.statusFilter) params['status'] = this.statusFilter;
    if (this.searchTerm) params['search'] = this.searchTerm;
    if (this.jobId) params['jobId'] = this.jobId;

    this.http.get<StaffApplicationPage>('/api/v1/applications', { params }).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.loading.set(false)),
    ).subscribe({
      next: pageResult => this.result.set(pageResult),
      error: failure => this.error.set(applicationProblem(failure, 'Could not load applications.').detail),
    });
  }

  private readJobId(): number {
    const raw = this.route.snapshot.queryParamMap.get('jobId');
    if (!raw || !/^\d+$/.test(raw)) return 0;
    return Number(raw);
  }
}
