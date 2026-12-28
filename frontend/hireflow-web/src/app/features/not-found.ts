import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';

@Component({
  selector: 'app-not-found',
  imports: [RouterLink],
  template: `
    <section class="card">
      <h1>Page not found</h1>
      <p>The page you requested does not exist.</p>
      <a class="button" routerLink="/careers">Back to careers</a>
    </section>
  `,
})
export class NotFound {}
