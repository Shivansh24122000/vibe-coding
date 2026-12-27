# HireFlow web

Angular 22 SPA for HireFlow (career portal, candidate portal and internal staff portal). See the [root README](../../README.md) for project status, architecture and contribution rules, and [AGENTS.md](../../AGENTS.md) before making changes.

## Commands (run from this directory)

```powershell
npm ci                     # install exact dependency versions
npm start                  # ng serve at http://localhost:4200; /api proxied to http://localhost:5058
npx ng test --watch=false  # Vitest + jsdom unit tests
npm run build              # production build to dist/hireflow-web
```

## Notes

- `proxy.conf.json` is wired into the `serve` target in `angular.json`. It targets the API HTTP listener on port 5058.
- Angular 22 scaffold is zoneless by default (no `zone.js`); use signals for local UI state and RxJS for async streams.
- Feature routes and layouts under `src/app/` will follow `docs/Architecture.md`: `core/`, `shared/`, `layouts/`, `features/`, with lazy-loaded standalone components.
- Do not put access tokens in `localStorage` or embed business authorization logic in the UI; the API is the security boundary.
