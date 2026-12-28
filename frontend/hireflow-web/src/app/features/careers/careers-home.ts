import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';

@Component({
  selector: 'app-careers-home',
  imports: [RouterLink],
  template: `
    <section class="hero">
      <h1>Build your career with HireFlow</h1>
      <p>
        Browse open roles, apply with your profile and resume, and follow every application
        through to your offer.
      </p>
      <a class="button" routerLink="/careers/jobs">View open jobs</a>
    </section>
  `,
})
export class CareersHome {}
