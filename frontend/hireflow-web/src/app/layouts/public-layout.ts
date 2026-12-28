import { Component } from '@angular/core';
import { RouterLink, RouterOutlet } from '@angular/router';

/**
 * Public shell for the career portal and unauthenticated auth screens. It never shows
 * account or staff navigation; signed-in users are redirected away from /auth by guards.
 */
@Component({
  selector: 'app-public-layout',
  imports: [RouterOutlet, RouterLink],
  template: `
    <header class="topbar">
      <a class="brand" routerLink="/careers">HireFlow Careers</a>
      <nav aria-label="Primary">
        <a routerLink="/careers/jobs">Jobs</a>
        <a routerLink="/auth/login">Sign in</a>
        <a routerLink="/auth/register">Create account</a>
      </nav>
    </header>
    <main class="page">
      <router-outlet />
    </main>
  `,
})
export class PublicLayout {}
