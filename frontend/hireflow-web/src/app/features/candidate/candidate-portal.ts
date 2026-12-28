import { Component, inject } from '@angular/core';
import { AuthService } from '../../core/auth/auth.service';

@Component({
  selector: 'app-candidate-portal',
  template: `
    <section class="card">
      <h1>Welcome, {{ auth.displayName() }}</h1>
      <p>
        Your candidate portal will show your applications, interviews, offers and profile
        documents here.
      </p>
    </section>
  `,
})
export class CandidatePortal {
  protected readonly auth = inject(AuthService);
}
