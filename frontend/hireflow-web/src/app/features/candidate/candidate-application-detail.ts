import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, ElementRef, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import {
  ApplicationHistoryResult,
  CandidateApplicationDetail,
  CandidateApplicationHistoryEntry,
  applicationProblem,
  formatBytes,
} from '../applications/application.models';

/**
 * Candidate application detail with safe history, submitted resume metadata and withdrawal.
 * Withdrawal is only offered while `actions.canWithdraw` is true and requires the current ETag.
 */
@Component({
  selector: 'app-candidate-application-detail',
  imports: [FormsModule, RouterLink, DatePipe],
  template: `
    <section class="card" aria-labelledby="application-title">
      @if (loading() && !detail()) {
        <p role="status">Loading application…</p>
      } @else if (error() && !detail()) {
        <p role="alert">{{ error() }}</p>
        <button type="button" (click)="load()">Retry</button>
      } @else if (detail(); as app) {
        <a routerLink="/candidate/applications">Back to my applications</a>
        <header class="heading">
          <div>
            <p class="eyebrow">Application {{ app.applicationNo }}</p>
            <h1 id="application-title">{{ app.jobTitle }}</h1>
          </div>
          <span class="status" [attr.data-status]="app.status">{{ app.status }}</span>
        </header>

        @if (app.jobSlug) {
          <p class="muted">
            <a [routerLink]="['/careers/jobs', app.jobSlug]">View job posting</a>
          </p>
        }

        @if (message()) { <p class="success-banner" role="status">{{ message() }}</p> }
        @if (actionError()) {
          <div class="error-banner" role="alert">
            <p>{{ actionError() }}</p>
            <button type="button" [disabled]="working()" (click)="reload()">Reload application</button>
          </div>
        }

        <dl class="facts">
          <div><dt>Application number</dt><dd>{{ app.applicationNo }}</dd></div>
          <div><dt>Status</dt><dd>{{ app.status }}</dd></div>
          <div>
            <dt>Applied</dt>
            <dd><time [attr.datetime]="app.appliedAtUtc">{{ app.appliedAtUtc | date: 'medium' }}</time></dd>
          </div>
          @if (app.updatedAtUtc) {
            <div>
              <dt>Last updated</dt>
              <dd><time [attr.datetime]="app.updatedAtUtc">{{ app.updatedAtUtc | date: 'medium' }}</time></dd>
            </div>
          }
        </dl>

        <section aria-labelledby="resume-heading">
          <h2 id="resume-heading">Submitted resume</h2>
          <p>
            {{ app.resume.originalName }} — version {{ app.resume.versionNo }},
            {{ formatBytes(app.resume.byteSize) }}, uploaded
            <time [attr.datetime]="app.resume.uploadedAtUtc">{{ app.resume.uploadedAtUtc | date: 'medium' }}</time>
          </p>
          @if (app.resume.scanStatus === 'Ready') {
            <button type="button" [disabled]="downloading()" (click)="downloadResume(app)">
              {{ downloading() ? 'Downloading…' : 'Download resume' }}
            </button>
          }
        </section>

        <section aria-labelledby="history-heading">
          <h2 id="history-heading">Progress history</h2>
          @if (historyLoading()) {
            <p role="status">Loading history…</p>
          } @else if (historyError()) {
            <p role="alert">{{ historyError() }}</p>
          } @else if (!history().length) {
            <p class="muted">No progress updates yet.</p>
          } @else {
            <ol class="history">
              @for (entry of history(); track $index) {
                <li>
                  <strong>{{ entry.fromStatus ? entry.fromStatus + ' → ' + entry.toStatus : entry.toStatus }}</strong>
                  <span class="muted"><time [attr.datetime]="entry.occurredAtUtc">{{ entry.occurredAtUtc | date: 'medium' }}</time></span>
                </li>
              }
            </ol>
          }
        </section>

        @if (app.actions.canWithdraw) {
          <section class="withdraw" aria-labelledby="withdraw-heading">
            <h2 id="withdraw-heading">Withdraw application</h2>
            <p class="muted">
              You can withdraw while the application is still in progress. Withdrawing is final and
              cannot be undone; for an accepted offer, withdrawal is not available.
            </p>
            <button type="button" [disabled]="working()" (click)="openWithdrawDialog()">Withdraw application</button>
          </section>
        }
      }

      @if (dialogOpen()) {
        <div class="modal-backdrop" (click)="closeWithdrawDialog()">
          <section #dialogPanel class="modal" role="dialog" aria-modal="true"
            aria-labelledby="withdraw-dialog-title" tabindex="-1"
            (click)="$event.stopPropagation()" (keydown.escape)="closeWithdrawDialog()">
            <h2 id="withdraw-dialog-title">Withdraw application?</h2>
            <p>
              This withdraws your application for {{ detail()?.jobTitle }}. The action is final and
              recorded in your application history.
            </p>
            <label for="withdraw-reason">Reason (optional)</label>
            <textarea id="withdraw-reason" name="withdrawReason" rows="3" maxlength="1000"
              [(ngModel)]="withdrawReason" [disabled]="working()"
              [attr.aria-invalid]="dialogError() ? 'true' : null"
              [attr.aria-describedby]="dialogError() ? 'withdraw-dialog-error' : null"></textarea>
            @if (dialogError()) {
              <p id="withdraw-dialog-error" role="alert">{{ dialogError() }}</p>
            }
            <div class="dialog-actions">
              <button type="button" [disabled]="working()" (click)="confirmWithdraw()">
                {{ working() ? 'Withdrawing…' : 'Confirm withdrawal' }}
              </button>
              <button type="button" class="secondary" [disabled]="working()" (click)="closeWithdrawDialog()">
                Keep application
              </button>
            </div>
          </section>
        </div>
      }
    </section>
  `,
  styles: `
    .heading { display: flex; flex-wrap: wrap; align-items: flex-start; justify-content: space-between;
      gap: .75rem; margin-top: .5rem; }
    .heading h1 { margin: .1rem 0 0; font-size: clamp(1.5rem, 4vw, 2rem); overflow-wrap: anywhere; }
    .eyebrow { margin: 0; text-transform: uppercase; letter-spacing: .06em; font-size: .78rem;
      font-weight: 700; color: #1f4e79; }
    .status { display: inline-block; padding: .2rem .55rem; border-radius: 999px; background: #e8eef5;
      font-weight: 600; }
    .facts { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 12rem), 1fr));
      gap: .65rem 1rem; }
    .facts > div { border-bottom: 1px solid #e4e9ef; padding-bottom: .45rem; }
    dt { font-weight: 600; font-size: .85rem; color: #4a5663; }
    dd { margin: .15rem 0 0; overflow-wrap: anywhere; }
    h2 { margin-bottom: .4rem; }
    section { margin-top: 1rem; }
    .history { display: grid; gap: .5rem; padding-left: 1.2rem; margin: .5rem 0 0; }
    .history li { display: grid; gap: .15rem; }
    .withdraw { border-top: 1px solid #e4e9ef; padding-top: .9rem; }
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
export class CandidateApplicationDetailPage {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  private readonly dialogPanel = viewChild<ElementRef<HTMLElement>>('dialogPanel');
  private readonly applicationId = this.readId();
  protected readonly detail = signal<CandidateApplicationDetail | null>(null);
  protected readonly loading = signal(true);
  protected readonly working = signal(false);
  protected readonly downloading = signal(false);
  protected readonly error = signal('');
  protected readonly actionError = signal('');
  protected readonly message = signal('');
  protected readonly history = signal<CandidateApplicationHistoryEntry[]>([]);
  protected readonly historyLoading = signal(false);
  protected readonly historyError = signal('');
  protected readonly dialogOpen = signal(false);
  protected readonly dialogError = signal('');
  protected withdrawReason = '';
  private etag = '';

  constructor() {
    this.load();
  }

  protected load(): void {
    if (!this.applicationId) {
      this.loading.set(false);
      this.error.set('Application not found.');
      return;
    }
    this.loading.set(true);
    this.error.set('');
    this.http.get<CandidateApplicationDetail>(`/api/v1/applications/${this.applicationId}`, {
      observe: 'response',
    }).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.loading.set(false)),
    ).subscribe({
      next: response => {
        if (!response.body) {
          this.error.set('Application not found.');
          return;
        }
        this.detail.set(response.body);
        this.etag = response.headers.get('ETag') ?? '';
        this.loadHistory();
      },
      error: failure => this.error.set(
        applicationProblem(failure, 'Could not load the application.').detail,
      ),
    });
  }

  protected reload(): void {
    this.message.set('');
    this.actionError.set('');
    this.load();
  }

  protected loadHistory(): void {
    if (!this.applicationId) return;
    this.historyLoading.set(true);
    this.historyError.set('');
    this.http.get<ApplicationHistoryResult>(
      `/api/v1/applications/${this.applicationId}/history`,
    ).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.historyLoading.set(false)),
    ).subscribe({
      next: result => this.history.set(result.candidate ?? []),
      error: failure => this.historyError.set(
        applicationProblem(failure, 'Could not load the progress history.').detail,
      ),
    });
  }

  protected downloadResume(application: CandidateApplicationDetail): void {
    if (this.downloading()) return;
    this.actionError.set('');
    this.downloading.set(true);
    this.http.get(`/api/v1/documents/${application.resume.documentId}/download`, {
      observe: 'response',
      responseType: 'blob',
    }).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.downloading.set(false)),
    ).subscribe({
      next: response => {
        if (!response.body) {
          this.actionError.set('The downloaded file was empty.');
          return;
        }
        const objectUrl = URL.createObjectURL(response.body);
        const anchor = window.document.createElement('a');
        anchor.href = objectUrl;
        anchor.download = application.resume.originalName;
        anchor.click();
        URL.revokeObjectURL(objectUrl);
      },
      error: failure => {
        const problem = applicationProblem(failure, 'Could not download the resume.');
        this.actionError.set(problem.status === 404
          ? 'This resume is not available for download.'
          : problem.detail);
      },
    });
  }

  protected openWithdrawDialog(): void {
    this.withdrawReason = '';
    this.dialogError.set('');
    this.dialogOpen.set(true);
    setTimeout(() => this.dialogPanel()?.nativeElement.focus(), 0);
  }

  protected closeWithdrawDialog(): void {
    if (this.working()) return;
    this.dialogOpen.set(false);
    this.dialogError.set('');
    this.withdrawReason = '';
  }

  protected confirmWithdraw(): void {
    if (this.working()) return;
    if (!this.applicationId || !this.etag) {
      this.dialogError.set('Reload the application before withdrawing.');
      return;
    }
    this.working.set(true);
    this.dialogError.set('');
    this.actionError.set('');
    this.message.set('');
    const reason = this.withdrawReason.trim();
    this.http.post<CandidateApplicationDetail>(
      `/api/v1/applications/${this.applicationId}/withdraw`,
      { reason: reason || null },
      { observe: 'response', headers: { 'If-Match': this.etag } },
    ).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.working.set(false)),
    ).subscribe({
      next: response => {
        if (response.body) this.detail.set(response.body);
        this.etag = response.headers.get('ETag') ?? '';
        this.dialogOpen.set(false);
        this.dialogError.set('');
        this.withdrawReason = '';
        this.message.set('Application withdrawn.');
        this.loadHistory();
      },
      error: failure => {
        const problem = applicationProblem(failure, 'The application could not be withdrawn.');
        if (problem.status === 412 || problem.status === 409) {
          this.dialogOpen.set(false);
          this.withdrawReason = '';
          this.actionError.set(problem.status === 412
            ? 'This application changed. Reload it before trying again.'
            : `${problem.detail} Reload it before trying again.`);
        } else {
          this.dialogError.set(problem.detail);
        }
      },
    });
  }

  protected readonly formatBytes = formatBytes;

  private readId(): number {
    const raw = this.route.snapshot.paramMap.get('id');
    if (!raw || !/^\d+$/.test(raw)) return 0;
    return Number(raw);
  }
}
