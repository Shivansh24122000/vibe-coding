import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { FormsModule } from '@angular/forms';
import { finalize } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { PermissionCodes } from '../../core/auth/permissions';
import {
  ApplicationCreated,
  CandidateDocument,
  applicationProblem,
  formatBytes,
} from '../applications/application.models';
import { PublicJobDetail, publicJobProblem } from './public-job.models';

/**
 * Public job detail (FR-05). Non-accepting, expired, held or cancelled jobs are concealed by
 * the API with a 404 and shown as a neutral "no longer available" state. Applying is gated on
 * a signed-in candidate account; the API remains the authorization boundary.
 */
@Component({
  selector: 'app-job-detail',
  imports: [RouterLink, DatePipe, FormsModule],
  template: `
    <article class="detail" aria-labelledby="job-detail-title">
      <a routerLink="/careers/jobs" class="back">Back to open jobs</a>

      @if (loading()) {
        <p role="status">Loading job details…</p>
      } @else if (notFound()) {
        <section class="card unavailable">
          <h1 id="job-detail-title">Job not available</h1>
          <p>This job is no longer accepting applications or could not be found.</p>
          <a class="button" routerLink="/careers/jobs">Browse open jobs</a>
        </section>
      } @else if (error()) {
        <div class="error-banner" role="alert">
          <p>{{ error() }}</p>
          <button type="button" (click)="load()">Try again</button>
        </div>
      } @else if (job(); as item) {
        <header class="card header">
          <p class="eyebrow">Open role</p>
          <h1 id="job-detail-title">{{ item.title }}</h1>
          <p class="meta">
            {{ item.locationName }} · {{ item.workModeName }} · {{ item.employmentTypeName }}
          </p>
          <dl class="facts">
            <div><dt>Designation</dt><dd>{{ item.designationName }}</dd></div>
            <div><dt>Vacancies</dt><dd>{{ item.allocatedVacancies }}</dd></div>
            <div>
              <dt>Experience</dt>
              <dd>{{ item.minExperienceMonths }}–{{ item.maxExperienceMonths }} months</dd>
            </div>
            <div>
              <dt>Apply by</dt>
              <dd><time [attr.datetime]="item.deadlineUtc">{{ item.deadlineUtc | date: 'medium' }}</time></dd>
            </div>
            @if (item.publishedAtUtc) {
              <div>
                <dt>Published</dt>
                <dd><time [attr.datetime]="item.publishedAtUtc">{{ item.publishedAtUtc | date: 'mediumDate' }}</time></dd>
              </div>
            }
          </dl>
        </header>

        <section class="card content" aria-labelledby="job-description-heading">
          <h2 id="job-description-heading">About this role</h2>
          <p class="description">{{ item.description }}</p>
        </section>

        <section class="card content" aria-labelledby="job-skills-heading">
          <h2 id="job-skills-heading">Skills</h2>
          @if (item.skills.length) {
            <ul class="skills">
              @for (skill of item.skills; track skill.skillId) {
                <li>{{ skill.name }}</li>
              }
            </ul>
          } @else {
            <p class="muted">No specific skills are listed for this role.</p>
          }
        </section>

        <section class="card apply" aria-labelledby="job-apply-heading">
          <h2 id="job-apply-heading">Apply for this role</h2>
          @if (signedInCandidate()) {
            <p class="muted">
              You are signed in as {{ auth.displayName() }}. Choose a ready resume to submit your
              application.
            </p>
            @if (applyMessage()) { <p class="success-banner" role="status">{{ applyMessage() }}</p> }
            @if (applied(); as created) {
              <div class="apply-actions">
                <a class="button" [routerLink]="['/candidate/applications', created.applicationId]">
                  View my application {{ created.applicationNo }}
                </a>
                <a routerLink="/candidate/applications">All my applications</a>
              </div>
            } @else if (resumesLoading()) {
              <p role="status">Checking your ready resumes…</p>
            } @else if (resumesError()) {
              <p role="alert">{{ resumesError() }}</p>
              <button type="button" (click)="loadResumes()">Try again</button>
            } @else if (readyResumes().length === 0) {
              <p class="muted">
                Upload a PDF resume in your profile before applying. Only scanned, ready resumes can
                be attached to an application.
              </p>
              <div class="apply-actions">
                <a class="button" routerLink="/candidate/profile">Update profile and resumes</a>
              </div>
            } @else {
              <div class="apply-form">
                <label for="apply-resume">Resume version</label>
                <select id="apply-resume" name="applyResume" [(ngModel)]="selectedResumeId"
                  [disabled]="applying()">
                  @for (resume of readyResumes(); track resume.documentId) {
                    <option [ngValue]="resume.documentId">
                      Version {{ resume.versionNo }} — {{ resume.originalName }}
                      ({{ formatBytes(resume.byteSize) }})
                    </option>
                  }
                </select>
                @if (applyError()) { <p role="alert">{{ applyError() }}</p> }
                <div class="apply-actions">
                  <button type="button" [disabled]="applying() || selectedResumeId === null"
                    (click)="apply(item)">
                    {{ applying() ? 'Submitting application…' : 'Submit application' }}
                  </button>
                  <a routerLink="/candidate/profile">Manage resumes</a>
                </div>
              </div>
            }
          } @else if (auth.isAuthenticated()) {
            <p class="muted">
              Only candidate accounts can apply to jobs. You are signed in as
              {{ auth.displayName() }}.
            </p>
          } @else {
            <p class="muted">
              Sign in with a verified candidate account to apply. Only candidates can submit
              applications.
            </p>
            <div class="apply-actions">
              <a class="button" routerLink="/auth/login"
                [queryParams]="{ returnUrl: '/careers/jobs/' + item.slug }">Sign in to apply</a>
              <a routerLink="/auth/register">Create a candidate account</a>
            </div>
          }
        </section>
      }
    </article>
  `,
  styles: `
    .detail { max-width: 52rem; display: grid; gap: 1rem; }
    .back { font-weight: 600; }
    .card { max-width: none; }
    .header { display: grid; gap: .4rem; }
    .header h1 { margin: 0; font-size: clamp(1.6rem, 4vw, 2.25rem); }
    .eyebrow { margin: 0; text-transform: uppercase; letter-spacing: .06em; font-size: .78rem;
      font-weight: 700; color: #1f4e79; }
    .meta { margin: 0; color: #4a5568; overflow-wrap: anywhere; }
    .facts { display: grid; grid-template-columns: repeat(auto-fit, minmax(10rem, 1fr)); gap: .6rem 1rem;
      margin: .6rem 0 0; }
    .facts > div { border-top: 1px solid #e4e9ef; padding-top: .4rem; }
    dt { font-weight: 600; font-size: .82rem; color: #4a5663; }
    dd { margin: .15rem 0 0; overflow-wrap: anywhere; }
    .description { white-space: pre-wrap; overflow-wrap: anywhere; margin: 0; }
    .skills { list-style: none; display: flex; flex-wrap: wrap; gap: .45rem; padding: 0; margin: 0; }
    .skills li { border: 1px solid #d9e0e7; border-radius: 999px; padding: .2rem .6rem; }
    .apply-actions { display: flex; flex-wrap: wrap; align-items: center; gap: .9rem; }
    .apply-actions .button { margin-top: .75rem; }
    .apply-form { display: grid; gap: .5rem; margin-top: .5rem; }
    .apply-form label { font-weight: 600; }
    .apply-form select { font: inherit; padding: .45rem; max-width: 100%; }
    .unavailable { display: grid; gap: .5rem; }
    @media (max-width: 480px) {
      .header, .content, .apply { padding: .95rem; }
    }
  `,
})
export class JobDetail {
  protected readonly auth = inject(AuthService);
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  private readonly slug = this.route.snapshot.paramMap.get('slug') ?? '';
  protected readonly job = signal<PublicJobDetail | null>(null);
  protected readonly loading = signal(true);
  protected readonly notFound = signal(false);
  protected readonly error = signal('');
  protected readonly signedInCandidate = computed(
    () =>
      this.auth.isAuthenticated() &&
      this.auth.isCandidate() &&
      this.auth.hasPermission(PermissionCodes.ApplicationApply),
  );
  protected readonly resumes = signal<CandidateDocument[]>([]);
  protected readonly readyResumes = computed(() =>
    this.resumes()
      .filter((document) => document.scanStatus === 'Ready')
      .sort((left, right) => right.versionNo - left.versionNo),
  );
  protected readonly resumesLoading = signal(false);
  protected readonly resumesError = signal('');
  protected readonly applying = signal(false);
  protected readonly applyError = signal('');
  protected readonly applyMessage = signal('');
  protected readonly applied = signal<ApplicationCreated | null>(null);
  protected selectedResumeId: number | null = null;

  constructor() {
    this.load();
  }

  protected load(): void {
    if (!this.slug) {
      this.loading.set(false);
      this.notFound.set(true);
      return;
    }
    this.loading.set(true);
    this.notFound.set(false);
    this.error.set('');
    this.http.get<PublicJobDetail>(`/api/v1/public/jobs/${encodeURIComponent(this.slug)}`).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.loading.set(false)),
    ).subscribe({
      next: detail => {
        this.job.set(detail);
        if (this.signedInCandidate()) {
          this.loadResumes();
        }
      },
      error: failure => {
        const problem = publicJobProblem(failure, 'Could not load this job.');
        if (problem.status === 404) {
          this.job.set(null);
          this.notFound.set(true);
        } else {
          this.error.set(problem.detail);
        }
      },
    });
  }

  protected loadResumes(): void {
    if (!this.signedInCandidate()) return;
    this.resumesError.set('');
    this.resumesLoading.set(true);
    this.http.get<CandidateDocument[]>('/api/v1/candidates/me/documents').pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.resumesLoading.set(false)),
    ).subscribe({
      next: documents => {
        this.resumes.set(documents);
        const ready = documents
          .filter((document) => document.scanStatus === 'Ready')
          .sort((left, right) => right.versionNo - left.versionNo);
        this.selectedResumeId =
          ready.find((document) => document.documentId === this.selectedResumeId)?.documentId
          ?? ready[0]?.documentId
          ?? null;
      },
      error: failure => this.resumesError.set(
        applicationProblem(failure, 'Could not load your resumes.').detail,
      ),
    });
  }

  protected apply(job: PublicJobDetail): void {
    if (this.applying() || this.selectedResumeId === null) return;
    this.applyError.set('');
    this.applyMessage.set('');
    this.applying.set(true);
    this.http.post<ApplicationCreated>(`/api/v1/jobs/${job.jobId}/applications`, {
      resumeDocumentId: this.selectedResumeId,
      source: 'CareerPortal',
    }).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.applying.set(false)),
    ).subscribe({
      next: created => {
        this.applied.set(created);
        this.applyMessage.set(`Application ${created.applicationNo} submitted.`);
      },
      error: failure => {
        const problem = applicationProblem(failure, 'Could not submit your application.');
        if (problem.code === 'APPLICATION_DUPLICATE') {
          this.applyError.set('You have already applied for this job.');
        } else if (problem.status === 404) {
          this.applyError.set('This job is no longer accepting applications.');
        } else if (problem.status === 403) {
          this.applyError.set('Verify your candidate profile before applying.');
        } else if (problem.code === 'APPLICATION_RESUME_NOT_READY') {
          this.applyError.set(
            'The selected resume is not ready yet. Upload or choose another ready resume.',
          );
        } else {
          this.applyError.set(problem.detail);
        }
      },
    });
  }

  protected readonly formatBytes = formatBytes;
}
