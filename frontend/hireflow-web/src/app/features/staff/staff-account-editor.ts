import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { finalize, Observable } from 'rxjs';

interface ReferenceData {
  roles: string[];
  departments: { departmentId: number; name: string }[];
  designations: { designationId: number; name: string }[];
  managers: { employeeId: number; fullName: string; employeeCode: string }[];
}

interface Profile {
  employeeId?: number;
  fullName: string;
  employeeCode: string;
  departmentId: number | null;
  designationId: number | null;
  managerId: number | null;
}

interface Account {
  userId: string;
  email: string;
  roles: string[];
  isActive: boolean;
  employeeProfile: Profile | null;
}

@Component({
  selector: 'app-staff-account-editor',
  imports: [FormsModule],
  template: `
    @if (creating() || current() || loading() || error()) {
    <section aria-labelledby="account-editor-title">
      <h2 id="account-editor-title">{{ current()?.email ?? 'Invite staff' }}</h2>
      @if (error()) { <p role="alert">{{ error() }}</p> }
      @if (message()) { <p role="status">{{ message() }}</p> }
      @if (loading()) { <p role="status">Loading account…</p> }
      @if (!loading() && reference(); as options) {
        @if (current() || creating()) {
          <form #form="ngForm" (ngSubmit)="save()">
            <fieldset [disabled]="saving()">
              @if (creating()) {
                <label>Email <input name="email" type="email" email required maxlength="254" [(ngModel)]="email" /></label>
              }
              <label>Full name <input name="name" required maxlength="150" [(ngModel)]="profile.fullName" /></label>
              <label>Employee code <input name="code" required maxlength="40" [(ngModel)]="profile.employeeCode" /></label>
              <label>Department
                <select name="department" required [(ngModel)]="profile.departmentId">
                  <option [ngValue]="null">Select a department</option>
                  @if (profile.departmentId && current()?.employeeProfile; as existing) {
                    @if (!containsDepartment(options, existing.departmentId)) {
                      <option [ngValue]="existing.departmentId">Current department (inactive)</option>
                    }
                  }
                  @for (item of options.departments; track item.departmentId) {
                    <option [ngValue]="item.departmentId">{{ item.name }}</option>
                  }
                </select>
              </label>
              <label>Designation
                <select name="designation" required [(ngModel)]="profile.designationId">
                  <option [ngValue]="null">Select a designation</option>
                  @if (current()?.employeeProfile; as existing) {
                    @if (!containsDesignation(options, existing.designationId)) {
                      <option [ngValue]="existing.designationId">Current designation (inactive)</option>
                    }
                  }
                  @for (item of options.designations; track item.designationId) {
                    <option [ngValue]="item.designationId">{{ item.name }}</option>
                  }
                </select>
              </label>
              <label>Reporting manager
                <select name="manager" [(ngModel)]="profile.managerId">
                  <option [ngValue]="null">No manager</option>
                  @if (current()?.employeeProfile; as existing) {
                    @if (existing.managerId && !containsManager(options, existing.managerId)) {
                      <option [ngValue]="existing.managerId">Current manager</option>
                    }
                  }
                  @for (item of options.managers; track item.employeeId) {
                    @if (item.employeeId !== profile.employeeId) {
                      <option [ngValue]="item.employeeId">{{ item.fullName }} ({{ item.employeeCode }})</option>
                    }
                  }
                </select>
              </label>
              <fieldset class="roles">
                <legend>Roles</legend>
                @for (role of options.roles; track role) {
                  <label><input type="checkbox" [checked]="roles.includes(role)"
                    (change)="toggleRole(role, $event)" /> {{ role }}</label>
                }
              </fieldset>
              <button type="submit" [disabled]="form.invalid || !roles.length || saving() || (!!current() && !etag)">
                {{ creating() ? 'Send invitation' : 'Save changes' }}
              </button>
            </fieldset>
          </form>
          @if (current(); as account) {
            <div class="actions">
              <button type="button" [disabled]="saving() || !etag" (click)="changeStatus(!account.isActive)">
                {{ account.isActive ? 'Deactivate' : 'Activate' }}
              </button>
              <button type="button" [disabled]="saving()" (click)="revoke()">Revoke sessions</button>
              <button type="button" [disabled]="saving()" (click)="open(account.userId)">Reload account</button>
            </div>
          }
        }
      }
    </section>
    }
  `,
  styles: `
    section { border-top: 1px solid #d9e0e7; margin-top: 1rem; padding-top: 1rem; }
    form > fieldset { border: 0; padding: 0; display: grid; gap: .75rem; }
    label { display: grid; gap: .25rem; }
    select, input { font: inherit; max-width: 28rem; padding: .4rem; }
    .roles, .actions { display: flex; gap: .75rem; flex-wrap: wrap; }
    .roles label { display: flex; align-items: center; }
    .actions { margin-top: 1rem; }
  `,
})
export class StaffAccountEditor {
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  readonly changed = output<void>();
  protected readonly current = signal<Account | null>(null);
  protected readonly reference = signal<ReferenceData | null>(null);
  protected readonly creating = signal(false);
  protected readonly loading = signal(false);
  protected readonly saving = signal(false);
  protected readonly error = signal('');
  protected readonly message = signal('');
  protected profile: Profile = this.emptyProfile();
  protected email = '';
  protected roles: string[] = [];
  protected etag = '';

  open(userId?: string): void {
    if (this.loading() || this.saving()) return;
    this.error.set('');
    this.message.set('');
    this.current.set(null);
    this.creating.set(!userId);
    this.profile = this.emptyProfile();
    this.email = '';
    this.roles = [];
    this.etag = '';
    this.loading.set(true);
    this.http.get<ReferenceData>('/api/v1/users/reference-data').pipe(
      takeUntilDestroyed(this.destroyRef),
    ).subscribe({
      next: data => {
        this.reference.set(data);
        if (userId) {
          this.fetchAccount(userId);
        } else {
          this.loading.set(false);
        }
      },
      error: failure => { this.report(failure); this.loading.set(false); },
    });
  }

  protected save(): void {
    const account = this.current();
    const body = { employeeProfile: this.profile, roles: this.roles };
    const options = { observe: 'response' as const, headers: { 'If-Match': this.etag } };
    this.mutate(
      account
        ? this.http.put<Account>(`/api/v1/users/${account.userId}`, body, options)
        : this.http.post<Account>('/api/v1/users', { ...body, email: this.email }, { observe: 'response' }),
      response => {
        this.setAccount(response.body!, response.headers.get('ETag') ?? '');
        this.creating.set(false);
      },
      account ? 'Staff account updated.' : 'Staff invitation sent.',
    );
  }

  protected changeStatus(isActive: boolean): void {
    const account = this.current();
    if (!account) return;
    this.mutate(this.http.patch<Account>(`/api/v1/users/${account.userId}/status`, { isActive }, {
      observe: 'response', headers: { 'If-Match': this.etag },
    }), response => this.setAccount(response.body!, response.headers.get('ETag') ?? ''),
    isActive ? 'Account activated.' : 'Account deactivated.');
  }

  protected revoke(): void {
    const account = this.current();
    if (!account) return;
    this.mutate(this.http.post<void>(`/api/v1/users/${account.userId}/revoke-sessions`, {}),
      () => { this.etag = ''; }, 'Sign-in sessions revoked. Reload the account before making more changes.');
  }

  protected toggleRole(role: string, event: Event): void {
    this.roles = (event.target as HTMLInputElement).checked
      ? [...this.roles, role] : this.roles.filter(item => item !== role);
  }

  protected containsDepartment(options: ReferenceData, id: number | null): boolean {
    return options.departments.some(item => item.departmentId === id);
  }

  protected containsDesignation(options: ReferenceData, id: number | null): boolean {
    return options.designations.some(item => item.designationId === id);
  }

  protected containsManager(options: ReferenceData, id: number): boolean {
    return options.managers.some(item => item.employeeId === id);
  }

  private fetchAccount(userId: string): void {
    this.http.get<Account>(`/api/v1/users/${userId}`, { observe: 'response' }).pipe(
      takeUntilDestroyed(this.destroyRef), finalize(() => this.loading.set(false)),
    ).subscribe({
      next: response => this.setAccount(response.body!, response.headers.get('ETag') ?? ''),
      error: failure => this.report(failure),
    });
  }

  private setAccount(account: Account, etag: string): void {
    this.current.set(account);
    this.profile = { ...(account.employeeProfile ?? this.emptyProfile()) };
    this.roles = [...account.roles];
    this.etag = etag;
  }

  private mutate<T>(request: Observable<T>, after: (value: T) => void, message: string): void {
    if (this.saving()) return;
    this.saving.set(true);
    this.error.set('');
    this.message.set('');
    request.pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.saving.set(false))).subscribe({
      next: value => { after(value); this.message.set(message); this.changed.emit(); },
      error: failure => this.report(failure),
    });
  }

  private report(failure: HttpErrorResponse): void {
    const errors = Object.values(failure.error?.errors ?? {}).flat().join(' ');
    this.error.set(errors || failure.error?.detail || 'The staff account request failed.');
  }

  private emptyProfile(): Profile {
    return { fullName: '', employeeCode: '', departmentId: null, designationId: null, managerId: null };
  }
}
