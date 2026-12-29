import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { DatePipe } from '@angular/common';
import { finalize, forkJoin } from 'rxjs';
import { ApiProblem } from '../../core/auth/api-problem';
import { AuthService } from '../../core/auth/auth.service';
import { PermissionCodes } from '../../core/auth/permissions';

interface RoleSummary {
  id: string;
  name: string;
  permissionCount: number;
}

interface RoleDetails {
  id: string;
  name: string;
  permissionIds: number[];
  allowedPermissionIds: number[];
  requiredPermissionIds: number[];
}

interface Permission {
  id: number;
  code: string;
  description: string;
  isActive: boolean;
}

interface Change {
  id: number;
  actorUserId: string | null;
  occurredAtUtc: string;
  permissionCode: string;
  granted: boolean;
  traceId: string;
}

interface HistoryPage {
  items: Change[];
  nextBefore: number | null;
}

@Component({
  selector: 'app-roles-page',
  imports: [DatePipe],
  template: `
    <section class="card" aria-labelledby="roles-title">
      <h1 id="roles-title">Roles & permissions</h1>
      @if (error()) { <p role="alert">{{ error() }}</p> }
      @if (message()) { <p role="status">{{ message() }}</p> }

      @if (loading()) {
        <p role="status">Loading roles…</p>
      } @else if (roles().length) {
        <label class="role-selector" for="permission-role">Role
          <select id="permission-role" [value]="selectedId()" [disabled]="busy()"
            (change)="switchRole($event)">
            @for (role of roles(); track role.id) {
              <option [value]="role.id">{{ role.name }} ({{ role.permissionCount }})</option>
            }
          </select>
        </label>

        @if (loadingRole()) {
          <p role="status">Loading permissions…</p>
        } @else if (details(); as role) {
          <fieldset [disabled]="saving()">
            <legend>{{ role.name }} permissions</legend>
            <p class="muted">
              @if (role.name === 'Candidate') {
                Candidate can receive permissions for its own applications, interviews, offers, and documents.
              } @else {
                Granted permissions still require any applicable resource scope.
              }
            </p>
            <div class="permission-list">
              @for (permission of permissions(); track permission.id) {
                <label class="permission">
                  <input type="checkbox"
                    [checked]="selected().has(permission.id)"
                    [disabled]="role.requiredPermissionIds.includes(permission.id)
                      || (!role.allowedPermissionIds.includes(permission.id) && !selected().has(permission.id))"
                    (change)="toggle(permission.id, $event)" />
                  <span>
                    <strong>{{ permission.code }}</strong>
                    <span class="muted">{{ permission.description }}</span>
                    @if (role.requiredPermissionIds.includes(permission.id)) { <small>Required</small> }
                    @else if (!permission.isActive) { <small>Inactive permission</small> }
                    @else if (!role.allowedPermissionIds.includes(permission.id)) { <small>Unavailable for this role</small> }
                  </span>
                </label>
              }
            </div>
          </fieldset>
          <div class="actions">
            <button type="button" (click)="save()" [disabled]="!dirty() || saving() || !etag">Save permissions</button>
            <button type="button" (click)="reset()" [disabled]="!dirty() || saving()">Discard changes</button>
            @if (!etag) {
              <button type="button" (click)="loadRole(role.id)" [disabled]="busy()">Reload role</button>
            }
          </div>

          @if (canAudit()) {
            <section aria-labelledby="permission-history-title" class="history">
              <h2 id="permission-history-title">Permission changes</h2>
              @if (historyError()) { <p role="alert">{{ historyError() }}</p> }
              @if (historyLoading()) { <p role="status">Loading permission history…</p> }
              @if (!changes().length && !historyLoading() && !historyError()) { <p>No permission changes recorded.</p> }
              @if (changes().length) {
                <div class="table-wrap">
                  <table>
                    <thead><tr><th scope="col">Time</th><th scope="col">Permission</th>
                      <th scope="col">Change</th><th scope="col">Actor ID</th></tr></thead>
                    <tbody>
                      @for (change of changes(); track change.id) {
                        <tr [attr.title]="'Trace ID ' + change.traceId">
                          <td><time [attr.datetime]="change.occurredAtUtc">{{ change.occurredAtUtc | date:'medium' }}</time></td>
                          <td>{{ change.permissionCode }}</td>
                          <td>{{ change.granted ? 'Granted' : 'Removed' }}</td>
                          <td>{{ change.actorUserId ?? 'System' }}</td>
                        </tr>
                      }
                    </tbody>
                  </table>
                </div>
              }
              @if (nextBefore() !== null) {
                <button type="button" [disabled]="historyLoading() || saving()" (click)="loadHistory(role.id, nextBefore())">
                  Older changes
                </button>
              }
            </section>
          }
        } @else if (error()) {
          <button type="button" (click)="loadRole(selectedId())">Retry role</button>
        }
      } @else if (error()) {
        <button type="button" (click)="loadOverview()">Retry</button>
      } @else {
        <p>No roles are configured.</p>
      }
    </section>
  `,
  styles: `
    .role-selector { display: grid; gap: .3rem; width: min(20rem, 100%); margin-bottom: 1rem; }
    select { font: inherit; padding: .5rem; }
    fieldset { border: 1px solid #d9e0e7; border-radius: .5rem; padding: .85rem; }
    .permission-list { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 17rem), 1fr)); gap: .5rem .9rem; }
    .permission { display: flex; gap: .65rem; align-items: flex-start; padding: .55rem 0; }
    .permission span span, small { display: block; }
    .actions { display: flex; flex-wrap: wrap; gap: .6rem; margin-top: .75rem; }
    .history { margin-top: 1.4rem; }
    .table-wrap { overflow-x: auto; margin-bottom: .75rem; }
    table { border-collapse: collapse; width: 100%; text-align: left; }
    td, th { border-bottom: 1px solid #d9e0e7; padding: .65rem .75rem .65rem 0; }
  `,
})
export class RolesPage {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly roles = signal<RoleSummary[]>([]);
  protected readonly permissions = signal<Permission[]>([]);
  protected readonly selectedId = signal('');
  protected readonly details = signal<RoleDetails | null>(null);
  protected readonly selected = signal(new Set<number>());
  protected readonly loading = signal(false);
  protected readonly loadingRole = signal(false);
  protected readonly saving = signal(false);
  protected readonly error = signal('');
  protected readonly message = signal('');
  protected readonly changes = signal<Change[]>([]);
  protected readonly nextBefore = signal<number | null>(null);
  protected readonly historyLoading = signal(false);
  protected readonly historyError = signal('');
  protected etag = '';

  protected readonly dirty = computed(() => {
    const current = this.details()?.permissionIds ?? [];
    const selected = this.selected();
    return current.length !== selected.size || current.some(id => !selected.has(id));
  });

  constructor() { this.loadOverview(); }

  protected canAudit(): boolean { return this.auth.hasPermission(PermissionCodes.AuditRead); }
  protected busy(): boolean { return this.loadingRole() || this.saving(); }

  protected loadOverview(): void {
    this.loading.set(true);
    this.error.set('');
    forkJoin({
      roles: this.http.get<RoleSummary[]>('/api/v1/roles'),
      permissions: this.http.get<Permission[]>('/api/v1/permissions'),
    }).pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.loading.set(false))).subscribe({
      next: data => {
        this.roles.set(data.roles);
        this.permissions.set(data.permissions);
        if (data.roles.length) this.loadRole(data.roles[0].id);
      },
      error: error => this.error.set(this.describe(error)),
    });
  }

  protected switchRole(event: Event): void {
    const input = event.target as HTMLSelectElement;
    if (this.dirty() && !window.confirm('Discard unsaved permission changes?')) {
      input.value = this.selectedId();
      return;
    }
    this.loadRole(input.value);
  }

  protected loadRole(id: string): void {
    this.selectedId.set(id);
    this.details.set(null);
    this.selected.set(new Set());
    this.changes.set([]);
    this.nextBefore.set(null);
    this.historyError.set('');
    this.error.set('');
    this.message.set('');
    this.etag = '';
    this.loadingRole.set(true);
    this.http.get<RoleDetails>(`/api/v1/roles/${id}/permissions`, { observe: 'response' }).pipe(
      takeUntilDestroyed(this.destroyRef), finalize(() => this.loadingRole.set(false)),
    ).subscribe({
      next: response => {
        this.details.set(response.body);
        this.etag = response.headers.get('ETag') ?? '';
        this.reset();
        if (this.canAudit()) this.loadHistory(id, null);
      },
      error: error => this.error.set(this.describe(error)),
    });
  }

  protected toggle(id: number, event: Event): void {
    const next = new Set(this.selected());
    if ((event.target as HTMLInputElement).checked) next.add(id);
    else next.delete(id);
    this.selected.set(next);
  }

  protected reset(): void { this.selected.set(new Set(this.details()?.permissionIds ?? [])); }

  protected save(): void {
    const role = this.details();
    if (!role || !this.dirty() || this.saving() || !this.etag) return;
    this.saving.set(true);
    this.error.set('');
    this.message.set('');
    this.http.put<RoleDetails>(`/api/v1/roles/${role.id}/permissions`, {
      permissionIds: [...this.selected()],
    }, { observe: 'response', headers: { 'If-Match': this.etag } }).pipe(
      takeUntilDestroyed(this.destroyRef), finalize(() => this.saving.set(false)),
    ).subscribe({
      next: response => {
        const saved = response.body!;
        this.etag = response.headers.get('ETag') ?? '';
        this.details.set(saved);
        this.reset();
        this.roles.update(roles => roles.map(item => item.id === saved.id
          ? { ...item, permissionCount: saved.permissionIds.length } : item));
        this.message.set(`Permissions saved for ${saved.name}.`);
        if (this.auth.hasRole(saved.name)) {
          void this.auth.loadMe().then(() => {
            if (this.canAudit() && this.selectedId() === saved.id) this.loadHistory(saved.id, null);
          }).catch(() => {
            this.error.set('Permissions were saved. Sign in again to refresh your session.');
          });
        } else if (this.canAudit()) {
          this.loadHistory(saved.id, null);
        }
      },
      error: (error: ApiProblem) => {
        if (error.status === 412) {
          this.etag = '';
          this.error.set('Another administrator changed this role. Reload it before editing again.');
        } else {
          this.error.set(this.describe(error));
        }
      },
    });
  }

  protected loadHistory(id: string, before: number | null): void {
    this.historyLoading.set(true);
    this.historyError.set('');
    this.http.get<HistoryPage>(`/api/v1/roles/${id}/permission-history`,
      { params: before === null ? {} : { before } }).pipe(
      takeUntilDestroyed(this.destroyRef), finalize(() => {
        if (this.selectedId() === id) this.historyLoading.set(false);
      }),
    ).subscribe({
      next: page => {
        if (this.selectedId() !== id) return;
        this.changes.set(before === null ? page.items : [...this.changes(), ...page.items]);
        this.nextBefore.set(page.nextBefore);
      },
      error: error => {
        if (this.selectedId() === id) this.historyError.set(this.describe(error));
      },
    });
  }

  private describe(error: unknown): string {
    return error instanceof ApiProblem
      ? Object.values(error.errors ?? {}).flat().join(' ') || error.detail || error.title
      : 'The role permissions request failed.';
  }
}
