import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { PublicJobPage } from './public-job.models';

/**
 * Public careers home. Shows the latest published roles alongside the hero; a failure loading
 * the preview never blocks browsing to the full job search.
 */
@Component({
  selector: 'app-careers-home',
  imports: [RouterLink, DatePipe],
  template: `
    <div class="home">
      <section class="hero">
        <p class="eyebrow">HireFlow Careers</p>
        <h1>Build your career with HireFlow</h1>
        <p>
          Browse open roles, apply with your profile and resume, and follow every application
          through to your offer.
        </p>
        <a class="button" routerLink="/careers/jobs">View open jobs</a>
      </section>

      <section class="latest" aria-labelledby="latest-jobs-title">
        <div class="latest-head">
          <h2 id="latest-jobs-title">Latest open roles</h2>
          <a routerLink="/careers/jobs">See all jobs</a>
        </div>
        @if (loading()) {
          <p role="status">Loading latest roles…</p>
        } @else if (error()) {
          <p class="muted">{{ error() }} <a routerLink="/careers/jobs">View all open jobs</a>.</p>
        } @else if (result(); as page) {
          @if (!page.items.length) {
            <p class="muted">There are no open roles right now. Check back soon.</p>
          } @else {
            <ul class="preview-list">
              @for (job of page.items; track job.jobId) {
                <li class="preview-card">
                  <h3><a [routerLink]="['/careers/jobs', job.slug]">{{ job.title }}</a></h3>
                  <p class="muted">
                    {{ job.locationName }} · {{ job.workModeName }} · Apply by
                    <time [attr.datetime]="job.deadlineUtc">{{ job.deadlineUtc | date: 'mediumDate' }}</time>
                  </p>
                </li>
              }
            </ul>
          }
        }
      </section>
    </div>
  `,
  styles: `
    .home { display: grid; gap: 2rem; max-width: 64rem; }
    .eyebrow { margin: 0 0 .35rem; text-transform: uppercase; letter-spacing: .06em; font-size: .78rem;
      font-weight: 700; color: #1f4e79; }
    .latest { display: grid; gap: .75rem; }
    .latest-head { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between;
      gap: .5rem; }
    .latest-head h2 { margin: 0; font-size: 1.3rem; }
    .preview-list { list-style: none; margin: 0; padding: 0; display: grid;
      grid-template-columns: repeat(auto-fit, minmax(15rem, 1fr)); gap: .9rem; }
    .preview-card { padding: 1rem; border-radius: .5rem; background: #fff;
      box-shadow: 0 1px 3px rgb(16 42 67 / 15%); }
    .preview-card h3 { margin: 0 0 .3rem; font-size: 1.05rem; }
    .preview-card p { margin: 0; overflow-wrap: anywhere; }
    @media (max-width: 480px) {
      .preview-card { padding: .85rem; }
    }
  `,
})
export class CareersHome {
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly result = signal<PublicJobPage | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal('');

  constructor() {
    this.http.get<PublicJobPage>('/api/v1/public/jobs', {
      params: { page: 1, pageSize: 3, sort: 'publishedAtUtc', direction: 'desc' },
    }).pipe(
      takeUntilDestroyed(this.destroyRef),
    ).subscribe({
      next: page => {
        this.result.set(page);
        this.loading.set(false);
      },
      error: () => {
        this.error.set('Latest roles could not be loaded.');
        this.loading.set(false);
      },
    });
  }
}
