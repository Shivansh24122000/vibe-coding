import { DatePipe } from '@angular/common';
import { HttpClient, HttpResponse } from '@angular/common/http';
import { Component, DestroyRef, ElementRef, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Observable, finalize } from 'rxjs';
import {
  ApplicationHistoryEntryInternal,
  ApplicationHistoryResult,
  ApplicationNote,
  StaffApplicationDetail,
  applicationProblem,
  formatBytes,
} from '../applications/application.models';

type DialogKind = 'screen' | 'shortlist' | 'reject' | 'select';

interface DialogState {
  kind: DialogKind;
  title: string;
  description: string;
  reasonLabel: string;
  reasonRequired: boolean;
  confirmLabel: string;
}

const DIALOGS: Record<DialogKind, DialogState> = {
  screen: {
    kind: 'screen',
    title: 'Move to screening?',
    description: 'Marks the application as Screening and records the transition in history.',
    reasonLabel: '',
    reasonRequired: false,
    confirmLabel: 'Start screening',
  },
  shortlist: {
    kind: 'shortlist',
    title: 'Shortlist application?',
    description: 'Shortlists the candidate for the next round. An optional reason is recorded.',
    reasonLabel: 'Reason (optional)',
    reasonRequired: false,
    confirmLabel: 'Shortlist',
  },
  reject: {
    kind: 'reject',
    title: 'Reject application?',
    description:
      'Rejection is final. A reason is required and is recorded; candidates only see a safe status.',
    reasonLabel: 'Rejection reason',
    reasonRequired: true,
    confirmLabel: 'Reject application',
  },
  select: {
    kind: 'select',
    title: 'Select candidate?',
    description:
      'Records the manager selection decision. A reason is required and preserved in history.',
    reasonLabel: 'Selection reason',
    reasonRequired: true,
    confirmLabel: 'Select candidate',
  },
};

const SUCCESS_MESSAGES: Record<DialogKind, string> = {
  screen: 'Application moved to Screening.',
  shortlist: 'Application shortlisted.',
  reject: 'Application rejected.',
  select: 'Candidate selected.',
};

/**
 * Internal application detail (FR-08): role-specific projection with frozen profile and job
 * requirement snapshots, internal notes, restricted history, resume download and pipeline actions.
 * Every action sends the rowversion ETag; a stale edit closes the dialog and asks for a reload.
 */
@Component({
  selector: 'app-application-detail',
  imports: [FormsModule, RouterLink, DatePipe],
  template: `
    <section class="card" aria-labelledby="application-title">
      @if (loading() && !detail()) {
        <p role="status">Loading application…</p>
      } @else if (error() && !detail()) {
        <div class="error-banner" role="alert">
          <p>{{ error() }}</p>
          <button type="button" (click)="load()">Retry</button>
        </div>
      } @else if (detail(); as app) {
        <a routerLink="/staff/applications">Back to applications</a>
        <header class="heading">
          <div>
            <p class="eyebrow">Application {{ app.applicationNo }}</p>
            <h1 id="application-title">{{ app.candidateName }}</h1>
            <p class="muted">
              {{ app.jobTitle }}
              @if (app.jobNo) {
                · <a [routerLink]="['/staff/jobs', app.jobId]">{{ app.jobNo }}</a>
              }
            </p>
          </div>
          <span class="status" [attr.data-status]="app.status">{{ app.status }}</span>
        </header>

        @if (message()) { <p class="success-banner" role="status">{{ message() }}</p> }
        @if (error()) {
          <div class="error-banner" role="alert">
            <p>{{ error() }}</p>
            <button type="button" (click)="reload()">Reload application</button>
          </div>
        }

        @if (hasActions(app)) {
          <div class="actions" role="group" aria-label="Pipeline actions">
            @if (app.actions.canScreen) {
              <button type="button" [disabled]="working()" (click)="openDialog('screen')">Move to screening</button>
            }
            @if (app.actions.canShortlist) {
              <button type="button" [disabled]="working()" (click)="openDialog('shortlist')">Shortlist</button>
            }
            @if (app.actions.canReject) {
              <button type="button" class="danger" [disabled]="working()" (click)="openDialog('reject')">Reject</button>
            }
            @if (app.actions.canSelect) {
              <button type="button" [disabled]="working()" (click)="openDialog('select')">Select candidate</button>
            }
          </div>
        }

        <dl class="details">
          <div><dt>Status</dt><dd>{{ app.status }}</dd></div>
          <div><dt>Source</dt><dd>{{ app.source }}</dd></div>
          <div>
            <dt>Applied</dt>
            <dd><time [attr.datetime]="app.appliedAtUtc">{{ app.appliedAtUtc | date: 'medium' }}</time></dd>
          </div>
          <div><dt>Job status</dt><dd>{{ app.jobStatus }}</dd></div>
          <div>
            <dt>Application deadline</dt>
            <dd><time [attr.datetime]="app.deadlineUtc">{{ app.deadlineUtc | date: 'medium' }}</time></dd>
          </div>
          @if (app.selectedAtUtc) {
            <div>
              <dt>Selected</dt>
              <dd><time [attr.datetime]="app.selectedAtUtc">{{ app.selectedAtUtc | date: 'medium' }}</time></dd>
            </div>
          }
          @if (app.updatedAtUtc) {
            <div>
              <dt>Last updated</dt>
              <dd><time [attr.datetime]="app.updatedAtUtc">{{ app.updatedAtUtc | date: 'medium' }}</time></dd>
            </div>
          }
        </dl>

        <section aria-labelledby="resume-heading">
          <h2 id="resume-heading">Submitted resume (immutable version)</h2>
          <p>
            {{ app.resume.originalName }} — version {{ app.resume.versionNo }},
            {{ formatBytes(app.resume.byteSize) }}, uploaded
            <time [attr.datetime]="app.resume.uploadedAtUtc">{{ app.resume.uploadedAtUtc | date: 'medium' }}</time>
          </p>
          @if (downloadError()) { <p role="alert">{{ downloadError() }}</p> }
          <button type="button" [disabled]="downloading() || app.resume.scanStatus !== 'Ready'"
            (click)="downloadResume(app)">
            {{ downloading() ? 'Downloading…' : 'Download resume' }}
          </button>
          @if (app.resume.scanStatus !== 'Ready') {
            <p class="muted">Scan status: {{ app.resume.scanStatus }}</p>
          }
        </section>

        <section aria-labelledby="snapshot-heading">
          <h2 id="snapshot-heading">Profile snapshot at submission</h2>
          <dl class="details">
            <div><dt>Full name</dt><dd>{{ app.profileSnapshot.fullName }}</dd></div>
            <div><dt>Phone</dt><dd>{{ app.profileSnapshot.phone || '—' }}</dd></div>
            <div><dt>Location</dt><dd>{{ app.profileSnapshot.location || '—' }}</dd></div>
            <div><dt>Current designation</dt><dd>{{ app.profileSnapshot.currentDesignation || '—' }}</dd></div>
            <div><dt>Experience</dt><dd>{{ app.profileSnapshot.experienceMonths }} months</dd></div>
            <div><dt>Notice period</dt><dd>{{ app.profileSnapshot.noticeDays ?? '—' }} days</dd></div>
            @if (app.profileSnapshot.portfolioUrl) {
              <div><dt>Portfolio</dt><dd>{{ app.profileSnapshot.portfolioUrl }}</dd></div>
            }
            @if (app.profileSnapshot.linkedInUrl) {
              <div><dt>LinkedIn</dt><dd>{{ app.profileSnapshot.linkedInUrl }}</dd></div>
            }
          </dl>
          <h3>Skills</h3>
          @if (app.profileSnapshot.skills.length) {
            <ul class="chips">
              @for (skill of app.profileSnapshot.skills; track skill.skillId) {
                <li>{{ skill.name }}</li>
              }
            </ul>
          } @else {
            <p class="muted">No skills were listed at submission.</p>
          }
          <h3>Education</h3>
          @if (app.profileSnapshot.education.length) {
            <ul class="history-list">
              @for (item of app.profileSnapshot.education; track $index) {
                <li>{{ item.degree }} — {{ item.institution }} ({{ item.passingYear }})</li>
              }
            </ul>
          } @else {
            <p class="muted">No education entries were listed at submission.</p>
          }
          <h3>Experience</h3>
          @if (app.profileSnapshot.experience.length) {
            <ul class="history-list">
              @for (item of app.profileSnapshot.experience; track $index) {
                <li>{{ item.designation }} at {{ item.company }} ({{ item.startDate }} – {{ item.endDate || 'present' }})</li>
              }
            </ul>
          } @else {
            <p class="muted">No experience entries were listed at submission.</p>
          }
        </section>

        <section aria-labelledby="requirements-heading">
          <h2 id="requirements-heading">Job requirements snapshot</h2>
          <dl class="details">
            <div><dt>Title</dt><dd>{{ app.jobRequirements.title }}</dd></div>
            <div><dt>Location</dt><dd>{{ app.jobRequirements.locationName }}</dd></div>
            <div><dt>Work mode</dt><dd>{{ app.jobRequirements.workModeName }}</dd></div>
            <div>
              <dt>Experience range</dt>
              <dd>{{ app.jobRequirements.minExperienceMonths }}–{{ app.jobRequirements.maxExperienceMonths }} months</dd>
            </div>
          </dl>
          <p class="description">{{ app.jobRequirements.description }}</p>
          @if (app.jobRequirements.skills.length) {
            <ul class="chips">
              @for (skill of app.jobRequirements.skills; track skill.skillId) {
                <li>{{ skill.name }}{{ skill.required ? ' (required)' : '' }}</li>
              }
            </ul>
          }
        </section>

        <section aria-labelledby="notes-heading">
          <h2 id="notes-heading">Internal notes</h2>
          <p class="muted">Internal notes are never visible to candidates.</p>
          @if (notesLoading()) {
            <p role="status">Loading notes…</p>
          } @else if (notesError()) {
            <p role="alert">{{ notesError() }}</p>
          } @else if (!notes().length) {
            <p class="muted">No notes yet.</p>
          } @else {
            <ul class="notes">
              @for (note of notes(); track note.noteId) {
                <li>
                  <p class="note-body">{{ note.body }}</p>
                  <p class="muted">
                    {{ note.authorName }} ·
                    <time [attr.datetime]="note.createdAtUtc">{{ note.createdAtUtc | date: 'medium' }}</time>
                  </p>
                </li>
              }
            </ul>
          }
          @if (app.actions.canAddNote) {
            <form class="note-form" (ngSubmit)="addNote()">
              <label for="note-body">Add internal note</label>
              <textarea id="note-body" name="noteBody" rows="3" maxlength="4000"
                [(ngModel)]="noteBody" [disabled]="noteWorking()"></textarea>
              @if (noteError()) { <p role="alert">{{ noteError() }}</p> }
              <div>
                <button type="submit" [disabled]="noteWorking() || !noteBody.trim()">
                  {{ noteWorking() ? 'Saving note…' : 'Add note' }}
                </button>
              </div>
            </form>
          }
        </section>

        <section aria-labelledby="history-heading">
          <h2 id="history-heading">Status history</h2>
          @if (historyLoading()) {
            <p role="status">Loading history…</p>
          } @else if (historyError()) {
            <p role="alert">{{ historyError() }}</p>
          } @else if (!history().length) {
            <p class="muted">No history recorded.</p>
          } @else {
            <ol class="history-list">
              @for (entry of history(); track entry.historyId) {
                <li>
                  <strong>{{ entry.fromStatus ? entry.fromStatus + ' → ' + entry.toStatus : entry.toStatus }}</strong>
                  <span>
                    <time [attr.datetime]="entry.occurredAtUtc">{{ entry.occurredAtUtc | date: 'medium' }}</time>
                  </span>
                  @if (entry.reason) {
                    <span class="muted">Reason: {{ entry.reason }}</span>
                  }
                </li>
              }
            </ol>
          }
        </section>
      }

      @if (dialog(); as active) {
        <div class="modal-backdrop" (click)="closeDialog()">
          <section #dialogPanel class="modal" role="dialog" aria-modal="true"
            aria-labelledby="application-dialog-title" tabindex="-1"
            (click)="$event.stopPropagation()" (keydown.escape)="closeDialog()">
            <h2 id="application-dialog-title">{{ active.title }}</h2>
            <p>{{ active.description }}</p>
            @if (active.reasonLabel) {
              <label for="application-dialog-reason">
                {{ active.reasonLabel }}
                @if (active.reasonRequired) { <span aria-hidden="true">*</span> }
              </label>
              <textarea id="application-dialog-reason" name="dialogReason" rows="4" maxlength="1000"
                [(ngModel)]="dialogReason" [required]="active.reasonRequired"
                [attr.aria-invalid]="dialogError() ? 'true' : null"
                [attr.aria-describedby]="dialogError() ? 'application-dialog-error' : null"></textarea>
            }
            @if (dialogError()) {
              <p id="application-dialog-error" role="alert">{{ dialogError() }}</p>
            }
            <div class="dialog-actions">
              <button type="button" [disabled]="working()" (click)="confirmDialog()">
                {{ working() ? 'Working…' : active.confirmLabel }}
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
    .heading { display: flex; flex-wrap: wrap; align-items: flex-start; justify-content: space-between;
      gap: .75rem; margin-top: .5rem; }
    .heading h1 { margin: .1rem 0 .2rem; font-size: clamp(1.5rem, 4vw, 2rem); overflow-wrap: anywhere; }
    .heading p { margin: 0; }
    .eyebrow { text-transform: uppercase; letter-spacing: .06em; font-size: .78rem;
      font-weight: 700; color: #1f4e79; }
    .status { display: inline-block; padding: .2rem .55rem; border-radius: 999px; background: #e8eef5;
      font-weight: 600; }
    .actions { display: flex; flex-wrap: wrap; gap: .55rem; margin: .9rem 0 1rem; }
    button.danger { background: #b42318; }
    .details { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 13rem), 1fr));
      gap: .65rem 1rem; }
    .details > div { border-bottom: 1px solid #e4e9ef; padding-bottom: .45rem; }
    dt { font-weight: 600; font-size: .85rem; color: #4a5663; }
    dd { margin: .15rem 0 0; overflow-wrap: anywhere; }
    section { margin-top: 1rem; }
    h3 { margin: .75rem 0 .3rem; font-size: .95rem; }
    .description { white-space: pre-wrap; overflow-wrap: anywhere; }
    .chips { display: flex; flex-wrap: wrap; gap: .5rem; list-style: none; padding: 0; }
    .chips li { border: 1px solid #d9e0e7; border-radius: 999px; padding: .2rem .6rem; }
    .notes { list-style: none; padding: 0; display: grid; gap: .6rem; }
    .notes li { border: 1px solid #e4e9ef; border-radius: .35rem; padding: .6rem; }
    .note-body { white-space: pre-wrap; overflow-wrap: anywhere; margin: 0 0 .3rem; }
    .note-form { display: grid; gap: .4rem; margin-top: .75rem; }
    .note-form label { font-weight: 600; }
    .note-form textarea { font: inherit; padding: .5rem; width: 100%; box-sizing: border-box; }
    .history-list { display: grid; gap: .5rem; padding-left: 1.2rem; margin: .5rem 0 0; }
    .history-list li { display: grid; gap: .15rem; }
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
export class ApplicationDetailPage {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  private readonly dialogPanel = viewChild<ElementRef<HTMLElement>>('dialogPanel');
  private readonly applicationId = this.readId();
  protected readonly detail = signal<StaffApplicationDetail | null>(null);
  protected readonly loading = signal(true);
  protected readonly working = signal(false);
  protected readonly downloading = signal(false);
  protected readonly error = signal('');
  protected readonly message = signal('');
  protected readonly downloadError = signal('');
  protected readonly notes = signal<ApplicationNote[]>([]);
  protected readonly notesLoading = signal(false);
  protected readonly notesError = signal('');
  protected readonly noteWorking = signal(false);
  protected readonly noteError = signal('');
  protected readonly history = signal<ApplicationHistoryEntryInternal[]>([]);
  protected readonly historyLoading = signal(false);
  protected readonly historyError = signal('');
  protected readonly dialog = signal<DialogState | null>(null);
  protected readonly dialogError = signal('');
  protected dialogReason = '';
  protected noteBody = '';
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
    this.http.get<StaffApplicationDetail>(`/api/v1/applications/${this.applicationId}`, {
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
        this.loadNotes();
        this.loadHistory();
      },
      error: failure => this.error.set(
        applicationProblem(failure, 'Could not load the application.').detail,
      ),
    });
  }

  protected reload(): void {
    this.message.set('');
    this.error.set('');
    this.downloadError.set('');
    this.load();
  }

  protected hasActions(app: StaffApplicationDetail): boolean {
    return (
      app.actions.canScreen ||
      app.actions.canShortlist ||
      app.actions.canReject ||
      app.actions.canSelect
    );
  }

  protected loadNotes(): void {
    if (!this.applicationId) return;
    this.notesLoading.set(true);
    this.notesError.set('');
    this.http.get<ApplicationNote[]>(`/api/v1/applications/${this.applicationId}/notes`).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.notesLoading.set(false)),
    ).subscribe({
      next: notes => this.notes.set(notes),
      error: failure => this.notesError.set(
        applicationProblem(failure, 'Could not load internal notes.').detail,
      ),
    });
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
      next: result => this.history.set(result.internal ?? []),
      error: failure => this.historyError.set(
        applicationProblem(failure, 'Could not load status history.').detail,
      ),
    });
  }

  protected addNote(): void {
    if (this.noteWorking() || !this.applicationId) return;
    const body = this.noteBody.trim();
    if (!body) {
      this.noteError.set('Enter a note before saving.');
      return;
    }
    this.noteWorking.set(true);
    this.noteError.set('');
    this.http.post<ApplicationNote>(`/api/v1/applications/${this.applicationId}/notes`, { body }).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.noteWorking.set(false)),
    ).subscribe({
      next: () => {
        this.noteBody = '';
        this.loadNotes();
      },
      error: failure => this.noteError.set(
        applicationProblem(failure, 'The note could not be saved.').detail,
      ),
    });
  }

  protected downloadResume(app: StaffApplicationDetail): void {
    if (this.downloading()) return;
    this.downloadError.set('');
    this.downloading.set(true);
    this.http.get(`/api/v1/documents/${app.resume.documentId}/download`, {
      observe: 'response',
      responseType: 'blob',
    }).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.downloading.set(false)),
    ).subscribe({
      next: response => {
        if (!response.body) {
          this.downloadError.set('The downloaded file was empty.');
          return;
        }
        const objectUrl = URL.createObjectURL(response.body);
        const anchor = window.document.createElement('a');
        anchor.href = objectUrl;
        anchor.download = app.resume.originalName;
        anchor.click();
        URL.revokeObjectURL(objectUrl);
      },
      error: failure => {
        const problem = applicationProblem(failure, 'Could not download the resume.');
        this.downloadError.set(problem.status === 404
          ? 'This resume is not available for download.'
          : problem.detail);
      },
    });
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
        active.kind === 'reject'
          ? 'Enter a reason for rejecting this application.'
          : 'Enter a reason for selecting this candidate.',
      );
      return;
    }
    if (!this.applicationId || !this.etag) {
      this.dialogError.set('Reload the application before continuing.');
      return;
    }

    this.working.set(true);
    this.dialogError.set('');
    this.error.set('');
    this.message.set('');
    const headers = { 'If-Match': this.etag };
    const base = `/api/v1/applications/${this.applicationId}`;
    let request: Observable<HttpResponse<StaffApplicationDetail>>;
    if (active.kind === 'screen') {
      request = this.http.post<StaffApplicationDetail>(`${base}/screen`, {}, { observe: 'response', headers });
    } else if (active.reasonRequired) {
      request = this.http.post<StaffApplicationDetail>(`${base}/${active.kind}`, { reason }, {
        observe: 'response',
        headers,
      });
    } else {
      request = this.http.post<StaffApplicationDetail>(
        `${base}/${active.kind}`,
        reason ? { reason } : {},
        { observe: 'response', headers },
      );
    }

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
        this.loadHistory();
      },
      error: failure => {
        const problem = applicationProblem(failure, 'The action could not be completed.');
        if (problem.status === 412 || problem.status === 409) {
          this.dialog.set(null);
          this.dialogError.set('');
          this.dialogReason = '';
          this.error.set(problem.status === 412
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
