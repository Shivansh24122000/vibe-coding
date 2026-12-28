import { Component, computed, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from '../core/auth/auth.service';
import { filterMenuItems, STAFF_MENU } from '../core/auth/menu';

/**
 * Internal staff shell. Navigation comes from `/auth/me` permissions, so a role with fewer
 * permissions (for example an Interviewer or HR Head) only sees the modules it can use.
 * This is presentation only; the API enforces permission and resource scope.
 */
@Component({
  selector: 'app-staff-layout',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  template: `
    <header class="topbar">
      <a class="brand" routerLink="/staff">HireFlow Staff</a>
      <div class="account">
        <span class="account-name">{{ auth.displayName() }}</span>
        <button type="button" class="link-button" (click)="logout()">Sign out</button>
      </div>
    </header>
    <nav class="subnav" aria-label="Staff modules">
      @for (item of menu(); track item.route) {
        <a
          [routerLink]="item.route"
          routerLinkActive="active"
          [routerLinkActiveOptions]="{ exact: item.route === '/staff' }"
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
export class StaffLayout {
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  protected readonly menu = computed(() =>
    filterMenuItems(STAFF_MENU, (permission) => this.auth.hasPermission(permission)),
  );

  protected async logout(): Promise<void> {
    await this.auth.logout();
    await this.router.navigateByUrl('/auth/login');
  }
}
