# HireFlow

Enterprise Recruitment Management System | Documentation baseline v1.0-draft + Week 1 scaffold

HireFlow is a portfolio-oriented Applicant Tracking System (ATS) covering approved hiring requests, public job listings, candidate applications, interviews, offers and joining confirmation.

**Status (2026-12-27):** Implementation started. The Week 1 scaffold builds (backend solution and Angular SPA shell), but no business features, database migrations, CI or deployment exist yet. 3 of 56 backlog issues are complete (HF-101, HF-102, HF-104); HF-103 is waiting on a GitHub remote and board. See [TODO.md](TODO.md) for the live checklist.

## Stack

- C# / ASP.NET Core 10 Web API, EF Core, ASP.NET Core Identity
- Angular 22, TypeScript, SCSS, Angular Material (Material installation starts with the UI slices)
- Microsoft SQL Server; selected parameterized ADO.NET reports
- xUnit, browser end-to-end tests (Playwright), GitHub Actions CI
- Planned: SignalR (optional), Hangfire (optional), MailKit, Serilog, Azure hosting (optional)
- Not used: Docker/containers — release runs natively/locally against local SQL Server (owner decision, see [ADR-0002](docs/ADR/0002-Implementation-Baseline.md))

### Verified toolchain (2026-12-27)

| Tool | Version / location |
|---|---|
| .NET SDK | 10.0.405, pinned in `backend/global.json` |
| Solution | `backend/HireFlow.slnx` — 4 source projects + 3 xUnit test projects |
| Node / npm | 24.19.0 / 12.0.2 (Angular 22.3.2 engines accept `^24.15.0`) |
| Angular CLI / Angular | 22.3.2 / 22.3.4, unit tests via Vitest + jsdom |
| SQL Server | Local instances available; EF Core setup and migrations start in Week 2 (HF-202) |
| Docker | Not used — native local run only (owner decision 2026-12-27) |
| Git | Initialized on `main`; remote host/visibility pending owner decision |

## Documentation map

| Document | Purpose |
|---|---|
| [Agent guide](AGENTS.md) | Working rules, invariants and workflow for AI/human contributors |
| [FRD](docs/FRD.md) | Functional requirements and roles |
| [SRS](docs/SRS.md) | System requirements and acceptance targets |
| [Architecture](docs/Architecture.md) | Backend, frontend and integration design |
| [Database design](docs/DatabaseDesign.md) | Logical schema, keys, diagrams, indexes |
| [API reference](docs/APIReference.md) | Versioned contracts and endpoint catalog |
| [Business rules](docs/BusinessRules.md) | State machines and data invariants |
| [Security](docs/Security.md) | Threat model and controls |
| [Test cases](docs/TestCases.md) | Acceptance and regression scenarios |
| [Sprint backlog](docs/SprintBacklog.md) | 14-week milestone plan |
| [Implementation plan](docs/ImplementationPlan.md) | Phased build sequence, dependencies, risks and release gates |
| [TODO tracker](TODO.md) | Checkbox tracker for backlog issues, sprint gates and release checks |
| [Deployment](docs/Deployment.md) | Local setup and release procedure |
| [Future enhancements](docs/FutureEnhancements.md) | Explicit post-MVP scope |
| [Traceability](docs/Traceability.md) | Requirement → implementation → test |
| [Architecture decisions](docs/ADR/0001-Architecture.md) | Decision rationale |
| [Implementation baseline decisions](docs/ADR/0002-Implementation-Baseline.md) | Toolchain, provider, deployment and retention decisions |

## MVP

A single organization, six roles, one Angular application. Demonstrate the complete hiring lifecycle: manager submits request, HR Head approves, recruiter publishes job, candidate applies, recruiter shortlists, interviewers evaluate, manager selects, HR Head approves offer, candidate accepts and HR confirms joining. Include secure document access, audit history, basic notifications and reports.

## Repository structure

```text
HireFlow/
  AGENTS.md  TODO.md  README.md  .editorconfig  .env.example  .gitignore
  backend/
    HireFlow.slnx  global.json
    src/
      HireFlow.Domain/          (empty scaffold)
      HireFlow.Application/     (empty scaffold)
      HireFlow.Infrastructure/  (empty scaffold)
      HireFlow.API/             Program.cs, appsettings*.json, launchSettings.json
    tests/
      HireFlow.UnitTests/  HireFlow.IntegrationTests/  HireFlow.ArchitectureTests/
  frontend/hireflow-web/
    angular.json  package.json  package-lock.json  proxy.conf.json
    src/app/      app shell (app.ts, app.html, app.config.ts, app.routes.ts)
  .github/
    ISSUE_TEMPLATE/feature.md  ISSUE_TEMPLATE/bug.md  pull_request_template.md
  docs/           specifications, ImplementationPlan.md, ADR/
  database/       (planned)
  .github/workflows/  docker-compose.yml  (planned)
```

The backend projects have no business logic yet; Week 2 (HF-201 onward) adds layers, persistence and tests. Keep migrations in `HireFlow.Infrastructure`. Never commit connection strings, passwords, real resumes or company data.

## Getting started

Prerequisites: .NET SDK 10.0.405 (or compatible 10.0 patch), Node.js 24.15+ with npm, Git, and a local SQL Server instance for Week 2 onward. Docker is not required.

### Backend

```powershell
cd backend
dotnet restore
dotnet build HireFlow.slnx --configuration Release
dotnet test HireFlow.slnx --configuration Release
dotnet run --project src/HireFlow.API --launch-profile http
```

- HTTP profile: `http://localhost:5058` (verified port configuration; API currently exposes only the template/OpenAPI skeleton; `/health/live` and `/health/ready` arrive in HF-203).
- HTTPS profile: `dotnet run --project src/HireFlow.API --launch-profile https` listens on `https://localhost:7058` and `http://localhost:5058`. Trust the development certificate once with `dotnet dev-certs https --trust`; never disable TLS validation.
- Test projects currently contain no tests (exit code 0 with "No test is available"); Week 2 adds architecture and integration fixtures.

### Frontend

```powershell
cd frontend/hireflow-web
npm ci
npm start                 # http://localhost:4200
npx ng test --watch=false # Vitest unit tests (2 passing)
npm run build             # production bundle in dist/hireflow-web
```

- `proxy.conf.json` forwards `/api` from the dev server (`http://localhost:4200`) to the API HTTP listener at `http://localhost:5058`.
- HTTPS-backed auth/cookie testing will be finalized with the authentication slice (HF-302/HF-303).

### Configuration and secrets

[`.env.example`](.env.example) lists every planned configuration key with placeholders. Supply real values through `dotnet user-secrets`, environment variables or a deployment vault; `.env` files, certificates and connection strings are git-ignored. Local demo seeding will be gated by `Seed__Enabled` and use runtime-generated credentials only.

## Demo (populate after implementation)

- Live demo: TBD
- Screenshots: add synthetic data screenshots to `docs/screenshots/`
- Demo accounts: document local-only generated credentials at launch; never publish production credentials
- Tests and CI badges: add only after successful runs

## Contributing

Read [AGENTS.md](AGENTS.md) first. Pick the next unchecked issue in [TODO.md](TODO.md) (one feature at a time), branch from `main` as `feature/HF-xxx-short-name`, follow the PR template and definition of done, and update TODO/traceability only with test evidence. Do not fabricate history, badges, metrics or completed checks. Report environment/setup issues in `docs/Deployment.md`.

## License

No license is currently granted. The project owner has not selected a license; no `LICENSE` file is included and all rights are reserved by default (see [ADR-0002](docs/ADR/0002-Implementation-Baseline.md)). Choose and add a license before any public distribution or reuse. Use only your own code and permitted assets.
