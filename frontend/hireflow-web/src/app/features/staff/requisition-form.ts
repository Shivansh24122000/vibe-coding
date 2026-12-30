import { HttpClient, HttpResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable, finalize, forkJoin, of } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import {
  MasterOption,
  MasterPage,
  REQUISITION_PRIORITIES,
  RequisitionContentPayload,
  RequisitionDetail,
  requisitionProblem,
} from './requisition.models';

interface LookupData {
  departments: MasterOption[];
  designations: MasterOption[];
  employmentTypes: MasterOption[];
  skills: MasterOption[];
}

interface FormState {
  departmentId: number | null;
  designationId: number | null;
  employmentTypeId: number | null;
  vacancyCount: number;
  minExperienceMonths: number;
  maxExperienceMonths: number;
  salaryMin: number;
  salaryMax: number;
  currency: string;
  priority: string;
  reason: string;
  expectedJoiningDate: string;
}

const EMPTY_LOOKUPS: LookupData = {
  departments: [],
  designations: [],
  employmentTypes: [],
  skills: [],
};

function emptyForm(): FormState {
  return {
    departmentId: null,
    designationId: null,
    employmentTypeId: null,
    vacancyCount: 1,
    minExperienceMonths: 0,
    maxExperienceMonths: 0,
    salaryMin: 0,
    salaryMax: 0,
    currency: '',
    priority: 'Medium',
    reason: '',
    expectedJoiningDate: '',
  };
}

@Component({
  selector: 'app-requisition-form',
  imports: [FormsModule, RouterLink],
  template: `
    <section class="card" aria-labelledby="requisition-form-title">
      <a routerLink="/staff/requisitions">Back to requisitions</a>
      <h1 id="requisition-form-title">{{ editId ? 'Edit requisition' : 'New requisition' }}</h1>

      @if (loading()) {
        <p role="status">Loading requisition form…</p>
      } @else {
        @if (error()) {
          <p role="alert">{{ error() }}</p>
          <button type="button" (click)="loadData()">Reload</button>
        }
        <form #requisitionForm="ngForm" (ngSubmit)="submit()">
          <div class="grid">
            <div class="field">
              <label for="req-department">Department</label>
              <select id="req-department" name="departmentId" [(ngModel)]="form.departmentId" required
                [disabled]="departmentLocked || saving()" [attr.aria-invalid]="fieldError('departmentId') ? 'true' : null"
                aria-describedby="req-department-error">
                <option [ngValue]="null" disabled>Select department</option>
                @for (department of lookups().departments; track department.id) {
                  <option [ngValue]="department.id">{{ department.name }}</option>
                }
              </select>
              @if (fieldError('departmentId'); as message) {
                <p id="req-department-error" class="field-error">{{ message }}</p>
              }
            </div>

            <div class="field">
              <label for="req-designation">Designation</label>
              <select id="req-designation" name="designationId" [(ngModel)]="form.designationId" required
                [disabled]="saving()" [attr.aria-invalid]="fieldError('designationId') ? 'true' : null"
                aria-describedby="req-designation-error">
                <option [ngValue]="null" disabled>Select designation</option>
                @for (designation of lookups().designations; track designation.id) {
                  <option [ngValue]="designation.id">{{ designation.name }}</option>
                }
              </select>
              @if (fieldError('designationId'); as message) {
                <p id="req-designation-error" class="field-error">{{ message }}</p>
              }
            </div>

            <div class="field">
              <label for="req-employment-type">Employment type</label>
              <select id="req-employment-type" name="employmentTypeId" [(ngModel)]="form.employmentTypeId" required
                [disabled]="saving()" [attr.aria-invalid]="fieldError('employmentTypeId') ? 'true' : null"
                aria-describedby="req-employment-type-error">
                <option [ngValue]="null" disabled>Select employment type</option>
                @for (type of lookups().employmentTypes; track type.id) {
                  <option [ngValue]="type.id">{{ type.name }}</option>
                }
              </select>
              @if (fieldError('employmentTypeId'); as message) {
                <p id="req-employment-type-error" class="field-error">{{ message }}</p>
              }
            </div>

            <div class="field">
              <label for="req-vacancies">Vacancy count</label>
              <input id="req-vacancies" name="vacancyCount" type="number" min="1" step="1"
                [(ngModel)]="form.vacancyCount" required [disabled]="saving()"
                [attr.aria-invalid]="fieldError('vacancyCount') ? 'true' : null" aria-describedby="req-vacancies-error" />
              @if (fieldError('vacancyCount'); as message) {
                <p id="req-vacancies-error" class="field-error">{{ message }}</p>
              }
            </div>

            <div class="field">
              <label for="req-min-experience">Minimum experience (months)</label>
              <input id="req-min-experience" name="minExperienceMonths" type="number" min="0" step="1"
                [(ngModel)]="form.minExperienceMonths" required [disabled]="saving()"
                [attr.aria-invalid]="fieldError('minExperienceMonths') ? 'true' : null"
                aria-describedby="req-min-experience-error" />
              @if (fieldError('minExperienceMonths'); as message) {
                <p id="req-min-experience-error" class="field-error">{{ message }}</p>
              }
            </div>

            <div class="field">
              <label for="req-max-experience">Maximum experience (months)</label>
              <input id="req-max-experience" name="maxExperienceMonths" type="number" min="0" step="1"
                [(ngModel)]="form.maxExperienceMonths" required [disabled]="saving()"
                [attr.aria-invalid]="fieldError('maxExperienceMonths') ? 'true' : null"
                aria-describedby="req-max-experience-error" />
              @if (fieldError('maxExperienceMonths'); as message) {
                <p id="req-max-experience-error" class="field-error">{{ message }}</p>
              }
            </div>

            <div class="field">
              <label for="req-salary-min">Minimum salary</label>
              <input id="req-salary-min" name="salaryMin" type="number" min="0" step="0.01"
                [(ngModel)]="form.salaryMin" required [disabled]="saving()"
                [attr.aria-invalid]="fieldError('salaryMin') ? 'true' : null" aria-describedby="req-salary-min-error" />
              @if (fieldError('salaryMin'); as message) {
                <p id="req-salary-min-error" class="field-error">{{ message }}</p>
              }
            </div>

            <div class="field">
              <label for="req-salary-max">Maximum salary</label>
              <input id="req-salary-max" name="salaryMax" type="number" min="0" step="0.01"
                [(ngModel)]="form.salaryMax" required [disabled]="saving()"
                [attr.aria-invalid]="fieldError('salaryMax') ? 'true' : null" aria-describedby="req-salary-max-error" />
              @if (fieldError('salaryMax'); as message) {
                <p id="req-salary-max-error" class="field-error">{{ message }}</p>
              }
            </div>

            <div class="field">
              <label for="req-currency">Currency (ISO 4217)</label>
              <input id="req-currency" name="currency" type="text" maxlength="3" autocomplete="off"
                placeholder="INR" [(ngModel)]="form.currency" required [disabled]="saving()"
                [attr.aria-invalid]="fieldError('currency') ? 'true' : null" aria-describedby="req-currency-error" />
              @if (fieldError('currency'); as message) {
                <p id="req-currency-error" class="field-error">{{ message }}</p>
              }
            </div>

            <div class="field">
              <label for="req-priority">Priority</label>
              <select id="req-priority" name="priority" [(ngModel)]="form.priority" required [disabled]="saving()"
                [attr.aria-invalid]="fieldError('priority') ? 'true' : null" aria-describedby="req-priority-error">
                @for (priority of priorities; track priority) {
                  <option [ngValue]="priority">{{ priority }}</option>
                }
              </select>
              @if (fieldError('priority'); as message) {
                <p id="req-priority-error" class="field-error">{{ message }}</p>
              }
            </div>

            <div class="field">
              <label for="req-joining-date">Expected joining date</label>
              <input id="req-joining-date" name="expectedJoiningDate" type="date"
                [(ngModel)]="form.expectedJoiningDate" required [disabled]="saving()"
                [attr.aria-invalid]="fieldError('expectedJoiningDate') ? 'true' : null"
                aria-describedby="req-joining-date-error" />
              @if (fieldError('expectedJoiningDate'); as message) {
                <p id="req-joining-date-error" class="field-error">{{ message }}</p>
              }
            </div>
          </div>

          <div class="field">
            <label for="req-reason">Justification</label>
            <textarea id="req-reason" name="reason" rows="4" maxlength="1000" [(ngModel)]="form.reason" required
              [disabled]="saving()" [attr.aria-invalid]="fieldError('reason') ? 'true' : null"
              aria-describedby="req-reason-error"></textarea>
            @if (fieldError('reason'); as message) {
              <p id="req-reason-error" class="field-error">{{ message }}</p>
            }
          </div>

          <fieldset class="skills" [attr.aria-describedby]="fieldError('skillIds') ? 'req-skills-error' : null">
            <legend>Required skills</legend>
            @if (!lookups().skills.length) {
              <p>No active skills are available.</p>
            } @else {
              <div class="skill-grid">
                @for (skill of lookups().skills; track skill.id) {
                  <label class="check">
                    <input type="checkbox" [checked]="selectedSkillIds.has(skill.id)"
                      [disabled]="saving()" (change)="toggleSkill(skill.id, $event)" />
                    {{ skill.name }}
                  </label>
                }
              </div>
            }
            @if (fieldError('skillIds'); as message) {
              <p id="req-skills-error" class="field-error">{{ message }}</p>
            }
          </fieldset>

          <div class="actions">
            <button type="submit" [disabled]="saving() || loading()">
              {{ editId ? 'Save changes' : 'Create requisition' }}
            </button>
            <a routerLink="/staff/requisitions">Cancel</a>
          </div>
        </form>
      }
    </section>
  `,
  styles: `
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(15rem, 1fr)); gap: .8rem; margin: 1rem 0; }
    .field { display: grid; gap: .25rem; margin-bottom: .7rem; }
    label { font-weight: 600; }
    input, select, textarea { font: inherit; padding: .48rem; width: 100%; box-sizing: border-box; }
    .field-error { color: #a40000; margin: .2rem 0 0; }
    .skills { border: 1px solid #d9e0e7; border-radius: .25rem; padding: .7rem; margin: 1rem 0; }
    .skill-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(12rem, 1fr)); gap: .4rem; }
    .check { display: flex; align-items: center; gap: .4rem; font-weight: 400; }
    .check input { width: auto; }
    .actions { display: flex; flex-wrap: wrap; align-items: center; gap: .75rem; margin-top: 1rem; }
  `,
})
export class RequisitionFormPage {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly priorities = REQUISITION_PRIORITIES;
  protected readonly lookups = signal<LookupData>(EMPTY_LOOKUPS);
  protected readonly loading = signal(true);
  protected readonly saving = signal(false);
  protected readonly error = signal('');
  protected readonly fieldErrors = signal<Readonly<Record<string, readonly string[]>>>({});
  protected readonly editId: number | null = this.readEditId();
  protected departmentLocked = false;
  protected etag = '';
  protected form: FormState = emptyForm();
  protected selectedSkillIds = new Set<number>();

  constructor() {
    this.loadData();
  }

  protected loadData(): void {
    this.loading.set(true);
    this.error.set('');
    this.fieldErrors.set({});
    const params = { page: 1, pageSize: 100, search: '', includeInactive: false };
    const lookups$ = forkJoin({
      departments: this.http.get<MasterPage>('/api/v1/masters/departments', { params }),
      designations: this.http.get<MasterPage>('/api/v1/masters/designations', { params }),
      employmentTypes: this.http.get<MasterPage>('/api/v1/masters/employment-types', { params }),
      skills: this.http.get<MasterPage>('/api/v1/masters/skills', { params }),
    });
    const detail$: Observable<HttpResponse<RequisitionDetail> | null> = this.editId
      ? this.http.get<RequisitionDetail>(`/api/v1/requisitions/${this.editId}`, { observe: 'response' })
      : of(null);

    forkJoin({ lookups: lookups$, detail: detail$ }).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.loading.set(false)),
    ).subscribe({
      next: ({ lookups, detail }) => {
        this.lookups.set({
          departments: lookups.departments.items,
          designations: lookups.designations.items,
          employmentTypes: lookups.employmentTypes.items,
          skills: lookups.skills.items,
        });
        if (this.editId) {
          const requisition = detail?.body;
          if (!requisition) {
            this.error.set('Requisition not found.');
            return;
          }
          this.etag = detail?.headers.get('ETag') ?? '';
          this.form = {
            departmentId: requisition.departmentId,
            designationId: requisition.designationId,
            employmentTypeId: requisition.employmentTypeId,
            vacancyCount: requisition.vacancyCount,
            minExperienceMonths: requisition.minExperienceMonths,
            maxExperienceMonths: requisition.maxExperienceMonths,
            salaryMin: requisition.salaryMin,
            salaryMax: requisition.salaryMax,
            currency: requisition.currency,
            priority: requisition.priority,
            reason: requisition.reason,
            expectedJoiningDate: requisition.expectedJoiningDate,
          };
          this.selectedSkillIds = new Set(requisition.skills.map(skill => skill.skillId));
          this.departmentLocked = true;
        } else {
          const scopeDepartment = this.auth.me()?.scope.departmentId ?? null;
          this.departmentLocked = scopeDepartment !== null;
          if (scopeDepartment !== null) {
            this.form.departmentId = scopeDepartment;
          }
        }
      },
      error: failure => this.error.set(
        requisitionProblem(failure, 'Could not load the requisition form.').detail,
      ),
    });
  }

  protected fieldError(field: string): string {
    return this.fieldErrors()[field]?.[0] ?? '';
  }

  protected toggleSkill(id: number, event: Event): void {
    if ((event.target as HTMLInputElement).checked) {
      this.selectedSkillIds.add(id);
    } else {
      this.selectedSkillIds.delete(id);
    }
  }

  protected submit(): void {
    if (this.saving() || this.loading()) return;
    this.error.set('');
    this.fieldErrors.set({});
    const payload: RequisitionContentPayload = {
      departmentId: Number(this.form.departmentId ?? 0),
      designationId: Number(this.form.designationId ?? 0),
      employmentTypeId: Number(this.form.employmentTypeId ?? 0),
      vacancyCount: Number(this.form.vacancyCount),
      minExperienceMonths: Number(this.form.minExperienceMonths),
      maxExperienceMonths: Number(this.form.maxExperienceMonths),
      salaryMin: Number(this.form.salaryMin),
      salaryMax: Number(this.form.salaryMax),
      currency: (this.form.currency ?? '').trim().toUpperCase(),
      priority: this.form.priority,
      reason: (this.form.reason ?? '').trim(),
      expectedJoiningDate: this.form.expectedJoiningDate,
      skillIds: Array.from(this.selectedSkillIds).sort((left, right) => left - right),
    };
    if (!payload.departmentId || !payload.designationId || !payload.employmentTypeId) {
      this.error.set('Select a department, designation and employment type.');
      return;
    }
    if (!payload.expectedJoiningDate || !payload.reason || payload.skillIds.length === 0) {
      this.error.set('Enter a joining date and justification, and select at least one skill.');
      return;
    }

    this.saving.set(true);
    const request = this.editId
      ? this.http.put<RequisitionDetail>(`/api/v1/requisitions/${this.editId}`, payload, {
          observe: 'response',
          headers: { 'If-Match': this.etag },
        })
      : this.http.post<RequisitionDetail>('/api/v1/requisitions', payload, { observe: 'response' });

    request.pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.saving.set(false)),
    ).subscribe({
      next: response => {
        const id = response.body?.requisitionId ?? this.editId;
        if (id) {
          void this.router.navigate(['/staff/requisitions', id]);
        }
      },
      error: failure => {
        const problem = requisitionProblem(failure, 'The requisition could not be saved.');
        this.fieldErrors.set(problem.errors);
        this.error.set(problem.status === 412
          ? 'This requisition changed. Reload it before saving.'
          : problem.detail);
      },
    });
  }

  private readEditId(): number | null {
    const raw = this.route.snapshot.paramMap.get('id');
    if (!raw || !/^\d+$/.test(raw)) return null;
    const id = Number(raw);
    return id > 0 ? id : null;
  }
}
