import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';

@Component({
  imports: [FormsModule, RouterLink],
  template: `
    <section class="card">
      <h1>Set up your staff account</h1>
      @if (complete()) {
        <p>Your account is ready. <a routerLink="/auth/login">Sign in</a>.</p>
      } @else if (!userId || !token) {
        <p role="alert">Open the setup link from your HireFlow invitation email.</p>
      } @else {
        <form #form="ngForm" (ngSubmit)="accept()">
          <label for="staff-password">New password</label>
          <input id="staff-password" name="password" type="password" autocomplete="new-password"
            required minlength="15" maxlength="128" [(ngModel)]="password" />
          <button type="submit" [disabled]="form.invalid || saving()">Set password</button>
        </form>
        @if (error()) { <p role="alert">{{ error() }}</p> }
      }
    </section>
  `,
})
export class AcceptStaffInvitation {
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  private readonly fragment = new URLSearchParams(window.location.hash.slice(1));
  protected readonly userId = this.fragment.get('userId');
  protected readonly token = this.fragment.get('token');
  protected password = '';
  protected readonly saving = signal(false);
  protected readonly complete = signal(false);
  protected readonly error = signal('');

  constructor() {
    if (window.location.hash) {
      window.history.replaceState(window.history.state, '', window.location.pathname + window.location.search);
    }
  }

  protected accept(): void {
    if (this.saving()) return;
    this.saving.set(true);
    this.error.set('');
    this.http.post<void>('/api/v1/auth/accept-invitation', {
      userId: this.userId, token: this.token, password: this.password,
    }).pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.saving.set(false))).subscribe({
      next: () => { this.password = ''; this.complete.set(true); },
      error: (failure: HttpErrorResponse) => {
        const errors = Object.values(failure.error?.errors ?? {}).flat().join(' ');
        this.error.set(errors || failure.error?.detail || 'Could not accept the staff invitation.');
      },
    });
  }
}
