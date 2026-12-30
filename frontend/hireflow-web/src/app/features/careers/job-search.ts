import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import {
  PublicJobFilters,
  PublicJobPage,
  publicJobProblem,
} from './public-job.models';

const EMPTY_FILTERS: PublicJobFilters = { locations: [], workModes: [], skills: [] };
const PAGE_SIZE = 10;

/**
 * Anonymous career portal job search (FR-05). The public API only ever returns accepting
 * (Published and unexpired) jobs; held, cancelled, closed and expired jobs never appear here.
 */
@Component({
  selector: 'app-job-search',
  imports: [FormsModule, RouterLink, DatePipe],
  template: `
    <section class="listing" aria-labelledby="open-jobs-title">
      <header class="intro">
        <p class="eyebrow">Careers at HireFlow</p>
        <h1 id="open-jobs-title">Open jobs</h1>
        <p class="muted">Search published roles by title, location or skill.</p>
      </header>

      <form class="filters" (ngSubmit)="search()" aria-label="Job search filters">
        <div class="field search-field">
          <label for="job-search-term">Search</label>
          <input id="job-search-term" name="search" type="search" maxlength="150"
            [(ngModel)]="searchInput" placeholder="Title, location or skill" />
        </div>
        <div class="field">
          <label for="job-search-location">Location</label>
          <select id="job-search-location" name="locationId" [ngModel]="locationFilter"
            (ngModelChange)="changeFilter('location', $event)">
            <option value="">All locations</option>
            @for (location of filters().locations; track location.id) {
              <option [ngValue]="location.id">{{ location.name }}</option>
            }
          </select>
        </div>
        <div class="field">
          <label for="job-search-work-mode">Work mode</label>
          <select id="job-search-work-mode" name="workModeId" [ngModel]="workModeFilter"
            (ngModelChange)="changeFilter('workMode', $event)">
            <option value="">All work modes</option>
            @for (workMode of filters().workModes; track workMode.id) {
              <option [ngValue]="workMode.id">{{ workMode.name }}</option>
            }
          </select>
        </div>
        <div class="field">
          <label for="job-search-skill">Skill</label>
          <select id="job-search-skill" name="skillId" [ngModel]="skillFilter"
            (ngModelChange)="changeFilter('skill', $event)">
            <option value="">All skills</option>
            @for (skill of filters().skills; track skill.id) {
              <option [ngValue]="skill.id">{{ skill.name }}</option>
            }
          </select>
        </div>
        <div class="field">
          <label for="job-search-sort">Sort</label>
          <select id="job-search-sort" name="sort" [ngModel]="sortValue"
            (ngModelChange)="changeSort($event)">
            <option value="publishedAtUtc:desc">Newest first</option>
            <option value="deadlineUtc:asc">Deadline soonest</option>
            <option value="title:asc">Title A–Z</option>
          </select>
        </div>
        <div class="filter-actions">
          <button type="submit" [disabled]="loading()">Search</button>
          <button type="button" class="secondary" [disabled]="loading()" (click)="clearFilters()">
            Clear
          </button>
        </div>
      </form>

      @if (loading()) {
        <p role="status">Loading open jobs…</p>
      } @else if (error()) {
        <div class="error-banner" role="alert">
          <p>{{ error() }}</p>
          <button type="button" (click)="load(result()?.page ?? 1)">Try again</button>
        </div>
      } @else if (result(); as page) {
        <p class="summary" role="status">
          {{ page.totalRecords }} {{ page.totalRecords === 1 ? 'open job' : 'open jobs' }}
        </p>
        @if (!page.items.length) {
          <p class="empty">No open jobs match your search. Try a different title, location or skill.</p>
        } @else {
          <ul class="job-list">
            @for (job of page.items; track job.jobId) {
              <li class="job-card">
                <h2>
                  <a [routerLink]="['/careers/jobs', job.slug]">{{ job.title }}</a>
                </h2>
                <p class="meta">
                  {{ job.locationName }} · {{ job.workModeName }} ·
                  {{ job.allocatedVacancies }}
                  {{ job.allocatedVacancies === 1 ? 'vacancy' : 'vacancies' }}
                </p>
                <p class="meta">
                  Experience {{ job.minExperienceMonths }}–{{ job.maxExperienceMonths }} months ·
                  Apply by <time [attr.datetime]="job.deadlineUtc">{{ job.deadlineUtc | date: 'mediumDate' }}</time>
                </p>
                @if (job.skills.length) {
                  <ul class="skills" aria-label="Skills">
                    @for (skill of job.skills; track skill.skillId) {
                      <li>{{ skill.name }}</li>
                    }
                  </ul>
                }
                <a class="details-link" [routerLink]="['/careers/jobs', job.slug]"
                  [attr.aria-label]="'View details for ' + job.title">View job details</a>
              </li>
            }
          </ul>
          @if (page.totalPages > 1) {
            <nav class="pager" aria-label="Job pages">
              <button type="button" [disabled]="loading() || page.page <= 1" (click)="load(page.page - 1)">
                Previous
              </button>
              <span aria-live="polite">Page {{ page.page }} of {{ page.totalPages }}</span>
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
    .listing { max-width: 64rem; display: grid; gap: 1rem; }
    .intro { display: grid; gap: .25rem; }
    .intro h1 { margin: 0; font-size: clamp(1.6rem, 4vw, 2.25rem); }
    .eyebrow { margin: 0; text-transform: uppercase; letter-spacing: .06em; font-size: .78rem;
      font-weight: 700; color: #1f4e79; }
    .filters { display: grid; grid-template-columns: repeat(auto-fit, minmax(11rem, 1fr)); gap: .75rem;
      padding: 1rem; border-radius: .5rem; background: #fff; box-shadow: 0 1px 3px rgb(16 42 67 / 15%); }
    .field { display: grid; gap: .25rem; align-content: start; }
    .field label { font-weight: 600; font-size: .875rem; }
    .field input, .field select { font: inherit; padding: .5rem; width: 100%; box-sizing: border-box;
      border: 1px solid #a0aec0; border-radius: .3rem; background: #fff; }
    .search-field { grid-column: 1 / -1; }
    .filter-actions { display: flex; flex-wrap: wrap; align-items: center; gap: .5rem; grid-column: 1 / -1; }
    .filter-actions button { margin-top: 0; }
    button.secondary { background: #e2e8f0; color: #102a43; }
    .summary { margin: 0; color: #4a5568; }
    .empty { padding: 1rem; border-radius: .5rem; background: #fff; }
    .job-list { list-style: none; margin: 0; padding: 0; display: grid; gap: .9rem; }
    .job-card { padding: 1.1rem; border-radius: .5rem; background: #fff; box-shadow: 0 1px 3px rgb(16 42 67 / 15%); }
    .job-card h2 { margin: 0 0 .35rem; font-size: 1.2rem; }
    .meta { margin: .15rem 0; color: #4a5568; overflow-wrap: anywhere; }
    .skills { list-style: none; display: flex; flex-wrap: wrap; gap: .4rem; padding: 0; margin: .55rem 0; }
    .skills li { border: 1px solid #d9e0e7; border-radius: 999px; padding: .15rem .55rem; font-size: .85rem; }
    .details-link { display: inline-block; margin-top: .35rem; font-weight: 600; }
    .pager { display: flex; flex-wrap: wrap; align-items: center; gap: .75rem; margin-top: .25rem; }
    .pager button { margin-top: 0; }
    @media (max-width: 480px) {
      .job-card { padding: .9rem; }
      .filters { padding: .8rem; }
    }
  `,
})
export class JobSearch {
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly filters = signal<PublicJobFilters>(EMPTY_FILTERS);
  protected readonly result = signal<PublicJobPage | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected searchInput = '';
  protected locationFilter: number | null = null;
  protected workModeFilter: number | null = null;
  protected skillFilter: number | null = null;
  protected sortValue = 'publishedAtUtc:desc';
  private searchTerm = '';

  constructor() {
    this.loadFilters();
    this.load(1);
  }

  protected search(): void {
    this.searchTerm = this.searchInput.trim();
    this.load(1);
  }

  protected changeFilter(kind: 'location' | 'workMode' | 'skill', value: number | null): void {
    if (kind === 'location') this.locationFilter = value;
    if (kind === 'workMode') this.workModeFilter = value;
    if (kind === 'skill') this.skillFilter = value;
    this.load(1);
  }

  protected changeSort(value: string): void {
    this.sortValue = value;
    this.load(1);
  }

  protected clearFilters(): void {
    this.searchInput = '';
    this.searchTerm = '';
    this.locationFilter = null;
    this.workModeFilter = null;
    this.skillFilter = null;
    this.sortValue = 'publishedAtUtc:desc';
    this.load(1);
  }

  protected load(page: number): void {
    if (this.loading()) return;
    this.loading.set(true);
    this.error.set('');
    const [sort, direction] = this.sortValue.split(':');
    const params: Record<string, string | number> = { page, pageSize: PAGE_SIZE, sort, direction };
    if (this.searchTerm) params['search'] = this.searchTerm;
    if (this.locationFilter !== null) params['locationId'] = this.locationFilter;
    if (this.workModeFilter !== null) params['workModeId'] = this.workModeFilter;
    if (this.skillFilter !== null) params['skillId'] = this.skillFilter;

    this.http.get<PublicJobPage>('/api/v1/public/jobs', { params }).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.loading.set(false)),
    ).subscribe({
      next: pageResult => this.result.set(pageResult),
      error: failure =>
        this.error.set(publicJobProblem(failure, 'Could not load open jobs.').detail),
    });
  }

  private loadFilters(): void {
    this.http.get<PublicJobFilters>('/api/v1/public/jobs/filters').pipe(
      takeUntilDestroyed(this.destroyRef),
    ).subscribe({
      next: filters => this.filters.set(filters),
      error: () => this.filters.set(EMPTY_FILTERS),
    });
  }
}
