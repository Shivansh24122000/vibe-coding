import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { PermissionCodes } from '../../core/auth/permissions';
import { JOB_STATUSES, JobPage, jobProblem } from './job.models';

@Component({
  selector: 'app-job-list',
  imports: [FormsModule, RouterLink, DatePipe],
  template: `
    <section class="card" aria-labelledby="jobs-title">
      <div class="heading">
        <h1 id="jobs-title">Jobs</h1>
        @if (canManage()) {
          <a class="button-link" routerLink="/staff/jobs/new">New job</a>
        }
      </div>

      <form class="toolbar" (ngSubmit)="search()">
        <label>Search
          <input name="search" type="search" [(ngModel)]="searchInput" maxlength="150"
            placeholder="Job no, title, slug or location" />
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
            <option value="createdAtUtc:desc">Newest first</option>
            <option value="deadlineUtc:asc">Deadline soonest</option>
            <option value="title:asc">Title A–Z</option>
            <option value="jobNo:desc">Job number</option>
          </select>
        </label>
        <button type="submit" [disabled]="loading()">Search</button>
      </form>

      @if (loading()) {
        <p role="status">Loading jobs…</p>
      } @else if (error()) {
        <p role="alert">{{ error() }}</p>
        <button type="button" (click)="load(result()?.page ?? 1)">Retry</button>
      } @else if (result(); as page) {
        @if (!page.items.length) {
          <p>No jobs match your filters.</p>
        } @else {
          <div class="table-wrap">
            <table>
              <caption>{{ page.totalRecords }} {{ page.totalRecords === 1 ? 'job' : 'jobs' }}</caption>
              <thead>
                <tr>
                  <th scope="col">Job</th>
                  <th scope="col">Title</th>
                  <th scope="col">Requisition</th>
                  <th scope="col">Location</th>
                  <th scope="col">Work mode</th>
                  <th scope="col">Vacancies</th>
                  <th scope="col">Deadline</th>
                  <th scope="col">Status</th>
                  <th scope="col">Updated</th>
                </tr>
              </thead>
              <tbody>
                @for (item of page.items; track item.jobId) {
                  <tr>
                    <td><a [routerLink]="['/staff/jobs', item.jobId]">{{ item.jobNo }}</a></td>
                    <td>{{ item.title }}</td>
                    <td>{{ item.requestNo }}</td>
                    <td>{{ item.locationName }}</td>
                    <td>{{ item.workModeName }}</td>
                    <td>{{ item.allocatedVacancies }}</td>
                    <td><time [attr.datetime]="item.deadlineUtc">{{ item.deadlineUtc | date: 'medium' }}</time></td>
                    <td>{{ item.status }}</td>
                    <td>
                      <time [attr.datetime]="item.updatedAtUtc ?? item.createdAtUtc">
                        {{ (item.updatedAtUtc ?? item.createdAtUtc) | date: 'medium' }}
                      </time>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          @if (page.totalPages > 1) {
            <nav class="pager" aria-label="Job pages">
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
    .heading { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: .75rem; }
    .toolbar { display: flex; flex-wrap: wrap; align-items: end; gap: .6rem; margin: .8rem 0 1rem; }
    .pager { display: flex; flex-wrap: wrap; align-items: center; gap: .75rem; margin-top: .75rem; }
    label { display: grid; gap: .25rem; }
    input, select { font: inherit; padding: .48rem; }
    .button-link { display: inline-block; margin-top: .75rem; padding: .5rem .8rem; border: 1px solid #1f4e79;
      border-radius: .25rem; color: #1f4e79; text-decoration: none; }
    .table-wrap { overflow-x: auto; }
    table { border-collapse: collapse; width: 100%; text-align: left; }
    caption { text-align: left; margin-bottom: .45rem; }
    th, td { padding: .6rem .7rem .6rem 0; border-bottom: 1px solid #d9e0e7; vertical-align: top; }
  `,
})
export class JobListPage {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly statuses = JOB_STATUSES;
  protected readonly result = signal<JobPage | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected searchInput = '';
  protected statusFilter = '';
  protected sortValue = 'createdAtUtc:desc';
  private searchTerm = '';

  constructor() {
    this.load(1);
  }

  protected canManage(): boolean {
    return this.auth.hasPermission(PermissionCodes.JobManage);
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

    this.http.get<JobPage>('/api/v1/jobs', { params }).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.loading.set(false)),
    ).subscribe({
      next: pageResult => this.result.set(pageResult),
      error: failure => this.error.set(jobProblem(failure, 'Could not load jobs.').detail),
    });
  }
}
