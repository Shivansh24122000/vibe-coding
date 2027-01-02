import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import {
  CandidateApplicationPage,
  applicationProblem,
} from '../applications/application.models';

/**
 * Candidate application history list (FR-08). Uses the public-safe candidate projection:
 * internal workflow states, confidential reasons and notes are never returned by the API.
 */
@Component({
  selector: 'app-candidate-applications',
  imports: [RouterLink, DatePipe],
  template: `
    <section class="card" aria-labelledby="my-applications-title">
      <div class="heading">
        <div>
          <h1 id="my-applications-title">My applications</h1>
          <p class="muted">Track the roles you have applied for and their current progress.</p>
        </div>
        <a class="button-link" routerLink="/careers/jobs">Browse open jobs</a>
      </div>

      @if (loading()) {
        <p role="status">Loading your applications…</p>
      } @else if (error()) {
        <p role="alert">{{ error() }}</p>
        <button type="button" (click)="load(result()?.page ?? 1)">Retry</button>
      } @else if (result(); as page) {
        @if (!page.items.length) {
          <p>You have not applied to any jobs yet.</p>
          <a class="button-link" routerLink="/careers/jobs">Find a role</a>
        } @else {
          <div class="table-wrap">
            <table>
              <caption>{{ page.totalRecords }} {{ page.totalRecords === 1 ? 'application' : 'applications' }}</caption>
              <thead>
                <tr>
                  <th scope="col">Application</th>
                  <th scope="col">Job</th>
                  <th scope="col">Status</th>
                  <th scope="col">Applied</th>
                  <th scope="col"><span class="visually-hidden">Actions</span></th>
                </tr>
              </thead>
              <tbody>
                @for (item of page.items; track item.applicationId) {
                  <tr>
                    <td><a [routerLink]="['/candidate/applications', item.applicationId]">{{ item.applicationNo }}</a></td>
                    <td>
                      @if (item.jobSlug) {
                        <a [routerLink]="['/careers/jobs', item.jobSlug]">{{ item.jobTitle }}</a>
                      } @else {
                        {{ item.jobTitle }}
                      }
                    </td>
                    <td><span class="status" [attr.data-status]="item.status">{{ item.status }}</span></td>
                    <td><time [attr.datetime]="item.appliedAtUtc">{{ item.appliedAtUtc | date: 'medium' }}</time></td>
                    <td class="actions-cell">
                      <a [routerLink]="['/candidate/applications', item.applicationId]">View details</a>
                      @if (item.canWithdraw) {
                        <span class="muted">Withdraw available from details</span>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          @if (page.totalPages > 1) {
            <nav class="pager" aria-label="Application pages">
              <button type="button" [disabled]="loading() || page.page <= 1" (click)="load(page.page - 1)">
                Previous
              </button>
              <span>Page {{ page.page }} of {{ page.totalPages }}</span>
              <button type="button" [disabled]="loading() || page.page >= page.totalPages"
                (click)="load(page.page + 1)">
                Next
              </button>
            </nav>
          }
        }
      }
    </section>
  `,
  styles: `
    .heading { display: flex; flex-wrap: wrap; align-items: flex-start; justify-content: space-between;
      gap: .75rem; }
    .heading h1 { margin: 0 0 .3rem; }
    .heading p { margin: 0; }
    .button-link { display: inline-block; padding: .5rem .8rem; border: 1px solid #1f4e79; border-radius: .25rem;
      color: #1f4e79; text-decoration: none; }
    .table-wrap { overflow-x: auto; margin-top: .9rem; }
    table { border-collapse: collapse; width: 100%; text-align: left; }
    caption { text-align: left; margin-bottom: .45rem; }
    th, td { padding: .6rem .7rem .6rem 0; border-bottom: 1px solid #d9e0e7; vertical-align: top; }
    .status { display: inline-block; padding: .2rem .55rem; border-radius: 999px; background: #e8eef5;
      font-weight: 600; }
    .actions-cell { display: grid; gap: .25rem; min-width: 9rem; }
    .pager { display: flex; flex-wrap: wrap; align-items: center; gap: .75rem; margin-top: .75rem; }
    .visually-hidden { position: absolute; width: 1px; height: 1px; overflow: hidden; clip: rect(0 0 0 0);
      white-space: nowrap; }
  `,
})
export class CandidateApplicationsPage {
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly result = signal<CandidateApplicationPage | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal('');

  constructor() {
    this.load(1);
  }

  protected load(page: number): void {
    if (this.loading()) return;
    this.loading.set(true);
    this.error.set('');
    this.http.get<CandidateApplicationPage>('/api/v1/applications/me', {
      params: { page, pageSize: 20, sort: 'appliedAtUtc', direction: 'desc' },
    }).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.loading.set(false)),
    ).subscribe({
      next: pageResult => this.result.set(pageResult),
      error: failure => this.error.set(
        applicationProblem(failure, 'Could not load your applications.').detail,
      ),
    });
  }
}
