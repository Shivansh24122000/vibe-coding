import { Component, input } from '@angular/core';

/**
 * Route placeholder for modules that are gated and navigable by permission before their
 * feature slice is implemented. Screen titles/descriptions come from route data.
 */
@Component({
  selector: 'app-coming-soon',
  template: `
    <section class="card">
      <h2>{{ title() }}</h2>
      <p>{{ description() }}</p>
    </section>
  `,
})
export class ComingSoon {
  readonly title = input.required<string>();
  readonly description = input.required<string>();
}
