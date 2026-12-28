import { Component, inject } from '@angular/core';
import { AuthService } from '../../core/auth/auth.service';

@Component({
  selector: 'app-staff-dashboard',
  template: `
    <section class="card">
      <h1>Welcome, {{ auth.displayName() }}</h1>
      <p>Signed in as {{ auth.roles().join(', ') || 'internal user' }}.</p>
      <p class="muted">
        Modules in the navigation above are driven by your account permissions. Use them to
        start working in HireFlow.
      </p>
    </section>
  `,
})
export class StaffDashboard {
  protected readonly auth = inject(AuthService);
}
