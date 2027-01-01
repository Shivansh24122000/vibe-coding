import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { finalize } from 'rxjs';
import { ApiProblem } from '../../core/auth/api-problem';

interface Education { degree: string; institution: string; passingYear: number | null; }
interface Experience { company: string; designation: string; startDate: string; endDate: string | null; }
interface Skill { skillId: number; name: string; }
interface Profile {
  fullName: string;
  phone: string | null;
  location: string | null;
  currentDesignation: string | null;
  experienceMonths: number;
  expectedSalary: number | null;
  currency: string | null;
  noticeDays: number | null;
  portfolioUrl: string | null;
  linkedInUrl: string | null;
  education: Education[];
  experience: Experience[];
  skills: Skill[];
}
interface SkillPage { items: { id: number; name: string }[]; page: number; totalPages: number; }
interface CandidateDocument {
  documentId: number;
  versionNo: number;
  originalName: string;
  contentType: string;
  byteSize: number;
  sha256: string;
  scanStatus: string;
  uploadedAtUtc: string;
}

@Component({
  selector: 'app-candidate-profile',
  imports: [FormsModule],
  template: `
    <section class="card">
      <h1>My profile</h1>
      @if (error()) { <p role="alert">{{ error() }}</p> }
      @if (saved()) { <p role="status">Profile saved.</p> }
      @if (loading()) { <p role="status">Loading your profile…</p> }
      @else if (profile(); as value) {
        <form #form="ngForm" (ngSubmit)="save(value)">
          <fieldset [disabled]="saving()">
            <legend>Profile details</legend>
            <div class="fields">
              <label>Full name <input name="name" required maxlength="150" [(ngModel)]="value.fullName" /></label>
              <label>Phone <input name="phone" type="tel" maxlength="40" [(ngModel)]="value.phone" /></label>
              <label>Location <input name="location" maxlength="150" [(ngModel)]="value.location" /></label>
              <label>Current designation <input name="designation" maxlength="150" [(ngModel)]="value.currentDesignation" /></label>
              <label>Experience in months <input name="months" type="number" required min="0" max="720" step="1" [(ngModel)]="value.experienceMonths" /></label>
              <label>Notice period in days <input name="notice" type="number" min="0" max="365" step="1" [(ngModel)]="value.noticeDays" /></label>
              <label>Expected salary <input name="salary" type="number" min="0" [(ngModel)]="value.expectedSalary" /></label>
              <label>Salary currency <input name="currency" maxlength="3" [required]="value.expectedSalary !== null" [(ngModel)]="value.currency" /></label>
              <label>Portfolio URL <input name="portfolio" type="url" maxlength="500" [(ngModel)]="value.portfolioUrl" /></label>
              <label>LinkedIn URL <input name="linkedin" type="url" maxlength="500" [(ngModel)]="value.linkedInUrl" /></label>
            </div>
          </fieldset>
          <fieldset [disabled]="saving()">
            <legend>Education</legend>
            @for (item of value.education; track item; let index = $index) {
              <div class="fields row">
                <label>Degree <input [name]="'degree-' + index" required maxlength="150" [(ngModel)]="item.degree" /></label>
                <label>Institution <input [name]="'institution-' + index" required maxlength="150" [(ngModel)]="item.institution" /></label>
                <label>Passing year <input [name]="'year-' + index" type="number" min="1950" step="1" required [(ngModel)]="item.passingYear" /></label>
                <button type="button" (click)="value.education.splice(index, 1)">Remove education {{ index + 1 }}</button>
              </div>
            }
            <button type="button" [disabled]="value.education.length >= 20"
              (click)="value.education.push({degree: '', institution: '', passingYear: null})">Add education</button>
          </fieldset>
          <fieldset [disabled]="saving()">
            <legend>Employment</legend>
            @for (item of value.experience; track item; let index = $index) {
              <div class="fields row">
                <label>Company <input [name]="'company-' + index" required maxlength="150" [(ngModel)]="item.company" /></label>
                <label>Designation <input [name]="'experience-role-' + index" required maxlength="150" [(ngModel)]="item.designation" /></label>
                <label>Start date <input [name]="'start-' + index" type="date" required [(ngModel)]="item.startDate" /></label>
                <label>End date <input [name]="'end-' + index" type="date" [(ngModel)]="item.endDate" /></label>
                <button type="button" (click)="value.experience.splice(index, 1)">Remove employment {{ index + 1 }}</button>
              </div>
            }
            <button type="button" [disabled]="value.experience.length >= 30"
              (click)="value.experience.push({company: '', designation: '', startDate: '', endDate: null})">Add employment</button>
          </fieldset>
          <fieldset [disabled]="saving()">
            <legend>Skills</legend>
            @for (item of value.skills; track item.skillId; let index = $index) {
              <button type="button" (click)="value.skills.splice(index, 1)" [attr.aria-label]="'Remove ' + item.name">
                {{ item.name }} ×
              </button>
            }
            <div class="fields">
              <label>Available skills
                <select name="selectedSkill" [(ngModel)]="selectedSkill">
                  <option [ngValue]="null">Select a skill</option>
                  @for (item of options(); track item.skillId) {
                    <option [ngValue]="item.skillId" [disabled]="hasSkill(value, item.skillId)">{{ item.name }}</option>
                  }
                </select>
              </label>
              <button type="button" (click)="addSkill(value)"
                [disabled]="selectedSkill === null || value.skills.length >= 50">Add skill</button>
              @if (nextSkillPage() !== null) {
                <button type="button" (click)="loadSkills()" [disabled]="loadingSkills()">Load more skills</button>
              }
            </div>
            @if (skillError()) { <p role="alert">{{ skillError() }}</p> }
          </fieldset>
          <div class="actions">
            <button type="submit" [disabled]="form.invalid || saving() || !etag">Save profile</button>
            <button type="button" [disabled]="saving()" (click)="load()">Reload saved profile</button>
          </div>
        </form>
      } @else if (error()) {
        <button type="button" (click)="load()">Retry</button>
      }
    </section>

    <section class="card" aria-labelledby="resumes-heading">
      <h2 id="resumes-heading">Resumes</h2>
      <p>Upload a PDF resume (max 5 MB). Each upload becomes a new immutable version; only scanned, ready versions can be downloaded.</p>
      @if (documentsLoading()) { <p role="status">Loading your resumes…</p> }
      @else if (documents().length === 0) { <p>No resumes uploaded yet.</p> }
      @else {
        <ul class="documents">
          @for (doc of documents(); track doc.documentId) {
            <li>
              <div class="document-meta">
                <strong>Version {{ doc.versionNo }}</strong> — {{ doc.originalName }}
                <span>{{ formatBytes(doc.byteSize) }}, uploaded {{ doc.uploadedAtUtc }}</span>
                <span class="status" [attr.data-status]="doc.scanStatus">{{ statusLabel(doc.scanStatus) }}</span>
              </div>
              @if (doc.scanStatus === 'Ready') {
                <button type="button" (click)="download(doc)" [disabled]="downloadingId() === doc.documentId">
                  {{ downloadingId() === doc.documentId ? 'Downloading…' : 'Download version ' + doc.versionNo }}
                </button>
              }
            </li>
          }
        </ul>
      }
      @if (documentsError()) { <p role="alert">{{ documentsError() }}</p> }
      <form #uploadForm="ngForm" (ngSubmit)="upload(resumeInput)">
        <div class="fields">
          <label>Resume PDF (max 5 MB)
            <input #resumeInput type="file" name="resume" accept="application/pdf,.pdf"
              [disabled]="uploading()" (change)="onFileSelected($event)" />
          </label>
          <button type="submit" [disabled]="!selectedFile || uploading()">
            {{ uploading() ? 'Uploading…' : 'Upload resume' }}
          </button>
        </div>
      </form>
      @if (uploadMessage()) { <p role="status">{{ uploadMessage() }}</p> }
      @if (uploadError()) { <p role="alert">{{ uploadError() }}</p> }
    </section>
  `,
  styles: `
    fieldset { min-inline-size: 0; margin: 0 0 1rem; padding: .75rem; }
    .fields { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 14rem), 1fr)); gap: .65rem; align-items: end; }
    .row { margin-bottom: .8rem; }
    label { display: grid; gap: .25rem; min-width: 0; }
    input, select { box-sizing: border-box; width: 100%; min-width: 0; font: inherit; padding: .4rem; }
    .actions { display: flex; flex-wrap: wrap; gap: .5rem; }
    .documents { list-style: none; padding: 0; margin: 0 0 1rem; display: grid; gap: .6rem; }
    .documents li { display: flex; flex-wrap: wrap; gap: .5rem; align-items: center; justify-content: space-between; padding: .5rem; border: 1px solid #d4d8dd; border-radius: .35rem; }
    .document-meta { display: grid; gap: .15rem; min-width: 0; overflow-wrap: anywhere; }
    .status { font-weight: 600; }
  `,
})
export class CandidateProfilePage {
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  private readonly url = '/api/v1/candidates/me';
  protected readonly profile = signal<Profile | null>(null);
  protected readonly loading = signal(false);
  protected readonly saving = signal(false);
  protected readonly saved = signal(false);
  protected readonly error = signal('');
  protected readonly options = signal<Skill[]>([]);
  protected readonly loadingSkills = signal(false);
  protected readonly nextSkillPage = signal<number | null>(1);
  protected readonly skillError = signal('');

  protected readonly documents = signal<CandidateDocument[]>([]);
  protected readonly documentsLoading = signal(false);
  protected readonly documentsError = signal('');
  protected readonly uploading = signal(false);
  protected readonly uploadError = signal('');
  protected readonly uploadMessage = signal('');
  protected readonly downloadingId = signal<number | null>(null);
  protected selectedFile: File | null = null;
  protected selectedSkill: number | null = null;
  protected etag = '';

  constructor() {
    this.load();
    this.loadSkills();
    this.loadDocuments();
  }

  protected load(): void {
    this.error.set('');
    this.saved.set(false);
    this.loading.set(true);
    this.http.get<Profile>(this.url, { observe: 'response' }).pipe(
      takeUntilDestroyed(this.destroyRef), finalize(() => this.loading.set(false)),
    ).subscribe({
      next: response => { this.profile.set(response.body); this.etag = response.headers.get('ETag') ?? ''; },
      error: failure => this.error.set(this.describe(failure)),
    });
  }

  protected save(value: Profile): void {
    if (this.saving() || !this.etag) return;
    const { skills, ...profile } = value;
    const body = {
      ...profile,
      currency: value.expectedSalary === null ? null : value.currency,
      experience: value.experience.map(item => ({ ...item, endDate: item.endDate || null })),
      skillIds: skills.map(item => item.skillId),
    };
    this.error.set('');
    this.saved.set(false);
    this.saving.set(true);
    this.http.put<Profile>(this.url, body, { observe: 'response', headers: { 'If-Match': this.etag } }).pipe(
      takeUntilDestroyed(this.destroyRef), finalize(() => this.saving.set(false)),
    ).subscribe({
      next: response => {
        this.profile.set(response.body);
        this.etag = response.headers.get('ETag') ?? '';
        this.saved.set(true);
      },
      error: failure => {
        const problem = ApiProblem.fromHttpError(failure);
        if (problem.status === 412) {
          this.etag = '';
          this.error.set('This profile changed. Reload the saved profile before editing again.');
        } else {
          this.error.set(this.describe(problem));
        }
      },
    });
  }

  protected loadSkills(): void {
    const page = this.nextSkillPage();
    if (page === null || this.loadingSkills()) return;
    this.skillError.set('');
    this.loadingSkills.set(true);
    this.http.get<SkillPage>('/api/v1/masters/skills', { params: { page, pageSize: 50 } }).pipe(
      takeUntilDestroyed(this.destroyRef), finalize(() => this.loadingSkills.set(false)),
    ).subscribe({
      next: data => {
        const existing = new Set(this.options().map(item => item.skillId));
        this.options.update(items => [...items, ...data.items.filter(item => !existing.has(item.id))
          .map(item => ({ skillId: item.id, name: item.name }))]);
        this.nextSkillPage.set(data.page < data.totalPages ? data.page + 1 : null);
      },
      error: failure => this.skillError.set(this.describe(failure)),
    });
  }

  protected loadDocuments(): void {
    this.documentsError.set('');
    this.documentsLoading.set(true);
    this.http.get<CandidateDocument[]>(`${this.url}/documents`).pipe(
      takeUntilDestroyed(this.destroyRef), finalize(() => this.documentsLoading.set(false)),
    ).subscribe({
      next: documents => this.documents.set(documents),
      error: failure => this.documentsError.set(this.describe(failure)),
    });
  }

  protected onFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.selectedFile = input.files?.[0] ?? null;
    this.uploadMessage.set('');
    this.uploadError.set('');
  }

  protected upload(input: HTMLInputElement): void {
    const file = this.selectedFile;
    if (!file || this.uploading()) return;
    this.uploadMessage.set('');
    this.uploadError.set('');
    this.uploading.set(true);
    const body = new FormData();
    body.append('file', file, file.name);
    this.http.post<CandidateDocument>(`${this.url}/documents`, body).pipe(
      takeUntilDestroyed(this.destroyRef), finalize(() => this.uploading.set(false)),
    ).subscribe({
      next: document => {
        this.uploadMessage.set(
          document.scanStatus === 'Ready'
            ? `Resume version ${document.versionNo} uploaded and ready.`
            : document.scanStatus === 'Quarantined'
              ? `Resume version ${document.versionNo} uploaded and is awaiting a security scan.`
              : `Resume version ${document.versionNo} was rejected by the security scan.`,
        );
        this.selectedFile = null;
        input.value = '';
        this.loadDocuments();
      },
      error: failure => {
        const problem = ApiProblem.fromHttpError(failure);
        if (problem.status === 413) {
          this.uploadError.set('The resume must be 5 MB or smaller.');
        } else if (problem.status === 415 || problem.status === 400) {
          this.uploadError.set(problem.detail);
        } else {
          this.uploadError.set(this.describe(problem));
        }
      },
    });
  }

  protected download(document: CandidateDocument): void {
    if (this.downloadingId() !== null) return;
    this.documentsError.set('');
    this.downloadingId.set(document.documentId);
    this.http.get(`/api/v1/documents/${document.documentId}/download`, {
      observe: 'response',
      responseType: 'blob',
    }).pipe(
      takeUntilDestroyed(this.destroyRef), finalize(() => this.downloadingId.set(null)),
    ).subscribe({
      next: response => {
        if (!response.body) {
          this.documentsError.set('The downloaded file was empty.');
          return;
        }
        const objectUrl = URL.createObjectURL(response.body);
        const anchor = window.document.createElement('a');
        anchor.href = objectUrl;
        anchor.download = document.originalName;
        anchor.click();
        URL.revokeObjectURL(objectUrl);
      },
      error: failure => {
        const problem = ApiProblem.fromHttpError(failure);
        this.documentsError.set(problem.status === 404
          ? 'This resume is not available for download.'
          : 'Could not download the resume. Please try again.');
      },
    });
  }

  protected statusLabel(status: string): string {
    if (status === 'Ready') return 'Ready';
    if (status === 'Quarantined') return 'Scan pending';
    if (status === 'Rejected') return 'Rejected by scan';
    return status;
  }

  protected formatBytes(bytes: number): string {
    if (bytes < 1024) return `${bytes} B`;
    if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
    return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  }

  protected hasSkill(profile: Profile, id: number): boolean {
    return profile.skills.some(item => item.skillId === id);
  }

  protected addSkill(profile: Profile): void {
    const item = this.options().find(option => option.skillId === this.selectedSkill);
    if (item && !this.hasSkill(profile, item.skillId) && profile.skills.length < 50) profile.skills.push(item);
    this.selectedSkill = null;
  }

  private describe(error: unknown): string {
    const problem = ApiProblem.fromHttpError(error);
    return Object.values(problem.errors).flat().join(' ') || problem.detail
      || 'Could not complete the profile request.';
  }
}
