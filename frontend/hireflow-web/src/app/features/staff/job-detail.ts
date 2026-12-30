import { DatePipe } from '@angular/common';
import { HttpClient, HttpResponse } from '@angular/common/http';
import { Component, DestroyRef, ElementRef, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Observable, finalize } from 'rxjs';
import { JobDetail, jobProblem } from './job.models';

type DialogKind = 'publish' | 'hold' | 'resume' | 'close' | 'cancel';

interface DialogState {
  kind: DialogKind;
  title: string;
  description: string;
  reasonLabel: string;
  reasonRequired: boolean;
  confirmLabel: string;
}

const DIALOGS: Record<DialogKind, DialogState> = {
  publish: {
    kind: 'publish',
    title: 'Publish job?',
    description:
      'The job becomes visible on the public careers portal until its deadline. Publishing requires an approved requisition, available allocation, a future deadline and an active recruiter.',
    reasonLabel: '',
    reasonRequired: false,
    confirmLabel: 'Publish job',
  },
  hold: {
    kind: 'hold',
    title: 'Put job on hold?',
    description: 'Held jobs are removed from public listings immediately. A reason is required.',
    reasonLabel: 'Reason for holding',
    reasonRequired: true,
    confirmLabel: 'Hold job',
  },
  resume: {
    kind: 'resume',
    title: 'Resume job?',
    description:
      'The job returns to the public careers portal. Resuming requires an approved requisition, available allocation, a future deadline and an active recruiter.',
    reasonLabel: '',
    reasonRequired: false,
    confirmLabel: 'Resume job',
  },
  close: {
    kind: 'close',
    title: 'Close job?',
    description: 'Closing is terminal and removes the job from public listings. A reason is required.',
    reasonLabel: 'Reason for closing',
    reasonRequired: true,
    confirmLabel: 'Close job',
  },
  cancel: {
    kind: 'cancel',
    title: 'Cancel job?',
    description:
      'Cancelling is terminal, removes the job from public listings and releases its allocation on the requisition. A reason is required.',
    reasonLabel: 'Reason for cancelling',
    reasonRequired: true,
    confirmLabel: 'Cancel job',
  },
};

const SUCCESS_MESSAGES: Record<DialogKind, string> = {
  publish: 'Job published to the careers portal.',
  hold: 'Job put on hold and removed from public listings.',
  resume: 'Job resumed and visible on the careers portal.',
  close: 'Job closed.',
  cancel: 'Job cancelled.',
};

@Component({
  selector: 'app-job-detail',
  imports: [FormsModule, RouterLink, DatePipe],
  template: `
    <section class="card" aria-labelledby="job-title">
      @if (loading()) {
        <p role="status">Loading job…</p>
      } @else if (error() && !detail()) {
        <p role="alert">{{ error() }}</p>
        <button type="button" (click)="reload()">Reload job</button>
      } @else if (detail(); as job) {
        <a routerLink="/staff/jobs">Back to jobs</a>
        <header class="heading">
          <h1 id="job-title">{{ job.title }}</h1>
          <span class="status" [attr.data-status]="job.status">{{ job.status }}</span>
        </header>
        <p class="muted">{{ job.jobNo }} · {{ job.slug }}</p>

        @if (message()) { <p role="status">{{ message() }}</p> }
        @if (error()) {
          <p role="alert">{{ error() }}</p>
          <button type="button" [disabled]="working()" (click)="reload()">Reload job</button>
        }

        <div class="actions" aria-label="Job actions">
          @if (job.actions.canEdit) {
            <a class="button-link" [routerLink]="['/staff/jobs', job.jobId, 'edit']">Edit job</a>
          }
          @if (job.actions.canPublish) {
            <button type="button" [disabled]="working()" (click)="openDialog('publish')">Publish job</button>
          }
          @if (job.actions.canHold) {
            <button type="button" [disabled]="working()" (click)="openDialog('hold')">Put on hold</button>
          }
          @if (job.actions.canResume) {
            <button type="button" [disabled]="working()" (click)="openDialog('resume')">Resume job</button>
          }
          @if (job.actions.canClose) {
            <button type="button" [disabled]="working()" (click)="openDialog('close')">Close job</button>
          }
          @if (job.actions.canCancel) {
            <button type="button" [disabled]="working()" (click)="openDialog('cancel')">Cancel job</button>
          }
        </div>

        <dl class="details">
          <div><dt>Requisition</dt><dd>{{ job.requestNo }} ({{ job.requisitionStatus }})</dd></div>
          <div><dt>Department</dt><dd>{{ job.departmentName }}</dd></div>
          <div><dt>Designation</dt><dd>{{ job.designationName }}</dd></div>
          <div><dt>Employment type</dt><dd>{{ job.employmentTypeName }}</dd></div>
          <div><dt>Experience</dt><dd>{{ job.minExperienceMonths }}–{{ job.maxExperienceMonths }} months</dd></div>
          <div><dt>Location</dt><dd>{{ job.locationName }}</dd></div>
          <div><dt>Work mode</dt><dd>{{ job.workModeName }}</dd></div>
          <div><dt>Allocated vacancies</dt><dd>{{ job.allocatedVacancies }}</dd></div>
          <div>
            <dt>Application deadline</dt>
            <dd><time [attr.datetime]="job.deadlineUtc">{{ job.deadlineUtc | date: 'medium' }}</time></dd>
          </div>
          @if (job.publishedAtUtc) {
            <div>
              <dt>Published</dt>
              <dd><time [attr.datetime]="job.publishedAtUtc">{{ job.publishedAtUtc | date: 'medium' }}</time></dd>
            </div>
          }
          <div>
            <dt>Created</dt>
            <dd><time [attr.datetime]="job.createdAtUtc">{{ job.createdAtUtc | date: 'medium' }}</time></dd>
          </div>
          @if (job.updatedAtUtc) {
            <div>
              <dt>Updated</dt>
              <dd><time [attr.datetime]="job.updatedAtUtc">{{ job.updatedAtUtc | date: 'medium' }}</time></dd>
            </div>
          }
        </dl>

        <section aria-labelledby="job-description-title">
          <h2 id="job-description-title">Description</h2>
          <p class="description">{{ job.description }}</p>
        </section>

        <section aria-labelledby="job-skills-title">
          <h2 id="job-skills-title">Required skills</h2>
          <ul class="skills">
            @for (skill of job.skills; track skill.skillId) {
              <li>{{ skill.name }}</li>
            }
          </ul>
        </section>

        <section aria-labelledby="job-recruiters-title">
          <h2 id="job-recruiters-title">Assigned recruiters</h2>
          <ul class="recruiters">
            @for (recruiter of job.recruiters; track recruiter.employeeId) {
              <li>{{ recruiter.fullName }}</li>
            }
          </ul>
        </section>
      }

      @if (dialog(); as active) {
        <div class="modal-backdrop" (click)="closeDialog()">
          <section #dialogPanel class="modal" role="dialog" aria-modal="true"
            aria-labelledby="job-dialog-title" tabindex="-1"
            (click)="$event.stopPropagation()" (keydown.escape)="closeDialog()">
            <h2 id="job-dialog-title">{{ active.title }}</h2>
            <p>{{ active.description }}</p>
            @if (active.reasonLabel) {
              <label for="job-dialog-reason">
                {{ active.reasonLabel }} <span aria-hidden="true">*</span>
              </label>
              <textarea id="job-dialog-reason" name="dialogReason" rows="4" maxlength="1000"
                [(ngModel)]="dialogReason" [required]="active.reasonRequired"
                [attr.aria-invalid]="dialogError() ? 'true' : null"
                [attr.aria-describedby]="dialogError() ? 'job-dialog-error' : null"></textarea>
            }
            @if (dialogError()) {
              <p id="job-dialog-error" role="alert">{{ dialogError() }}</p>
            }
            <div class="dialog-actions">
              <button type="button" [disabled]="working()" (click)="confirmDialog()">
                {{ active.confirmLabel }}
              </button>
              <button type="button" class="secondary" [disabled]="working()" (click)="closeDialog()">
                Dismiss
              </button>
            </div>
          </section>
        </div>
      }
    </section>
  `,
  styles: `
    .card { max-width: 72rem; }
    .heading { display: flex; flex-wrap: wrap; align-items: center; gap: .75rem; margin-top: .5rem; }
    .status { display: inline-block; padding: .2rem .55rem; border-radius: 999px; background: #e8eef5;
      font-weight: 600; }
    .actions { display: flex; flex-wrap: wrap; gap: .55rem; margin: .9rem 0 1rem; }
    .button-link { display: inline-block; margin-top: .75rem; padding: .48rem .75rem; border: 1px solid #1f4e79;
      border-radius: .25rem; color: #1f4e79; text-decoration: none; }
    .details { display: grid; grid-template-columns: repeat(auto-fit, minmax(14rem, 1fr)); gap: .65rem 1rem; }
    .details > div { border-bottom: 1px solid #e4e9ef; padding-bottom: .45rem; }
    dt { font-weight: 600; font-size: .85rem; color: #4a5663; }
    dd { margin: .15rem 0 0; }
    .description { white-space: pre-wrap; overflow-wrap: anywhere; }
    .skills, .recruiters { display: flex; flex-wrap: wrap; gap: .5rem; list-style: none; padding: 0; }
    .skills li { border: 1px solid #d9e0e7; border-radius: 999px; padding: .2rem .6rem; }
    .modal-backdrop { position: fixed; inset: 0; background: rgba(15, 23, 42, .45); display: grid;
      place-items: center; padding: 1rem; z-index: 20; }
    .modal { background: #fff; border-radius: .4rem; padding: 1rem; width: min(100%, 30rem);
      display: grid; gap: .55rem; box-shadow: 0 12px 32px rgba(15, 23, 42, .25); }
    .modal textarea { font: inherit; padding: .5rem; width: 100%; box-sizing: border-box; }
    .modal label { font-weight: 600; }
    .dialog-actions { display: flex; flex-wrap: wrap; gap: .6rem; justify-content: flex-end; }
    button.secondary { background: #e2e8f0; color: #102a43; }
  `,
})
export class JobDetailPage {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  private readonly dialogPanel = viewChild<ElementRef<HTMLElement>>('dialogPanel');
  private readonly jobId = this.readId();
  protected readonly detail = signal<JobDetail | null>(null);
  protected readonly loading = signal(true);
  protected readonly working = signal(false);
  protected readonly error = signal('');
  protected readonly message = signal('');
  protected readonly dialog = signal<DialogState | null>(null);
  protected readonly dialogError = signal('');
  protected dialogReason = '';
  private etag = '';

  constructor() {
    this.load();
  }

  protected load(): void {
    if (!this.jobId) {
      this.loading.set(false);
      this.error.set('Job not found.');
      return;
    }
    this.loading.set(true);
    this.error.set('');
    this.http.get<JobDetail>(`/api/v1/jobs/${this.jobId}`, { observe: 'response' }).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.loading.set(false)),
    ).subscribe({
      next: response => {
        if (!response.body) {
          this.error.set('Job not found.');
          return;
        }
        this.detail.set(response.body);
        this.etag = response.headers.get('ETag') ?? '';
      },
      error: failure => this.error.set(jobProblem(failure, 'Could not load the job.').detail),
    });
  }

  protected reload(): void {
    this.message.set('');
    this.error.set('');
    this.load();
  }

  protected openDialog(kind: DialogKind): void {
    this.dialogReason = '';
    this.dialogError.set('');
    this.dialog.set(DIALOGS[kind]);
    setTimeout(() => this.dialogPanel()?.nativeElement.focus(), 0);
  }

  protected closeDialog(): void {
    if (this.working()) return;
    this.dialog.set(null);
    this.dialogError.set('');
    this.dialogReason = '';
  }

  protected confirmDialog(): void {
    const active = this.dialog();
    if (!active || this.working()) return;
    const reason = this.dialogReason.trim();
    if (active.reasonRequired && !reason) {
      this.dialogError.set(
        active.kind === 'hold'
          ? 'Enter a reason for holding this job.'
          : active.kind === 'close'
            ? 'Enter a reason for closing this job.'
            : 'Enter a reason for cancelling this job.',
      );
      return;
    }
    if (!this.jobId || !this.etag) {
      this.dialogError.set('Reload the job before continuing.');
      return;
    }

    this.working.set(true);
    this.dialogError.set('');
    this.error.set('');
    this.message.set('');
    const headers = { 'If-Match': this.etag };
    const base = `/api/v1/jobs/${this.jobId}`;
    const request: Observable<HttpResponse<JobDetail>> = active.reasonRequired
      ? this.http.post<JobDetail>(`${base}/${active.kind}`, { reason }, { observe: 'response', headers })
      : this.http.post<JobDetail>(`${base}/${active.kind}`, null, { observe: 'response', headers });

    request.pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.working.set(false)),
    ).subscribe({
      next: response => {
        if (response.body) this.detail.set(response.body);
        this.etag = response.headers.get('ETag') ?? '';
        this.dialog.set(null);
        this.dialogError.set('');
        this.dialogReason = '';
        this.message.set(SUCCESS_MESSAGES[active.kind]);
      },
      error: failure => {
        const problem = jobProblem(failure, 'The action could not be completed.');
        if (problem.status === 412 || problem.status === 409) {
          this.dialog.set(null);
          this.error.set(problem.status === 412
            ? 'This job changed. Reload it before trying again.'
            : `${problem.detail} Reload it before trying again.`);
        } else {
          this.dialogError.set(problem.detail);
        }
      },
    });
  }

  private readId(): number {
    const raw = this.route.snapshot.paramMap.get('id');
    if (!raw || !/^\d+$/.test(raw)) return 0;
    return Number(raw);
  }
}
