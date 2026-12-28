import { Component } from '@angular/core';

/**
 * Public job search placeholder. The jobs feature slice will populate this list from the
 * public API; the route exists now so the public shell navigation is testable.
 */
@Component({
  selector: 'app-job-search',
  template: `
    <section class="card">
      <h2>Open jobs</h2>
      <p>Published openings will appear here once the jobs module is enabled.</p>
    </section>
  `,
})
export class JobSearch {}
