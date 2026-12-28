import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ApiProblem } from '../../core/auth/api-problem';
import { AuthService } from '../../core/auth/auth.service';

@Component({
  selector: 'app-login',
  imports: [ReactiveFormsModule, RouterLink],
  template: `
    <section class="card auth-card">
      <h1>Sign in</h1>
      <p class="muted">Use your HireFlow account to continue.</p>

      @if (error(); as failure) {
        <div class="error-banner" role="alert">
          <strong>{{ failure.title }}</strong>
          <p>{{ failure.detail }}</p>
          @if (failure.traceId) {
            <p class="trace">Reference: {{ failure.traceId }}</p>
          }
        </div>
      }

      <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
        <label for="login-email">Email</label>
        <input
          id="login-email"
          type="email"
          formControlName="email"
          autocomplete="email"
          [attr.aria-invalid]="showError('email')"
          [attr.aria-describedby]="showError('email') ? 'login-email-error' : null"
        />
        @if (showError('email')) {
          <p id="login-email-error" class="field-error">Enter a valid email address.</p>
        }

        <label for="login-password">Password</label>
        <input
          id="login-password"
          type="password"
          formControlName="password"
          autocomplete="current-password"
          [attr.aria-invalid]="showError('password')"
          [attr.aria-describedby]="showError('password') ? 'login-password-error' : null"
        />
        @if (showError('password')) {
          <p id="login-password-error" class="field-error">Enter your password.</p>
        }

        <button type="submit" [disabled]="submitting()">
          {{ submitting() ? 'Signing in…' : 'Sign in' }}
        </button>
      </form>

      <p class="muted">
        New to HireFlow? <a routerLink="/auth/register">Create a candidate account</a>.
      </p>
    </section>
  `,
})
export class Login {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly formBuilder = inject(FormBuilder);

  protected readonly form = this.formBuilder.nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', [Validators.required]],
  });
  protected readonly submitting = signal(false);
  protected readonly error = signal<ApiProblem | null>(null);
  private submitted = false;

  protected showError(controlName: 'email' | 'password'): boolean {
    const control = this.form.controls[controlName];
    return (this.submitted || control.touched) && control.invalid;
  }

  protected async submit(): Promise<void> {
    this.submitted = true;
    this.error.set(null);
    if (this.form.invalid || this.submitting()) {
      this.form.markAllAsTouched();
      return;
    }

    this.submitting.set(true);
    try {
      const { email, password } = this.form.getRawValue();
      await this.auth.login(email, password);
      const returnUrl = this.route.snapshot.queryParamMap.get('returnUrl');
      const destination =
        returnUrl && returnUrl.startsWith('/') && !returnUrl.startsWith('//')
          ? returnUrl
          : this.auth.homeRoute();
      await this.router.navigateByUrl(destination);
    } catch (failure) {
      this.error.set(ApiProblem.fromHttpError(failure));
    } finally {
      this.submitting.set(false);
    }
  }
}
