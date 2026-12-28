import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ApiProblem } from '../../core/auth/api-problem';
import { AuthService } from '../../core/auth/auth.service';

@Component({
  selector: 'app-register',
  imports: [ReactiveFormsModule, RouterLink],
  template: `
    <section class="card auth-card">
      <h1>Create your candidate account</h1>
      <p class="muted">Internal staff accounts are provisioned by an administrator.</p>

      @if (registered()) {
        <div class="success-banner" role="status">
          Account created. Check your email for the verification link before signing in.
        </div>
      }

      @if (error(); as failure) {
        <div class="error-banner" role="alert">
          <strong>{{ failure.title }}</strong>
          <p>{{ failure.detail }}</p>
          @for (message of failure.fieldErrors('email'); track message) {
            <p class="field-error">{{ message }}</p>
          }
          @if (failure.traceId) {
            <p class="trace">Reference: {{ failure.traceId }}</p>
          }
        </div>
      }

      <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
        <label for="register-name">Full name</label>
        <input id="register-name" type="text" formControlName="fullName" autocomplete="name" />
        @if (showError('fullName')) {
          <p class="field-error">Enter your full name.</p>
        }

        <label for="register-email">Email</label>
        <input id="register-email" type="email" formControlName="email" autocomplete="email" />
        @if (showError('email')) {
          <p class="field-error">Enter a valid email address.</p>
        }

        <label for="register-password">Password</label>
        <input
          id="register-password"
          type="password"
          formControlName="password"
          autocomplete="new-password"
        />
        @if (showError('password')) {
          <p class="field-error">Use at least 12 characters.</p>
        }

        <button type="submit" [disabled]="submitting()">
          {{ submitting() ? 'Creating account…' : 'Create account' }}
        </button>
      </form>

      <p class="muted">Already have an account? <a routerLink="/auth/login">Sign in</a>.</p>
    </section>
  `,
})
export class Register {
  private readonly auth = inject(AuthService);
  private readonly formBuilder = inject(FormBuilder);

  protected readonly form = this.formBuilder.nonNullable.group({
    fullName: ['', [Validators.required, Validators.maxLength(150)]],
    email: ['', [Validators.required, Validators.email]],
    password: ['', [Validators.required, Validators.minLength(12)]],
  });
  protected readonly submitting = signal(false);
  protected readonly error = signal<ApiProblem | null>(null);
  protected readonly registered = signal(false);
  private submitted = false;

  protected showError(controlName: 'fullName' | 'email' | 'password'): boolean {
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
      const { fullName, email, password } = this.form.getRawValue();
      await this.auth.register(fullName, email, password);
      this.registered.set(true);
      this.form.reset();
      this.submitted = false;
    } catch (failure) {
      this.error.set(ApiProblem.fromHttpError(failure));
    } finally {
      this.submitting.set(false);
    }
  }
}
