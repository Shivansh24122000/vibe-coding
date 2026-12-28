import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';

@Component({
  selector: 'app-forbidden',
  imports: [RouterLink],
  template: `
    <section class="card">
      <h1>Access denied</h1>
      <p>You do not have permission to view that page.</p>
      <a class="button" routerLink="/careers">Back to careers</a>
    </section>
  `,
})
export class Forbidden {}
