import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { PermissionCodes } from '../../core/auth/permissions';
import {
  REQUISITION_STATUSES,
  RequisitionPage,
  requisitionProblem,
} from './requisition.models';

@Component({
  selector: 'app-requisition-list',
  imports: [FormsModule, RouterLink, DatePipe],
  template: `
    <section class="card" aria-labelledby="requisitions-title">
      <div class="heading">
        <h1 id="requisitions-title">{{ inbox() ? 'Requisition approval inbox' : 'Requisitions' }}</h1>
        @if (canCreate()) {
          <a class="button-link" routerLink="/staff/requisitions/new">New requisition</a>
        }
      </div>

      @if (canApprove()) {
        <div class="tabs" role="tablist" aria-label="Requisition views">
          <button type="button" role="tab" [attr.aria-selected]="!inbox()" (click)="openAll()">
            All requisitions
          </button>
          <button type="button" role="tab" [attr.aria-selected]="inbox()" (click)="openInbox()">
            Approval inbox
          </button>
        </div>
      }

      <form class="toolbar" (ngSubmit)="search()">
        <label>Search
          <input name="search" type="search" [(ngModel)]="searchInput" maxlength="150"
            placeholder="Request no, role, department or reason" />
        </label>
        @if (!inbox()) {
          <label>Status
            <select name="statusFilter" [ngModel]="statusFilter" (ngModelChange)="changeStatus($event)">
              <option value="">All statuses</option>
              @for (status of statuses; track status) {
                <option [value]="status">{{ status }}</option>
              }
            </select>
          </label>
        }
        <label>Sort
          <select name="sort" [ngModel]="sortValue" (ngModelChange)="changeSort($event)">
            <option value="createdAtUtc:desc">Newest first</option>
            <option value="createdAtUtc:asc">Oldest first</option>
            <option value="requestNo:asc">Request number</option>
            <option value="expectedJoiningDate:asc">Expected joining date</option>
            <option value="vacancyCount:desc">Vacancies</option>
          </select>
        </label>
        <button type="submit" [disabled]="loading()">Search</button>
      </form>

      @if (loading()) {
        <p role="status">Loading requisitions…</p>
      } @else if (error()) {
        <p role="alert">{{ error() }}</p>
        <button type="button" (click)="load(result()?.page ?? 1)">Retry</button>
      } @else if (result(); as page) {
        @if (!page.items.length) {
          <p>{{ inbox() ? 'No requisitions are awaiting review.' : 'No requisitions match your filters.' }}</p>
        } @else {
          <div class="table-wrap">
            <table>
              <caption>{{ page.totalRecords }} {{ page.totalRecords === 1 ? 'requisition' : 'requisitions' }}</caption>
              <thead>
                <tr>
                  <th scope="col">Request</th>
                  <th scope="col">Designation</th>
                  <th scope="col">Department</th>
                  <th scope="col">Vacancies</th>
                  <th scope="col">Priority</th>
                  <th scope="col">Status</th>
                  <th scope="col">Expected joining</th>
                  <th scope="col">Requested by</th>
                  <th scope="col">Created</th>
                </tr>
              </thead>
              <tbody>
                @for (item of page.items; track item.requisitionId) {
                  <tr>
                    <td>
                      <a [routerLink]="['/staff/requisitions', item.requisitionId]">{{ item.requestNo }}</a>
                    </td>
                    <td>{{ item.designationName }}</td>
                    <td>{{ item.departmentName }}</td>
                    <td>{{ item.vacancyCount }}</td>
                    <td>{{ item.priority }}</td>
                    <td>{{ item.status }}</td>
                    <td>{{ item.expectedJoiningDate }}</td>
                    <td>{{ item.requestedByName }}</td>
                    <td><time [attr.datetime]="item.createdAtUtc">{{ item.createdAtUtc | date: 'medium' }}</time></td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          @if (page.totalPages > 1) {
            <nav class="toolbar" aria-label="Requisition pages">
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
    .heading { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: .75rem; }
    .tabs, .toolbar { display: flex; flex-wrap: wrap; align-items: end; gap: .6rem; }
    .tabs { margin: .75rem 0 0; }
    .toolbar { margin: .8rem 0 1rem; }
    label { display: grid; gap: .25rem; }
    input, select { font: inherit; padding: .48rem; }
    .button-link { display: inline-block; padding: .5rem .8rem; border: 1px solid #1f4e79; border-radius: .25rem;
      color: #1f4e79; text-decoration: none; }
    .table-wrap { overflow-x: auto; }
    table { border-collapse: collapse; width: 100%; text-align: left; }
    caption { text-align: left; margin-bottom: .45rem; }
    th, td { padding: .6rem .7rem .6rem 0; border-bottom: 1px solid #d9e0e7; vertical-align: top; }
  `,
})
export class RequisitionListPage {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly statuses = REQUISITION_STATUSES;
  protected readonly result = signal<RequisitionPage | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly inbox = signal(false);
  protected searchInput = '';
  protected statusFilter = '';
  protected sortValue = 'createdAtUtc:desc';
  private searchTerm = '';

  constructor() {
    // Pure approvers land in their review inbox; managers and recruiters start with all requests.
    this.inbox.set(
      this.auth.hasPermission(PermissionCodes.RequisitionApprove)
        && !this.auth.hasPermission(PermissionCodes.RequisitionCreate),
    );
    this.load(1);
  }

  protected canCreate(): boolean {
    return this.auth.hasPermission(PermissionCodes.RequisitionCreate);
  }

  protected canApprove(): boolean {
    return this.auth.hasPermission(PermissionCodes.RequisitionApprove);
  }

  protected openAll(): void {
    if (!this.inbox()) return;
    this.inbox.set(false);
    this.load(1);
  }

  protected openInbox(): void {
    if (this.inbox()) return;
    this.inbox.set(true);
    this.statusFilter = '';
    this.load(1);
  }

  protected changeStatus(status: string): void {
    this.inbox.set(false);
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
    const status = this.inbox() ? 'Submitted' : this.statusFilter;
    if (status) params['status'] = status;
    if (this.searchTerm) params['search'] = this.searchTerm;

    this.http.get<RequisitionPage>('/api/v1/requisitions', { params }).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.loading.set(false)),
    ).subscribe({
      next: pageResult => this.result.set(pageResult),
      error: failure => this.error.set(requisitionProblem(failure, 'Could not load requisitions.').detail),
    });
  }
}
