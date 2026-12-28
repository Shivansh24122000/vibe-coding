import { Component, computed, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from '../core/auth/auth.service';
import { CANDIDATE_MENU, filterMenuItems } from '../core/auth/menu';

/**
 * Candidate portal shell. Menu visibility is computed from `/auth/me` permissions; the API
 * still authorizes every request.
 */
@Component({
  selector: 'app-candidate-layout',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  template: `
    <header class="topbar">
      <a class="brand" routerLink="/candidate">HireFlow Candidate Portal</a>
      <div class="account">
        <span class="account-name">{{ auth.displayName() }}</span>
        <button type="button" class="link-button" (click)="logout()">Sign out</button>
      </div>
    </header>
    <nav class="subnav" aria-label="Candidate portal">
      @for (item of menu(); track item.route) {
        <a
          [routerLink]="item.route"
          routerLinkActive="active"
          [routerLinkActiveOptions]="{ exact: item.route === '/candidate' }"
        >
          {{ item.label }}
        </a>
      }
    </nav>
    <main class="page">
      <router-outlet />
    </main>
  `,
})
export class CandidateLayout {
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  protected readonly menu = computed(() =>
    filterMenuItems(CANDIDATE_MENU, (permission) => this.auth.hasPermission(permission)),
  );

  protected async logout(): Promise<void> {
    await this.auth.logout();
    await this.router.navigateByUrl('/auth/login');
  }
}
