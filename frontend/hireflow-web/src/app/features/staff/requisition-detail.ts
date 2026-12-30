import { DatePipe, DecimalPipe } from '@angular/common';
import { HttpClient, HttpResponse } from '@angular/common/http';
import { Component, DestroyRef, ElementRef, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Observable, finalize } from 'rxjs';
import {
  RequisitionDetail,
  RequisitionHistoryItem,
  RequisitionHistoryResponse,
  requisitionProblem,
} from './requisition.models';

type DialogKind = 'submit' | 'approve' | 'return' | 'reject' | 'cancel';

interface DialogState {
  kind: DialogKind;
  title: string;
  description: string;
  reasonLabel: string;
  reasonRequired: boolean;
  confirmLabel: string;
}

const DIALOGS: Record<DialogKind, DialogState> = {
  submit: {
    kind: 'submit',
    title: 'Submit requisition?',
    description: 'Once submitted, the requisition cannot be edited unless HR returns it.',
    reasonLabel: '',
    reasonRequired: false,
    confirmLabel: 'Submit for approval',
  },
  approve: {
    kind: 'approve',
    title: 'Approve requisition?',
    description: 'Approved requisitions are immutable in MVP. An optional comment is recorded in history.',
    reasonLabel: 'Approval comment (optional)',
    reasonRequired: false,
    confirmLabel: 'Approve requisition',
  },
  return: {
    kind: 'return',
    title: 'Return requisition to manager?',
    description: 'The manager can edit and resubmit the requisition. A reason is required.',
    reasonLabel: 'Reason for returning',
    reasonRequired: true,
    confirmLabel: 'Return requisition',
  },
  reject: {
    kind: 'reject',
    title: 'Reject requisition?',
    description: 'Rejecting is terminal. A reason is required.',
    reasonLabel: 'Reason for rejecting',
    reasonRequired: true,
    confirmLabel: 'Reject requisition',
  },
  cancel: {
    kind: 'cancel',
    title: 'Cancel requisition?',
    description: 'Cancelling is terminal. A reason is required.',
    reasonLabel: 'Reason for cancelling',
    reasonRequired: true,
    confirmLabel: 'Cancel requisition',
  },
};

const SUCCESS_MESSAGES: Record<DialogKind, string> = {
  submit: 'Requisition submitted for review.',
  approve: 'Requisition approved.',
  return: 'Requisition returned to the manager.',
  reject: 'Requisition rejected.',
  cancel: 'Requisition cancelled.',
};

@Component({
  selector: 'app-requisition-detail',
  imports: [FormsModule, RouterLink, DatePipe, DecimalPipe],
  template: `
    <section class="card" aria-labelledby="requisition-title">
      @if (loading()) {
        <p role="status">Loading requisition…</p>
      } @else if (error() && !detail()) {
        <p role="alert">{{ error() }}</p>
        <button type="button" (click)="reload()">Reload requisition</button>
      } @else if (detail(); as req) {
        <a routerLink="/staff/requisitions">Back to requisitions</a>
        <header class="heading">
          <h1 id="requisition-title">Requisition {{ req.requestNo }}</h1>
          <span class="status" [attr.data-status]="req.status">{{ req.status }}</span>
        </header>

        @if (message()) { <p role="status">{{ message() }}</p> }
        @if (error()) {
          <p role="alert">{{ error() }}</p>
          <button type="button" [disabled]="working()" (click)="reload()">Reload requisition</button>
        }

        <div class="actions" aria-label="Requisition actions">
          @if (req.actions.canEdit) {
            <a class="button-link" [routerLink]="['/staff/requisitions', req.requisitionId, 'edit']">
              Edit requisition
            </a>
          }
          @if (req.actions.canSubmit) {
            <button type="button" [disabled]="working()" (click)="openDialog('submit')">Submit for approval</button>
          }
          @if (req.actions.canReview) {
            <button type="button" [disabled]="working()" (click)="openDialog('approve')">Approve</button>
            <button type="button" [disabled]="working()" (click)="openDialog('return')">Return</button>
            <button type="button" [disabled]="working()" (click)="openDialog('reject')">Reject</button>
          }
          @if (req.actions.canCancel) {
            <button type="button" [disabled]="working()" (click)="openDialog('cancel')">Cancel requisition</button>
          }
        </div>

        <dl class="details">
          <div><dt>Department</dt><dd>{{ req.departmentName }}</dd></div>
          <div><dt>Designation</dt><dd>{{ req.designationName }}</dd></div>
          <div><dt>Employment type</dt><dd>{{ req.employmentTypeName }}</dd></div>
          <div><dt>Requested by</dt><dd>{{ req.requestedByName }}</dd></div>
          <div><dt>Vacancies</dt><dd>{{ req.vacancyCount }}</dd></div>
          <div><dt>Experience</dt><dd>{{ req.minExperienceMonths }}–{{ req.maxExperienceMonths }} months</dd></div>
          <div>
            <dt>Salary range</dt>
            <dd>{{ req.salaryMin | number: '1.0-2' }} – {{ req.salaryMax | number: '1.0-2' }} {{ req.currency }}</dd>
          </div>
          <div><dt>Priority</dt><dd>{{ req.priority }}</dd></div>
          <div><dt>Expected joining date</dt><dd>{{ req.expectedJoiningDate }}</dd></div>
          <div><dt>Request version</dt><dd>{{ req.requestVersion }}</dd></div>
          <div><dt>Created</dt><dd><time [attr.datetime]="req.createdAtUtc">{{ req.createdAtUtc | date: 'medium' }}</time></dd></div>
          @if (req.submittedAtUtc) {
            <div><dt>Submitted</dt><dd><time [attr.datetime]="req.submittedAtUtc">{{ req.submittedAtUtc | date: 'medium' }}</time></dd></div>
          }
          @if (req.approvedAtUtc) {
            <div><dt>Approved</dt><dd><time [attr.datetime]="req.approvedAtUtc">{{ req.approvedAtUtc | date: 'medium' }}</time></dd></div>
          }
        </dl>

        <section aria-labelledby="requisition-reason-title">
          <h2 id="requisition-reason-title">Justification</h2>
          <p>{{ req.reason }}</p>
        </section>

        <section aria-labelledby="requisition-skills-title">
          <h2 id="requisition-skills-title">Required skills</h2>
          <ul class="skills">
            @for (skill of req.skills; track skill.skillId) {
              <li>{{ skill.name }}</li>
            }
          </ul>
        </section>

        <section aria-labelledby="requisition-history-title">
          <h2 id="requisition-history-title">Review history</h2>
          @if (historyError()) {
            <p role="alert">{{ historyError() }}</p>
            <button type="button" [disabled]="historyLoading()" (click)="loadHistory()">Retry history</button>
          } @else if (historyLoading()) {
            <p role="status">Loading history…</p>
          } @else if (!history().length) {
            <p>No workflow history yet.</p>
          } @else {
            <div class="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th scope="col">Decision</th>
                    <th scope="col">Reason</th>
                    <th scope="col">Actor</th>
                    <th scope="col">Time</th>
                  </tr>
                </thead>
                <tbody>
                  @for (item of history(); track item.approvalId) {
                    <tr>
                      <td>{{ item.decision }}</td>
                      <td>{{ item.reason || '—' }}</td>
                      <td>{{ item.actorName || item.actorUserId }}</td>
                      <td><time [attr.datetime]="item.actedAtUtc">{{ item.actedAtUtc | date: 'medium' }}</time></td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          }
        </section>
      }

      @if (dialog(); as active) {
        <div class="modal-backdrop" (click)="closeDialog()">
          <section #dialogPanel class="modal" role="dialog" aria-modal="true"
            aria-labelledby="requisition-dialog-title" tabindex="-1"
            (click)="$event.stopPropagation()" (keydown.escape)="closeDialog()">
            <h2 id="requisition-dialog-title">{{ active.title }}</h2>
            <p>{{ active.description }}</p>
            @if (active.reasonLabel) {
              <label for="requisition-dialog-reason">
                {{ active.reasonLabel }} @if (active.reasonRequired) { <span aria-hidden="true">*</span> }
              </label>
              <textarea id="requisition-dialog-reason" name="dialogReason" rows="4" maxlength="1000"
                [(ngModel)]="dialogReason" [required]="active.reasonRequired"
                [attr.aria-invalid]="dialogError() ? 'true' : null"
                [attr.aria-describedby]="dialogError() ? 'requisition-dialog-error' : null"></textarea>
            }
            @if (dialogError()) {
              <p id="requisition-dialog-error" role="alert">{{ dialogError() }}</p>
            }
            <div class="dialog-actions">
              <button type="button" [disabled]="working()" (click)="confirmDialog()">
                {{ active.confirmLabel }}
              </button>
              <button type="button" [disabled]="working()" (click)="closeDialog()">Dismiss</button>
            </div>
          </section>
        </div>
      }
    </section>
  `,
  styles: `
    .heading { display: flex; flex-wrap: wrap; align-items: center; gap: .75rem; margin-top: .5rem; }
    .status { display: inline-block; padding: .2rem .55rem; border-radius: 999px; background: #e8eef5;
      font-weight: 600; }
    .actions { display: flex; flex-wrap: wrap; gap: .55rem; margin: .9rem 0 1rem; }
    .button-link { display: inline-block; padding: .48rem .75rem; border: 1px solid #1f4e79; border-radius: .25rem;
      color: #1f4e79; text-decoration: none; }
    .details { display: grid; grid-template-columns: repeat(auto-fit, minmax(14rem, 1fr)); gap: .65rem 1rem; }
    .details > div { border-bottom: 1px solid #e4e9ef; padding-bottom: .45rem; }
    dt { font-weight: 600; font-size: .85rem; color: #4a5663; }
    dd { margin: .15rem 0 0; }
    .skills { display: flex; flex-wrap: wrap; gap: .5rem; list-style: none; padding: 0; }
    .skills li { border: 1px solid #d9e0e7; border-radius: 999px; padding: .2rem .6rem; }
    .table-wrap { overflow-x: auto; }
    table { border-collapse: collapse; width: 100%; text-align: left; }
    th, td { padding: .55rem .7rem .55rem 0; border-bottom: 1px solid #d9e0e7; vertical-align: top; }
    .modal-backdrop { position: fixed; inset: 0; background: rgba(15, 23, 42, .45); display: grid;
      place-items: center; padding: 1rem; z-index: 20; }
    .modal { background: #fff; border-radius: .4rem; padding: 1rem; width: min(100%, 30rem);
      display: grid; gap: .55rem; box-shadow: 0 12px 32px rgba(15, 23, 42, .25); }
    .modal textarea { font: inherit; padding: .5rem; width: 100%; box-sizing: border-box; }
    .modal label { font-weight: 600; }
    .dialog-actions { display: flex; flex-wrap: wrap; gap: .6rem; justify-content: flex-end; }
  `,
})
export class RequisitionDetailPage {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  private readonly dialogPanel = viewChild<ElementRef<HTMLElement>>('dialogPanel');
  private readonly requisitionId = this.readId();
  protected readonly detail = signal<RequisitionDetail | null>(null);
  protected readonly history = signal<RequisitionHistoryItem[]>([]);
  protected readonly loading = signal(true);
  protected readonly historyLoading = signal(false);
  protected readonly working = signal(false);
  protected readonly error = signal('');
  protected readonly historyError = signal('');
  protected readonly message = signal('');
  protected readonly dialog = signal<DialogState | null>(null);
  protected readonly dialogError = signal('');
  protected dialogReason = '';
  private etag = '';

  constructor() {
    this.load();
  }

  protected load(): void {
    if (!this.requisitionId) {
      this.loading.set(false);
      this.error.set('Requisition not found.');
      return;
    }
    this.loading.set(true);
    this.error.set('');
    this.http.get<RequisitionDetail>(`/api/v1/requisitions/${this.requisitionId}`, { observe: 'response' }).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.loading.set(false)),
    ).subscribe({
      next: response => {
        if (!response.body) {
          this.error.set('Requisition not found.');
          return;
        }
        this.detail.set(response.body);
        this.etag = response.headers.get('ETag') ?? '';
        this.loadHistory();
      },
      error: failure => this.error.set(
        requisitionProblem(failure, 'Could not load the requisition.').detail,
      ),
    });
  }

  protected reload(): void {
    this.message.set('');
    this.error.set('');
    this.load();
  }

  protected loadHistory(): void {
    if (!this.requisitionId) return;
    this.historyLoading.set(true);
    this.historyError.set('');
    this.http.get<RequisitionHistoryResponse>(`/api/v1/requisitions/${this.requisitionId}/history`).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.historyLoading.set(false)),
    ).subscribe({
      next: response => this.history.set(response.items),
      error: failure => this.historyError.set(
        requisitionProblem(failure, 'Could not load the requisition history.').detail,
      ),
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
      this.dialogError.set(active.kind === 'cancel'
        ? 'Enter a reason for cancelling.'
        : active.kind === 'return'
          ? 'Enter a reason for returning.'
          : 'Enter a reason for rejecting.');
      return;
    }
    if (!this.requisitionId || !this.etag) {
      this.dialogError.set('Reload the requisition before continuing.');
      return;
    }

    this.working.set(true);
    this.dialogError.set('');
    this.error.set('');
    this.message.set('');
    const headers = { 'If-Match': this.etag };
    const base = `/api/v1/requisitions/${this.requisitionId}`;
    const request: Observable<HttpResponse<RequisitionDetail>> =
      active.kind === 'submit'
        ? this.http.post<RequisitionDetail>(`${base}/submit`, null, { observe: 'response', headers })
        : active.kind === 'approve'
          ? this.http.post<RequisitionDetail>(`${base}/approve`, { comment: reason || null }, {
              observe: 'response', headers,
            })
          : this.http.post<RequisitionDetail>(`${base}/${active.kind}`, { reason }, {
              observe: 'response', headers,
            });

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
        const problem = requisitionProblem(failure, 'The action could not be completed.');
        if (problem.status === 412 || problem.status === 409) {
          this.dialog.set(null);
          this.error.set(problem.status === 412
            ? 'This requisition changed. Reload it before trying again.'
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
