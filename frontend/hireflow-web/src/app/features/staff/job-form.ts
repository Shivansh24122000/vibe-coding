import { HttpClient, HttpResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable, finalize, forkJoin, of } from 'rxjs';
import {
  MasterOption,
  MasterPage,
  RequisitionPage,
} from './requisition.models';
import {
  JobContentPayload,
  JobDetail,
  JobRecruiterOption,
  jobProblem,
  slugifyTitle,
} from './job.models';

interface JobFormOption {
  id: number;
  label: string;
}

interface LookupData {
  locations: MasterOption[];
  workModes: MasterOption[];
  skills: MasterOption[];
  requisitions: JobFormOption[];
  recruiters: JobFormOption[];
}

interface FormState {
  requisitionId: number | null;
  title: string;
  slug: string;
  description: string;
  locationId: number | null;
  workModeId: number | null;
  allocatedVacancies: number;
  deadlineLocal: string;
}

const EMPTY_LOOKUPS: LookupData = {
  locations: [],
  workModes: [],
  skills: [],
  requisitions: [],
  recruiters: [],
};

function emptyForm(): FormState {
  return {
    requisitionId: null,
    title: '',
    slug: '',
    description: '',
    locationId: null,
    workModeId: null,
    allocatedVacancies: 1,
    deadlineLocal: '',
  };
}

/** Converts an ISO UTC timestamp into the local datetime-local input value. */
function toLocalInput(value: string): string {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '';
  const pad = (part: number) => String(part).padStart(2, '0');
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

@Component({
  selector: 'app-job-form',
  imports: [FormsModule, RouterLink],
  template: `
    <section class="card" aria-labelledby="job-form-title">
      <a routerLink="/staff/jobs">Back to jobs</a>
      <h1 id="job-form-title">{{ editId ? 'Edit job' : 'New job' }}</h1>

      @if (loading()) {
        <p role="status">Loading job form…</p>
      } @else {
        @if (error()) {
          <p role="alert">{{ error() }}</p>
          <button type="button" (click)="loadData()">Reload</button>
        }
        <form (ngSubmit)="submit()" novalidate>
          <div class="grid">
            <div class="field wide">
              <label for="job-requisition">Approved requisition</label>
              <select id="job-requisition" name="requisitionId" [(ngModel)]="form.requisitionId" required
                [disabled]="requisitionLocked || saving()"
                [attr.aria-invalid]="fieldError('requisitionId') ? 'true' : null"
                aria-describedby="job-requisition-error">
                <option [ngValue]="null" disabled>Select approved requisition</option>
                @for (requisition of lookups().requisitions; track requisition.id) {
                  <option [ngValue]="requisition.id">{{ requisition.label }}</option>
                }
              </select>
              @if (fieldError('requisitionId'); as message) {
                <p id="job-requisition-error" class="field-error">{{ message }}</p>
              }
              @if (!lookups().requisitions.length && !editId) {
                <p class="muted">No approved requisitions are available to post against.</p>
              }
            </div>

            <div class="field">
              <label for="job-title">Title</label>
              <input id="job-title" name="title" type="text" maxlength="200" [(ngModel)]="form.title" required
                [disabled]="saving()" [attr.aria-invalid]="fieldError('title') ? 'true' : null"
                aria-describedby="job-title-error" />
              @if (fieldError('title'); as message) {
                <p id="job-title-error" class="field-error">{{ message }}</p>
              }
            </div>

            <div class="field">
              <label for="job-slug">URL slug</label>
              <div class="inline">
                <input id="job-slug" name="slug" type="text" maxlength="160" autocomplete="off"
                  placeholder="senior-software-engineer" [(ngModel)]="form.slug" required
                  [disabled]="saving()" [attr.aria-invalid]="fieldError('slug') ? 'true' : null"
                  aria-describedby="job-slug-error" />
                <button type="button" class="secondary" [disabled]="saving() || !form.title.trim()"
                  (click)="generateSlug()">From title</button>
              </div>
              @if (fieldError('slug'); as message) {
                <p id="job-slug-error" class="field-error">{{ message }}</p>
              }
            </div>

            <div class="field">
              <label for="job-location">Location</label>
              <select id="job-location" name="locationId" [(ngModel)]="form.locationId" required
                [disabled]="saving()" [attr.aria-invalid]="fieldError('locationId') ? 'true' : null"
                aria-describedby="job-location-error">
                <option [ngValue]="null" disabled>Select location</option>
                @for (location of lookups().locations; track location.id) {
                  <option [ngValue]="location.id">{{ location.name }}</option>
                }
              </select>
              @if (fieldError('locationId'); as message) {
                <p id="job-location-error" class="field-error">{{ message }}</p>
              }
            </div>

            <div class="field">
              <label for="job-work-mode">Work mode</label>
              <select id="job-work-mode" name="workModeId" [(ngModel)]="form.workModeId" required
                [disabled]="saving()" [attr.aria-invalid]="fieldError('workModeId') ? 'true' : null"
                aria-describedby="job-work-mode-error">
                <option [ngValue]="null" disabled>Select work mode</option>
                @for (workMode of lookups().workModes; track workMode.id) {
                  <option [ngValue]="workMode.id">{{ workMode.name }}</option>
                }
              </select>
              @if (fieldError('workModeId'); as message) {
                <p id="job-work-mode-error" class="field-error">{{ message }}</p>
              }
            </div>

            <div class="field">
              <label for="job-vacancies">Allocated vacancies</label>
              <input id="job-vacancies" name="allocatedVacancies" type="number" min="1" step="1"
                [(ngModel)]="form.allocatedVacancies" required [disabled]="saving()"
                [attr.aria-invalid]="fieldError('allocatedVacancies') ? 'true' : null"
                aria-describedby="job-vacancies-error" />
              @if (fieldError('allocatedVacancies'); as message) {
                <p id="job-vacancies-error" class="field-error">{{ message }}</p>
              }
            </div>

            <div class="field">
              <label for="job-deadline">Application deadline</label>
              <input id="job-deadline" name="deadlineLocal" type="datetime-local"
                [(ngModel)]="form.deadlineLocal" required [disabled]="saving()"
                [attr.aria-invalid]="fieldError('deadlineUtc') ? 'true' : null"
                aria-describedby="job-deadline-error" />
              @if (fieldError('deadlineUtc'); as message) {
                <p id="job-deadline-error" class="field-error">{{ message }}</p>
              }
            </div>
          </div>

          <div class="field">
            <label for="job-description">Description</label>
            <textarea id="job-description" name="description" rows="6" maxlength="4000"
              [(ngModel)]="form.description" required [disabled]="saving()"
              [attr.aria-invalid]="fieldError('description') ? 'true' : null"
              aria-describedby="job-description-error"></textarea>
            @if (fieldError('description'); as message) {
              <p id="job-description-error" class="field-error">{{ message }}</p>
            }
          </div>

          <fieldset class="choice-set" [attr.aria-describedby]="fieldError('skillIds') ? 'job-skills-error' : null">
            <legend>Required skills</legend>
            @if (!lookups().skills.length) {
              <p>No active skills are available.</p>
            } @else {
              <div class="choice-grid">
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
              <p id="job-skills-error" class="field-error">{{ message }}</p>
            }
          </fieldset>

          <fieldset class="choice-set"
            [attr.aria-describedby]="fieldError('recruiterIds') ? 'job-recruiters-error' : null">
            <legend>Assigned recruiters</legend>
            @if (!lookups().recruiters.length) {
              <p>No active recruiters are available.</p>
            } @else {
              <div class="choice-grid">
                @for (recruiter of lookups().recruiters; track recruiter.id) {
                  <label class="check">
                    <input type="checkbox" [checked]="selectedRecruiterIds.has(recruiter.id)"
                      [disabled]="saving()" (change)="toggleRecruiter(recruiter.id, $event)" />
                    {{ recruiter.label }}
                  </label>
                }
              </div>
            }
            @if (fieldError('recruiterIds'); as message) {
              <p id="job-recruiters-error" class="field-error">{{ message }}</p>
            }
          </fieldset>

          <div class="actions">
            <button type="submit" [disabled]="saving() || loading()">
              {{ editId ? 'Save changes' : 'Create job' }}
            </button>
            <a routerLink="/staff/jobs">Cancel</a>
          </div>
        </form>
      }
    </section>
  `,
  styles: `
    .card { max-width: 72rem; }
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(15rem, 1fr)); gap: .8rem; margin: 1rem 0; }
    .field { display: grid; gap: .25rem; margin-bottom: .7rem; }
    label { font-weight: 600; }
    input, select, textarea { font: inherit; padding: .48rem; width: 100%; box-sizing: border-box; }
    .inline { display: flex; flex-wrap: wrap; gap: .5rem; align-items: center; }
    .inline input { flex: 1 1 12rem; }
    .inline button { margin-top: 0; white-space: nowrap; }
    button.secondary { background: #e2e8f0; color: #102a43; }
    .field-error { color: #a40000; margin: .2rem 0 0; }
    .choice-set { border: 1px solid #d9e0e7; border-radius: .25rem; padding: .7rem; margin: 1rem 0; }
    .choice-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(12rem, 1fr)); gap: .4rem; }
    .check { display: flex; align-items: center; gap: .4rem; font-weight: 400; }
    .check input { width: auto; }
    .actions { display: flex; flex-wrap: wrap; align-items: center; gap: .75rem; margin-top: 1rem; }
  `,
})
export class JobFormPage {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly lookups = signal<LookupData>(EMPTY_LOOKUPS);
  protected readonly loading = signal(true);
  protected readonly saving = signal(false);
  protected readonly error = signal('');
  protected readonly fieldErrors = signal<Readonly<Record<string, readonly string[]>>>({});
  protected readonly editId: number | null = this.readEditId();
  protected requisitionLocked = false;
  protected etag = '';
  protected form: FormState = emptyForm();
  protected selectedSkillIds = new Set<number>();
  protected selectedRecruiterIds = new Set<number>();

  constructor() {
    this.loadData();
  }

  protected loadData(): void {
    this.loading.set(true);
    this.error.set('');
    this.fieldErrors.set({});
    const masterParams = { page: 1, pageSize: 100, search: '', includeInactive: false };
    const requisitionParams = {
      page: 1,
      pageSize: 100,
      search: '',
      status: 'Approved',
      sort: 'requestNo',
      direction: 'asc',
    };
    const lookups$ = forkJoin({
      locations: this.http.get<MasterPage>('/api/v1/masters/locations', { params: masterParams }),
      workModes: this.http.get<MasterPage>('/api/v1/masters/work-modes', { params: masterParams }),
      skills: this.http.get<MasterPage>('/api/v1/masters/skills', { params: masterParams }),
      requisitions: this.http.get<RequisitionPage>('/api/v1/requisitions', { params: requisitionParams }),
      recruiters: this.http.get<JobRecruiterOption[]>('/api/v1/jobs/recruiter-options'),
    });
    const detail$: Observable<HttpResponse<JobDetail> | null> = this.editId
      ? this.http.get<JobDetail>(`/api/v1/jobs/${this.editId}`, { observe: 'response' })
      : of(null);

    forkJoin({ lookups: lookups$, detail: detail$ }).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.loading.set(false)),
    ).subscribe({
      next: ({ lookups, detail }) => {
        const requisitions: JobFormOption[] = lookups.requisitions.items.map((requisition) => ({
          id: requisition.requisitionId,
          label: `${requisition.requestNo} · ${requisition.designationName} · ${requisition.departmentName}`,
        }));
        const recruiters: JobFormOption[] = lookups.recruiters.map((recruiter) => ({
          id: recruiter.employeeId,
          label: recruiter.fullName,
        }));
        this.lookups.set({
          locations: lookups.locations.items,
          workModes: lookups.workModes.items,
          skills: lookups.skills.items,
          requisitions,
          recruiters,
        });
        if (this.editId) {
          const job = detail?.body;
          if (!job) {
            this.error.set('Job not found.');
            return;
          }
          this.etag = detail?.headers.get('ETag') ?? '';
          this.form = {
            requisitionId: job.requisitionId,
            title: job.title,
            slug: job.slug,
            description: job.description,
            locationId: job.locationId,
            workModeId: job.workModeId,
            allocatedVacancies: job.allocatedVacancies,
            deadlineLocal: toLocalInput(job.deadlineUtc),
          };
          this.selectedSkillIds = new Set(job.skills.map((skill) => skill.skillId));
          this.selectedRecruiterIds = new Set(job.recruiters.map((recruiter) => recruiter.employeeId));
          this.requisitionLocked = true;
          if (!requisitions.some((option) => option.id === job.requisitionId)) {
            this.lookups.update((current) => ({
              ...current,
              requisitions: [
                {
                  id: job.requisitionId,
                  label: `${job.requestNo} · ${job.designationName} · ${job.departmentName}`,
                },
                ...current.requisitions,
              ],
            }));
          }
          const missingRecruiters = job.recruiters.filter(
            (recruiter) => !recruiters.some((option) => option.id === recruiter.employeeId),
          );
          if (missingRecruiters.length) {
            this.lookups.update((current) => ({
              ...current,
              recruiters: [
                ...current.recruiters,
                ...missingRecruiters.map((recruiter) => ({
                  id: recruiter.employeeId,
                  label: recruiter.fullName,
                })),
              ],
            }));
          }
        }
      },
      error: failure => this.error.set(jobProblem(failure, 'Could not load the job form.').detail),
    });
  }

  protected fieldError(field: string): string {
    return this.fieldErrors()[field]?.[0] ?? '';
  }

  protected generateSlug(): void {
    this.form.slug = slugifyTitle(this.form.title);
  }

  protected toggleSkill(id: number, event: Event): void {
    if ((event.target as HTMLInputElement).checked) {
      this.selectedSkillIds.add(id);
    } else {
      this.selectedSkillIds.delete(id);
    }
  }

  protected toggleRecruiter(id: number, event: Event): void {
    if ((event.target as HTMLInputElement).checked) {
      this.selectedRecruiterIds.add(id);
    } else {
      this.selectedRecruiterIds.delete(id);
    }
  }

  protected submit(): void {
    if (this.saving() || this.loading()) return;
    this.error.set('');
    this.fieldErrors.set({});
    const parsedDeadline = this.form.deadlineLocal ? new Date(this.form.deadlineLocal) : null;
    const deadlineUtc = parsedDeadline && !Number.isNaN(parsedDeadline.getTime())
      ? parsedDeadline.toISOString()
      : '';
    const payload: JobContentPayload = {
      requisitionId: Number(this.form.requisitionId ?? 0),
      title: (this.form.title ?? '').trim(),
      slug: (this.form.slug ?? '').trim().toLowerCase(),
      description: (this.form.description ?? '').trim(),
      locationId: Number(this.form.locationId ?? 0),
      workModeId: Number(this.form.workModeId ?? 0),
      allocatedVacancies: Number(this.form.allocatedVacancies),
      deadlineUtc,
      skillIds: Array.from(this.selectedSkillIds).sort((left, right) => left - right),
      recruiterIds: Array.from(this.selectedRecruiterIds).sort((left, right) => left - right),
    };
    if (!payload.requisitionId) {
      this.error.set('Select an approved requisition.');
      return;
    }
    if (!payload.title || !payload.slug || !payload.description) {
      this.error.set('Enter a title, URL slug and description.');
      return;
    }
    if (!payload.locationId || !payload.workModeId) {
      this.error.set('Select a location and work mode.');
      return;
    }
    if (!Number.isFinite(payload.allocatedVacancies) || payload.allocatedVacancies < 1) {
      this.error.set('Allocated vacancies must be at least 1.');
      return;
    }
    if (!payload.deadlineUtc) {
      this.error.set('Enter an application deadline.');
      return;
    }
    if (!payload.skillIds.length || !payload.recruiterIds.length) {
      this.error.set('Select at least one skill and one recruiter.');
      return;
    }

    this.saving.set(true);
    const request = this.editId
      ? this.http.put<JobDetail>(`/api/v1/jobs/${this.editId}`, payload, {
          observe: 'response',
          headers: { 'If-Match': this.etag },
        })
      : this.http.post<JobDetail>('/api/v1/jobs', payload, { observe: 'response' });

    request.pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.saving.set(false)),
    ).subscribe({
      next: response => {
        const id = response.body?.jobId ?? this.editId;
        if (id) {
          void this.router.navigate(['/staff/jobs', id]);
        }
      },
      error: failure => {
        const problem = jobProblem(failure, 'The job could not be saved.');
        this.fieldErrors.set(problem.errors);
        this.error.set(problem.status === 412
          ? 'This job changed. Reload it before saving.'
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
