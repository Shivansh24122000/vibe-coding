import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, signal, ViewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { finalize } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { PermissionCodes } from '../../core/auth/permissions';
import { StaffAccountEditor } from './staff-account-editor';

interface StaffUser {
  userId: string;
  email: string;
  isActive: boolean;
  roles: string[];
  employeeProfile: { fullName: string; employeeCode: string; departmentName: string } | null;
}

interface StaffPage {
  items: StaffUser[];
  page: number;
  totalPages: number;
  totalRecords: number;
}

@Component({
  selector: 'app-user-directory',
  imports: [StaffAccountEditor],
  template: `
    <section class="card" aria-labelledby="staff-title">
      <h1 id="staff-title">Staff directory</h1>
      @if (canManage()) {
        <button type="button" (click)="editor?.open()">Invite staff</button>
      }
      <form (submit)="search($event, searchInput.value)">
        <label for="staff-search">Search by name, email, or employee code</label>
        <div class="filters">
          <input #searchInput id="staff-search" type="search" maxlength="150" />
          <button type="submit" [disabled]="loading()">Search</button>
        </div>
      </form>

      @if (loading()) {
        <p role="status">Loading staff accounts…</p>
      } @else if (error()) {
        <p role="alert">{{ error() }}</p>
        <button type="button" (click)="load(page()?.page ?? 1)">Retry</button>
      } @else if (page(); as result) {
        @if (result.items.length === 0) {
          <p>No staff accounts match your search.</p>
        } @else {
          <div class="table-wrap">
            <table>
              <caption>{{ result.totalRecords }} staff accounts</caption>
              <thead>
                <tr><th scope="col">Name</th><th scope="col">Email</th><th scope="col">Department</th>
                  <th scope="col">Roles</th><th scope="col">Status</th>
                  @if (canManage()) { <th scope="col">Actions</th> }</tr>
              </thead>
              <tbody>
                @for (user of result.items; track user.userId) {
                  <tr>
                    <td>{{ user.employeeProfile?.fullName || user.email }}</td>
                    <td>{{ user.email }}</td>
                    <td>{{ user.employeeProfile?.departmentName || 'Unassigned' }}</td>
                    <td>{{ user.roles.join(', ') }}</td>
                    <td>{{ user.isActive ? 'Active' : 'Inactive' }}</td>
                    @if (canManage()) {
                      <td><button type="button" (click)="editor?.open(user.userId)">Manage</button></td>
                    }
                  </tr>
                }
              </tbody>
            </table>
          </div>
          @if (result.totalPages > 1) {
            <nav class="filters" aria-label="Staff pages">
              <button type="button" [disabled]="result.page <= 1" (click)="load(result.page - 1)">Previous</button>
              <span>Page {{ result.page }} of {{ result.totalPages }}</span>
              <button type="button" [disabled]="result.page >= result.totalPages" (click)="load(result.page + 1)">Next</button>
            </nav>
          }
        }
      }
      @if (canManage()) {
        <app-staff-account-editor (changed)="load(page()?.page ?? 1)" />
      }
    </section>
  `,
  styles: `
    .filters { display: flex; align-items: center; flex-wrap: wrap; gap: .65rem; margin: .5rem 0 1rem; }
    input { font: inherit; padding: .5rem; width: min(100%, 22rem); }
    .table-wrap { overflow-x: auto; }
    table { border-collapse: collapse; width: 100%; text-align: left; }
    caption { text-align: left; margin-bottom: .5rem; }
    th, td { padding: .65rem .75rem .65rem 0; border-bottom: 1px solid #d9e0e7; }
  `,
})
export class UserDirectory {
  @ViewChild(StaffAccountEditor) protected editor?: StaffAccountEditor;
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  protected canManage(): boolean { return this.auth.hasPermission(PermissionCodes.UsersManage); }
  private readonly destroyRef = inject(DestroyRef);
  private searchTerm = '';
  protected readonly page = signal<StaffPage | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal('');

  constructor() {
    this.load(1);
  }

  protected search(event: Event, value: string): void {
    event.preventDefault();
    this.searchTerm = value.trim();
    this.load(1);
  }

  protected load(page: number): void {
    if (this.loading()) return;

    this.loading.set(true);
    this.error.set('');
    this.http.get<StaffPage>('/api/v1/users', { params: { page, search: this.searchTerm } }).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.loading.set(false)),
    ).subscribe({
      next: (result) => this.page.set(result),
      error: () => this.error.set('Could not load staff accounts.'),
    });
  }
}
