# HireFlow

Enterprise Recruitment Management System | Documentation baseline v1.0-draft + Week 2/3 auth foundation

HireFlow is a portfolio-oriented Applicant Tracking System (ATS) covering approved hiring requests, public job listings, candidate applications, interviews, offers and joining confirmation.

**Status (2026-12-28):** Week 2 foundation and Week 3 auth slices (HF-301 identity/verification, HF-302 sessions/refresh/revocation, HF-303 authorization policies/Angular auth shell and HF-304 negative auth matrix) are implemented locally: layer architecture tests, unit tests for permission catalog/resource scope, EF Core SQL Server `DbContext` with `InitialCreate`, `CandidateIdentity`, `AddRefreshTokens` and `AddAuthorizationCatalog` migrations (Identity GUID tables, `CandidateProfiles`, `RefreshTokens`, `Permissions`, `RolePermissions`, `AuditLogs`, `OutboxMessages`), Problem Details (`code`/`traceId`), Serilog structured logging, `/health/live` + `/health/ready`, validated configuration options, candidate registration/email verification, lockout + per-IP throttling, generic forgot/reset password, change password, disabled-account denial, 10-minute JWT access tokens bound to refresh-token families with `perm` claims, hashed opaque refresh tokens with atomic rotation, reuse-detection family revocation, Secure/HttpOnly/SameSite cookies scoped to auth routes, CSRF token/header plus Origin checks on refresh/logout, session revocation on logout/password change/reset, a 24-code six-role permission catalog seeded into SQL Server, `/api/v1/auth/me`, default-deny authorization with permission + ownership/assignment/department/panel/workflow scope and no admin salary/resume bypass, and an Angular auth shell (in-memory access token, bearer/Problem-Details/single-flight-refresh/safe-retry interceptor, guards, `/auth/me`-driven menus, public/candidate/staff layouts under `/careers`, `/candidate`, `/staff` and `/auth`), plus a negative auth integration matrix for TC-01–TC-04 and TC-07 (registration/verification/sign-in, lockout/throttling/generic reset, refresh replay family revocation and deactivated-user denial, registration escalation rejection and forged/expired token rejection, cross-origin/missing-CSRF refresh/logout rejection). A real SQL Server integration-test fixture and green GitHub Actions CI runs (backend + frontend; HF-302 run [52321044606](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52321044606) on `b3f3c01`; HF-303 run [52327097607](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52327097607) on `292c633`; HF-304 run [52328795885](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52328795885) on `6e53339`) exist. 11 of 56 backlog issues are complete (HF-101, HF-102, HF-104, HF-201, HF-202, HF-203, HF-204, HF-301, HF-302, HF-303, HF-304); Week 3 gate passed with TC-05/TC-06, the role-update endpoint and browser E2E TC-01 tracked to their owning slices (HF-401, HF-501/HF-601, HF-702/HF-801/HF-1102, HF-1301); HF-103 awaits GitHub board setup and business workflow features remain unimplemented. See [TODO.md](TODO.md) for the live checklist and evidence.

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
| CI | `.github/workflows/ci.yml` green on GitHub (run `52328795885`, commit `6e53339`): backend build + fresh migration + architecture + unit + real SQL Server integration tests; frontend tests + build |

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
      HireFlow.Application/     Auth/, Authorization/ (permission catalog, resource-scope evaluator), Common/ (ports, models, exceptions)
      HireFlow.Infrastructure/  DependencyInjection.cs, Persistence/, Persistence/Configurations/, Migrations/, Identity/, Authorization/
      HireFlow.API/             Program.cs, Configuration/, Middleware/, Auth/, Authorization/ (policy provider, scoped resource handler), appsettings*.json, launchSettings.json
    tests/
      HireFlow.UnitTests/  HireFlow.IntegrationTests/  HireFlow.ArchitectureTests/
        ArchitectureTests/  LayerDependencyTests.cs, ProjectGraph.cs
        UnitTests/          Authorization/ (PermissionCatalogTests, ResourceScopeEvaluatorTests)
        IntegrationTests/   SqlServerFixture.cs, HealthEndpointTests.cs, ProblemDetailsTests.cs,
                            OutboxPersistenceTests.cs, OptionsValidationTests.cs, CandidateIdentityTests.cs,
                            AuthAccountTests.cs, AuthSessionTests.cs, AuthorizationTests.cs, NegativeAuthTests.cs
  frontend/hireflow-web/
    angular.json  package.json  package-lock.json  proxy.conf.json
    src/app/      app.ts, app.config.ts, app.routes.ts, core/auth/ (service, interceptor, guards, menus, models),
                  layouts/ (public, candidate, staff), features/ (careers, auth, candidate, staff, shared)
  .github/
    ISSUE_TEMPLATE/feature.md  ISSUE_TEMPLATE/bug.md  pull_request_template.md
    workflows/ci.yml
```

The backend currently contains foundation plumbing, the HF-301 identity/account, HF-302 session/refresh, HF-303 authorization/auth-shell and HF-304 negative-auth-test slices; business workflow features are not implemented yet. Keep migrations in `HireFlow.Infrastructure`. Never commit connection strings, passwords, real resumes or company data.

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
- Verified locally (2026-12-28): build 0 warnings/0 errors; architecture tests 9/9; unit tests 10/10 (permission catalog + resource-scope evaluator); integration tests 53/53 against `DESKTOP-NBCGOQ1\SQLEXPRESS` (including 2 `CandidateIdentityTests`, 5 `AuthAccountTests`, 6 `AuthSessionTests`, 4 `AuthorizationTests` and 5 `NegativeAuthTests`).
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
npx ng test --watch=false # Vitest unit tests (22 passing across 5 files)
npm run build             # production bundle in dist/hireflow-web
```

- `proxy.conf.json` forwards `/api` from the dev server (`http://localhost:4200`) to the API HTTP listener at `http://localhost:5058`.
- Refresh/logout use `Secure`, `HttpOnly`, `SameSite=Strict` cookies scoped to `/api/v1/auth` (`hf_refresh` is HttpOnly; `hf_csrf` is readable for the `X-CSRF-Token` header) plus Origin checks; use the HTTPS profile or localhost when exercising cookies in a browser.
- The Angular auth shell keeps the 10-minute access token only in memory (never `localStorage`/`sessionStorage`), adds it as a Bearer header, maps API failures to Problem Details (`ApiProblem` with `code`/`traceId`/field errors), performs a single-flight `POST /api/v1/auth/refresh` with the `X-CSRF-Token` header, and retries eligible safe 401s (GET/HEAD/OPTIONS) once; failed writes are never retried automatically. Guards send anonymous visitors to `/auth/login`, separate candidate and staff shells, and check `/auth/me` permissions/roles; the public career portal (`/careers`), candidate portal (`/candidate`), staff portal (`/staff`) and auth screens (`/auth/login`, `/auth/register`) are lazy-loaded with `/auth/me`-permission-driven menus. Future feature modules use permission-gated placeholder routes until their slices arrive; Angular Material is installed with the first real UI slice.

### Account authentication, sessions, authorization and recovery (HF-301/HF-302/HF-303/HF-304)

Start the development stack with `.\scripts\Run-Dev.ps1 -Migrate`. Send JSON with `email`, `password` (15–128 character passphrase) and `fullName` to `POST /api/v1/auth/register`; the response is `201` with a user ID and the server assigns only the Candidate role (any submitted `role`/`roles` fields are ignored).

For local development, open the verification email under `backend/src/HireFlow.API/App_Data/private-storage/email-pickup/` (or the configured `Storage__Root`). Submit `userId` and `token` to `POST /api/v1/auth/verify-email` (`204`); tokens expire after 24 hours and are single-use. Then `POST /api/v1/auth/login` with `email`/`password` returns a 10-minute JWT access token, `expiresIn` and sanitized `user` (`userId`, `displayName`, `roles`) after lockout and verification checks, and sets the refresh/CSRF cookie pair. Five failed attempts lock the account for 15 minutes (`429 ACCOUNT_LOCKED`); auth endpoints are also rate-limited per IP (`429 TOO_MANY_REQUESTS`).

`POST /api/v1/auth/refresh` requires the refresh/CSRF cookies, matching `X-CSRF-Token` header and an allowed `Origin`; it rotates the refresh token atomically and returns a new access token and `expiresIn`. Refresh tokens are opaque, stored only as SHA-256 hashes with a `FamilyId` and replacement link; presenting an already-rotated/revoked token revokes the whole family, and disabled/expired sessions are rejected. `POST /api/v1/auth/logout` uses the same cookie/CSRF/Origin checks, revokes the refresh family, clears both cookies and returns `204`. Access tokens carry a session id (`sid`) bound to the refresh family; protected requests check account active/email-confirmed status, security stamp, and an active family on the real database, so logout, password change/reset and family revocation take effect immediately. Refresh and CSRF cookies are `Secure`, `SameSite=Strict` and scoped to `/api/v1/auth` (`hf_refresh` HttpOnly; `hf_csrf` readable for the header). Tokens are never logged or persisted in localStorage by the API; raw refresh/CSRF tokens are stored only in cookies and response bodies (access token only).

`POST /api/v1/auth/forgot-password` always returns generic `202` for valid-format email addresses and sends a reset token (`Password reset token:` line in the local pickup message) only for active, verified accounts. `POST /api/v1/auth/reset-password` accepts `userId`, `token` and `newPassword` (`204`), is single-use, unlocks the account, revokes refresh families and invalidates existing access tokens. `POST /api/v1/auth/change-password` requires `Authorization: Bearer <accessToken>`, revokes refresh families and invalidates previous access tokens after success. Disabled/unverified accounts are denied at login, refresh, reset and protected requests. `GET /api/v1/auth/me` returns the authenticated account's `userId`, `displayName`, `roles`, `permissions` and `scope` (`{ candidateOnly }`); login and refresh JWTs carry the same role-derived `perm` claims. The six-role permission catalog (24 codes, 48 role mappings) is seeded in `Permissions`/`RolePermissions`; `Admin` intentionally has no `Offer.CompensationRead`, `CandidateDocument.Read`, `Offer.Approve` or approval permissions. Authorization uses a default-deny fallback policy; permission policies (`perm:<code>`) and resource-scoped policies (`perm-scope:<code>:<kind>` for ownership, recruiter assignment, department or panel assignment) are evaluated without any admin bypass, and workflow-scoped checks require explicit allowed states. `NegativeAuthTests` covers TC-01–TC-04 and TC-07 at integration level (verification/sign-in candidate-only flow, lockout + throttling + generic reset, refresh replay family revocation and deactivated-user denial, registration role-escalation rejection + forged/expired token rejection, cross-origin/missing-CSRF refresh/logout rejection). TC-04 unauthorized role update, TC-05 and TC-06 wait for their endpoints (HF-401, HF-501/HF-601/HF-702/HF-801/HF-1102), and browser E2E TC-01 is part of HF-1301.

Deployed environments send via authenticated TLS SMTP. Configure `Email__FromAddress` if the SMTP username is not the sender mailbox. Development pickup files contain usable verification/reset tokens and should stay in private storage.

### Configuration and secrets

[`.env.example`](.env.example) lists every configuration key required by the Deployment §2 template with placeholders. Supply real values through `dotnet user-secrets`, environment variables or a deployment vault; `.env` files, certificates and connection strings are git-ignored. Required keys are validated on startup (`ValidateOnStart`), including `ConnectionStrings:HireFlow`, `Auth:Issuer/Audience/SigningKey`, `Storage:Provider/Root` (plus `Storage:ConnectionString` when `Provider=AzureBlob`), `Email:Host/Port/Username/Password`, `Notifications:MaxAttempts`, `PublicBaseUrl` and `Seed:Enabled`. Local demo seeding is gated by `Seed__Enabled` and will use runtime-generated credentials only.

### CI

[`.github/workflows/ci.yml`](.github/workflows/ci.yml) runs on pushes to `main`/`develop`/`feature/**` and pull requests targeting `main` with read-only `contents` permission: backend restore/build, clean migration application to a fresh CI database, architecture tests and real SQL Server integration tests (SQL Server 2022 service container, credentials from optional repository secret `SQL_SA_PASSWORD` or a per-run generated password), plus frontend `npm ci`, Vitest and production build. Do not add a CI badge until the workflow has actually run green.

## Demo (populate after implementation)

- Live demo: TBD
- Screenshots: add synthetic data screenshots when the demo is available
- Demo accounts: document local-only generated credentials at launch; never publish production credentials
- Tests and CI badges: CI workflow is green (run `52328795885`); no badges added yet

## Contributing

Read [AGENTS.md](AGENTS.md) first. Pick the next unchecked issue in [TODO.md](TODO.md) (one feature at a time), branch from `main` as `feature/HF-xxx-short-name`, follow the PR template and definition of done, and update TODO/traceability only with test evidence. Do not fabricate history, badges, metrics or completed checks. Report environment/setup issues in the issue tracker.

## License

No license is currently granted. The project owner has not selected a license; no `LICENSE` file is included and all rights are reserved by default. Choose and add a license before any public distribution or reuse. Use only your own code and permitted assets.
