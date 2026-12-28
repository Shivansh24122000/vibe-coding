# HireFlow

Enterprise Recruitment Management System | Documentation baseline v1.0-draft + Week 2/3 auth foundation

HireFlow is a portfolio-oriented Applicant Tracking System (ATS) covering approved hiring requests, public job listings, candidate applications, interviews, offers and joining confirmation.

**Status (2026-12-28):** Week 2 foundation and HF-301 candidate identity/account flows are implemented locally: layer architecture tests, EF Core SQL Server `DbContext` with `InitialCreate` and `CandidateIdentity` migrations (Identity GUID tables, `CandidateProfiles`, `AuditLogs`, `OutboxMessages`), Problem Details (`code`/`traceId`), Serilog structured logging, `/health/live` + `/health/ready`, validated configuration options, candidate registration/email verification, lockout + per-IP throttling, generic forgot/reset password, change password and disabled-account denial on login/protected requests. A real SQL Server integration-test fixture and green GitHub Actions CI runs (backend + frontend; HF-301 run [52318398183](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52318398183) on `04396ef`) exist. 8 of 56 backlog issues are complete (HF-101, HF-102, HF-104, HF-201, HF-202, HF-203, HF-204, HF-301); HF-103 awaits GitHub board setup and business workflow features remain unimplemented. Refresh-cookie/logout/CSRF and the remaining auth shell arrive in HF-302/HF-303. See [TODO.md](TODO.md) for the live checklist and evidence.

## Stack

- C# / ASP.NET Core 10 Web API, EF Core, ASP.NET Core Identity
- Angular 22, TypeScript, SCSS, Angular Material (Material installation starts with the UI slices)
- Microsoft SQL Server; selected parameterized ADO.NET reports
- xUnit, browser end-to-end tests (Playwright), GitHub Actions CI
- Serilog structured console logging (trace-id correlated; no request bodies/tokens logged)
- Planned: SignalR (optional), Hangfire (optional), MailKit, Azure hosting (optional)
- Not used: Docker/containers locally — development and release run natively/locally against local SQL Server (owner decision, 2026-12-27); CI runs tests against a GitHub-hosted runner SQL Server service

### Verified toolchain (2026-12-27)

| Tool | Version / location |
|---|---|
| .NET SDK | 10.0.405, pinned in `backend/global.json` |
| Solution | `backend/HireFlow.slnx` — 4 source projects + 3 xUnit test projects |
| Node / npm | 24.19.0 / 12.0.2 (Angular 22.3.2 engines accept `^24.15.0`) |
| Angular CLI / Angular | 22.3.2 / 22.3.4, unit tests via Vitest + jsdom |
| SQL Server | Local `DESKTOP-NBCGOQ1\SQLEXPRESS` with Windows integrated auth (override tests with `HIREFLOW_TEST_SQL_SERVER`); EF Core 10.0.16 |
| EF tooling | `dotnet-ef` 10.0.16 pinned as a local tool in `backend/.config/dotnet-tools.json` (`dotnet tool restore`) |
| Docker | Not used locally — native local run only (owner decision 2026-12-27); CI uses an SQL Server service container |
| Git | Initialized on `main`; remote `origin` configured |
| CI | `.github/workflows/ci.yml` green on GitHub (run `52147099527`, commit `d21cd6d`): backend build + fresh migration + architecture + real SQL Server integration tests; frontend tests + build |

## MVP

A single organization, six roles, one Angular application. Demonstrate the complete hiring lifecycle: manager submits request, HR Head approves, recruiter publishes job, candidate applies, recruiter shortlists, interviewers evaluate, manager selects, HR Head approves offer, candidate accepts and HR confirms joining. Include secure document access, audit history, basic notifications and reports.

## Repository structure

```text
HireFlow/
  AGENTS.md  TODO.md  README.md  .editorconfig  .env.example  .gitignore
  backend/
    HireFlow.slnx  global.json  .config/dotnet-tools.json
    src/
      HireFlow.Domain/          Common/ (AuditLog, OutboxMessage, AuditableEntity)
      HireFlow.Application/     Common/ (ports, models, exceptions)
      HireFlow.Infrastructure/  DependencyInjection.cs, Persistence/, Persistence/Configurations/, Migrations/
      HireFlow.API/             Program.cs, Configuration/, Middleware/, appsettings*.json, launchSettings.json
    tests/
      HireFlow.UnitTests/  HireFlow.IntegrationTests/  HireFlow.ArchitectureTests/
        ArchitectureTests/  LayerDependencyTests.cs, ProjectGraph.cs
        IntegrationTests/   SqlServerFixture.cs, HealthEndpointTests.cs, ProblemDetailsTests.cs,
                            OutboxPersistenceTests.cs, OptionsValidationTests.cs
  frontend/hireflow-web/
    angular.json  package.json  package-lock.json  proxy.conf.json
    src/app/      app shell (app.ts, app.html, app.config.ts, app.routes.ts)
  .github/
    ISSUE_TEMPLATE/feature.md  ISSUE_TEMPLATE/bug.md  pull_request_template.md
    workflows/ci.yml
```

The backend currently contains foundation plumbing plus the HF-301 identity/account slice; business workflow features are not implemented yet. Keep migrations in `HireFlow.Infrastructure`. Never commit connection strings, passwords, real resumes or company data.

## Getting started

Prerequisites: .NET SDK 10.0.405 (or compatible 10.0 patch), Node.js 24.15+ with npm, Git, and a local SQL Server instance for Week 2 onward. Docker is not required.

### Backend

```powershell
cd backend
dotnet tool restore
dotnet restore
dotnet build HireFlow.slnx --configuration Release
dotnet test HireFlow.slnx --configuration Release
```

- Integration tests need a real SQL Server instance. Locally the fixture defaults to `DESKTOP-NBCGOQ1\SQLEXPRESS` with Windows integrated auth; override with `HIREFLOW_TEST_SQL_SERVER`, `HIREFLOW_TEST_SQL_USER` and `HIREFLOW_TEST_SQL_PASSWORD` (as CI does). Each fixture creates and drops a unique throwaway database; EF InMemory is not used.
- Verified locally (2026-12-28): build 0 warnings/0 errors; architecture tests 9/9; integration tests 38/38 against `DESKTOP-NBCGOQ1\SQLEXPRESS` (including 2 `CandidateIdentityTests` and 5 `AuthAccountTests`). `HireFlow.UnitTests` has no tests yet (domain/unit tests arrive with business features).
- The API validates every configuration key on startup and fails fast if required values are missing. Set them via `dotnet user-secrets` or environment variables (see `.env.example`): `ConnectionStrings:HireFlow`, `Auth:Issuer`, `Auth:Audience`, `Auth:SigningKey` (at least 32 characters), `Storage:Root`, `Email:Host`, `Email:Username`, `Email:Password`; `Auth:AccessMinutes`, `Auth:RefreshDays`, `Email:Port`, `Notifications:MaxAttempts`, `PublicBaseUrl` and optional `Auth:RateLimit:*` throttle overrides have defaults/templates in `appsettings.json`/`.env.example`. No connection strings or secrets are committed.
- Apply migrations separately (connection string supplied only through the environment):
  ```powershell
  $env:ConnectionStrings__HireFlow = "Server=<local-sql-instance>;Database=HireFlow_Dev;Trusted_Connection=True;TrustServerCertificate=True;Encrypt=True"
  dotnet dotnet-ef database update --project src/HireFlow.Infrastructure --startup-project src/HireFlow.API
  ```
- Run the API: `dotnet run --project src/HireFlow.API --launch-profile http` → `http://localhost:5058`; HTTPS profile `--launch-profile https` listens on `https://localhost:7058` and `http://localhost:5058`. Trust the development certificate once with `dotnet dev-certs https --trust`; never disable TLS validation.
- Health endpoints: `GET /health/live` (process liveness, no DB dependency) and `GET /health/ready` (database readiness; returns `503` when SQL Server is unreachable). Unknown routes and errors return Problem Details (`application/problem+json`) with `code` and `traceId` (also echoed as `X-Trace-Id`).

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

### Account authentication and recovery (HF-301)

Start the development stack with `.\scripts\Run-Dev.ps1 -Migrate`. Send JSON with `email`, `password` (15–128 character passphrase) and `fullName` to `POST /api/v1/auth/register`; the response is `201` with a user ID and the server assigns only the Candidate role (any submitted `role`/`roles` fields are ignored).

For local development, open the verification email under `backend/src/HireFlow.API/App_Data/private-storage/email-pickup/` (or the configured `Storage__Root`). Submit `userId` and `token` to `POST /api/v1/auth/verify-email` (`204`); tokens expire after 24 hours and are single-use. Then `POST /api/v1/auth/login` with `email`/`password` returns a 10-minute JWT access token, `expiresIn` and sanitized `user` (`userId`, `displayName`, `roles`) after lockout and verification checks. Five failed attempts lock the account for 15 minutes (`429 ACCOUNT_LOCKED`); auth endpoints are also rate-limited per IP (`429 TOO_MANY_REQUESTS`).

`POST /api/v1/auth/forgot-password` always returns generic `202` for valid-format email addresses and sends a reset token (`Password reset token:` line in the local pickup message) only for active, verified accounts. `POST /api/v1/auth/reset-password` accepts `userId`, `token` and `newPassword` (`204`), is single-use, unlocks the account and invalidates existing access tokens. `POST /api/v1/auth/change-password` requires `Authorization: Bearer <accessToken>` and invalidates previous access tokens after success. Disabled/unverified accounts are denied at login, reset and protected requests. Refresh cookies, logout/revocation and CSRF/Origin checks remain for HF-302; Angular auth shell remains for HF-303.

Deployed environments send via authenticated TLS SMTP. Configure `Email__FromAddress` if the SMTP username is not the sender mailbox. Development pickup files contain usable verification/reset tokens and should stay in private storage.

### Configuration and secrets

[`.env.example`](.env.example) lists every configuration key required by the Deployment §2 template with placeholders. Supply real values through `dotnet user-secrets`, environment variables or a deployment vault; `.env` files, certificates and connection strings are git-ignored. Required keys are validated on startup (`ValidateOnStart`), including `ConnectionStrings:HireFlow`, `Auth:Issuer/Audience/SigningKey`, `Storage:Provider/Root` (plus `Storage:ConnectionString` when `Provider=AzureBlob`), `Email:Host/Port/Username/Password`, `Notifications:MaxAttempts`, `PublicBaseUrl` and `Seed:Enabled`. Local demo seeding is gated by `Seed__Enabled` and will use runtime-generated credentials only.

### CI

[`.github/workflows/ci.yml`](.github/workflows/ci.yml) runs on pushes to `main`/`develop`/`feature/**` and pull requests targeting `main` with read-only `contents` permission: backend restore/build, clean migration application to a fresh CI database, architecture tests and real SQL Server integration tests (SQL Server 2022 service container, credentials from optional repository secret `SQL_SA_PASSWORD` or a per-run generated password), plus frontend `npm ci`, Vitest and production build. Do not add a CI badge until the workflow has actually run green.

## Demo (populate after implementation)

- Live demo: TBD
- Screenshots: add synthetic data screenshots when the demo is available
- Demo accounts: document local-only generated credentials at launch; never publish production credentials
- Tests and CI badges: CI workflow is green (run `52147099527`); no badges added yet

## Contributing

Read [AGENTS.md](AGENTS.md) first. Pick the next unchecked issue in [TODO.md](TODO.md) (one feature at a time), branch from `main` as `feature/HF-xxx-short-name`, follow the PR template and definition of done, and update TODO/traceability only with test evidence. Do not fabricate history, badges, metrics or completed checks. Report environment/setup issues in the issue tracker.

## License

No license is currently granted. The project owner has not selected a license; no `LICENSE` file is included and all rights are reserved by default. Choose and add a license before any public distribution or reuse. Use only your own code and permitted assets.
