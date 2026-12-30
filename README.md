# HireFlow

Enterprise Recruitment Management System | Documentation baseline v1.0-draft + Weeks 2–5 foundation, auth, admin and requisitions

HireFlow is a portfolio-oriented Applicant Tracking System (ATS) covering approved hiring requests, public job listings, candidate applications, interviews, offers and joining confirmation.

**Status (2026-12-30):** Weeks 1–5 are implemented locally (19/56 backlog issues): Weeks 2–3 foundation and auth (HF-201–HF-204, HF-301–HF-304), Week 4 admin slices (HF-401 staff administration with one-time email invitations and multi-role employee profiles, HF-402 master data for all eight allowlisted types, HF-403 role permission administration with audit history, HF-404 development-only demo seeding with runtime-generated passwords) and Week 5 requisitions — HF-501 requisition schema/handlers, HF-502 BR-01 approval transitions, HF-503 manager/HR requisition screens and HF-504 requisition tests. EF Core SQL Server migrations now run `InitialCreate` through `AddAuthorizationCatalog`, `AddStaffDirectory`, `AddMasterData` and `AddRequisitions` (Identity GUID tables, `CandidateProfiles`, `RefreshTokens`, `Permissions`, `RolePermissions`, `Departments`, `Designations`, `EmployeeProfiles`, `Locations`, `Skills`, `EmploymentTypes`, `WorkModes`, `InterviewTypes`, `RejectionReasons`, `HiringRequisitions`, `RequisitionSkills`, `RequisitionApprovals`, `AuditLogs`, `OutboxMessages`). Angular adds permission-aware `/staff/users`, `/staff/roles`, `/staff/masters`, `/staff/requisitions` (list/approval inbox, new/edit form, detail/history with approve/return/reject/cancel dialogs) and `/auth/accept-invitation` screens on top of the auth shell (in-memory access token, bearer/Problem-Details/single-flight-refresh/safe-retry interceptor, guards, `/auth/me`-driven menus, public/candidate/staff layouts under `/careers`, `/candidate`, `/staff` and `/auth`). Backend verification 2026-12-30: Release build 0 warnings/0 errors; architecture 9/9; unit 20/20; integration 60/60 on real SQL Server `DESKTOP-NBCGOQ1\SQLEXPRESS`; frontend Vitest 46/46 across 13 files; production build succeeds (initial 304.52 kB raw / 82.30 kB estimated transfer). Week 5 gate passed (approve/return/reject flow works with history and immutable approved records; TC-11 and the requisition scope part of TC-05 pass at integration level, TC-12 is covered at integration and Angular component level); Week 5 CI run [52771087621](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52771087621) is green on `d840015` (backend and frontend jobs). Week 4 gate passed and `v0.1.0` is tagged at CI run [52557012522](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52557012522) on `8c48ca8`. HF-103 awaits GitHub board setup; Week 6 jobs (HF-601–HF-604) are next and later workflow features (jobs, applications, interviews, offers) remain unimplemented. Prior CI runs: HF-301 [52318398183](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52318398183), HF-302 [52321044606](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52321044606), HF-303 [52327097607](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52327097607), HF-304 [52328795885](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52328795885). See [TODO.md](TODO.md) for the live checklist and evidence.

## Stack

- C# / ASP.NET Core 10 Web API, EF Core, ASP.NET Core Identity
- Angular 22, TypeScript, SCSS (current auth/admin/requisition screens use plain Angular templates/SCSS; Angular Material installation is deferred and recorded in the TODO deferral log)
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
| CI | `.github/workflows/ci.yml` green on GitHub — latest run `52771087621` (commit `d840015`, Week 5): backend build + fresh migration + architecture + unit + real SQL Server integration tests; frontend tests + build |

## MVP

A single organization, six roles, one Angular application. Demonstrate the complete hiring lifecycle: manager submits request, HR Head approves, recruiter publishes job, candidate applies, recruiter shortlists, interviewers evaluate, manager selects, HR Head approves offer, candidate accepts and HR confirms joining. Include secure document access, audit history, basic notifications and reports.

## Repository structure

```text
HireFlow/
  AGENTS.md  TODO.md  README.md  .editorconfig  .env.example  .gitignore
  backend/
    HireFlow.slnx  global.json  .config/dotnet-tools.json
    src/
      HireFlow.Domain/          Common/ (AuditLog, OutboxMessage, AuditableEntity), Organization/ (EmployeeProfile, Department, Designation, master entities), Requisitions/ (HiringRequisition, RequisitionSkill, RequisitionApproval)
      HireFlow.Application/     Auth/, Authorization/ (permission catalog, resource-scope evaluator), Admin/ (staff, masters, roles contracts), Requisitions/ (contracts, rules), Common/ (ports, models, exceptions)
      HireFlow.Infrastructure/  DependencyInjection.cs, Persistence/, Persistence/Configurations/, Migrations/, Identity/, Authorization/, Admin/ (UserDirectory, UserAdministration, MasterDataService, RoleAdministration, DemoDataSeeder), Requisitions/ (RequisitionService)
      HireFlow.API/             Program.cs, Configuration/ (validated options, DemoSeedStartup), Middleware/, Auth/ (auth + staff invitation controllers, JWT issuer, email sender), Authorization/ (policy provider, scoped resource handler), Admin/ (UsersController, RolesController, MastersController), Requisitions/ (RequisitionsController), appsettings*.json, launchSettings.json
    tests/
      HireFlow.UnitTests/  HireFlow.IntegrationTests/  HireFlow.ArchitectureTests/
        ArchitectureTests/  LayerDependencyTests.cs, ProjectGraph.cs
        UnitTests/          Authorization/ (PermissionCatalogTests, ResourceScopeEvaluatorTests), Requisitions/ (RequisitionRulesTests)
        IntegrationTests/   SqlServerFixture.cs, HealthEndpointTests.cs, ProblemDetailsTests.cs,
                            OutboxPersistenceTests.cs, OptionsValidationTests.cs, CandidateIdentityTests.cs,
                            AuthAccountTests.cs, AuthSessionTests.cs, AuthorizationTests.cs, NegativeAuthTests.cs,
                            StaffAdministrationTests.cs, MasterDataTests.cs, RoleAdministrationTests.cs, DemoSeedTests.cs,
                            RequisitionTests.cs
  frontend/hireflow-web/
    angular.json  package.json  package-lock.json  proxy.conf.json
    src/app/      app.ts, app.config.ts, app.routes.ts, core/auth/ (service, interceptor, guards, menus, models),
                  layouts/ (public, candidate, staff),
                  features/ (careers, auth, candidate, staff [user-directory, staff-account-editor, roles-page, masters-page,
                    requisition-list, requisition-form, requisition-detail, requisition.models], shared)
  .github/
    ISSUE_TEMPLATE/feature.md  ISSUE_TEMPLATE/bug.md  pull_request_template.md
    workflows/ci.yml
```

The backend currently contains foundation plumbing, the HF-301 identity/account, HF-302 session/refresh, HF-303 authorization/auth-shell, HF-304 negative-auth, HF-401–HF-404 admin/master-data/demo-seed and HF-501–HF-504 requisition slices; jobs and later workflow features are not implemented yet. Keep migrations in `HireFlow.Infrastructure`. Never commit connection strings, passwords, real resumes or company data.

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
- Verified locally (2026-12-30): build 0 warnings/0 errors; architecture tests 9/9; unit tests 20/20 (permission catalog, resource-scope evaluator and requisition rules); integration tests 60/60 against `DESKTOP-NBCGOQ1\SQLEXPRESS` (including 2 `CandidateIdentityTests`, 5 `AuthAccountTests`, 6 `AuthSessionTests`, 4 `AuthorizationTests`, 5 `NegativeAuthTests`, `StaffAdministrationTests`, `MasterDataTests`, `RoleAdministrationTests`, `DemoSeedTests` and 3 `RequisitionTests`).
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
npx ng test --watch=false # Vitest unit tests (46 passing across 13 files)
npm run build             # production bundle in dist/hireflow-web
```

- `proxy.conf.json` forwards `/api` from the dev server (`http://localhost:4200`) to the API HTTP listener at `http://localhost:5058`.
- Refresh/logout use `Secure`, `HttpOnly`, `SameSite=Strict` cookies scoped to `/api/v1/auth` (`hf_refresh` is HttpOnly; `hf_csrf` is readable for the `X-CSRF-Token` header) plus Origin checks; use the HTTPS profile or localhost when exercising cookies in a browser.
- The Angular auth shell keeps the 10-minute access token only in memory (never `localStorage`/`sessionStorage`), adds it as a Bearer header, maps API failures to Problem Details (`ApiProblem` with `code`/`traceId`/field errors), performs a single-flight `POST /api/v1/auth/refresh` with the `X-CSRF-Token` header, and retries eligible safe 401s (GET/HEAD/OPTIONS) once; failed writes are never retried automatically. Guards send anonymous visitors to `/auth/login`, separate candidate and staff shells, and check `/auth/me` permissions/roles; the public career portal (`/careers`), candidate portal (`/candidate`), staff portal (`/staff`) and auth screens (`/auth/login`, `/auth/register`, `/auth/accept-invitation`) are lazy-loaded with `/auth/me`-permission-driven menus. Staff admin screens live at `/staff/users`, `/staff/roles` and `/staff/masters` (permission-aware read-only vs manage variants); requisition screens live at `/staff/requisitions` (scoped list and HR approval inbox), `/staff/requisitions/new`, `/staff/requisitions/:id/edit` and `/staff/requisitions/:id` (detail, history, submit/cancel/approve/return/reject confirm dialogs). Future feature modules use permission-gated placeholder routes until their slices arrive; Angular Material is not installed yet — current auth/admin/requisition screens use plain Angular templates/SCSS (decision recorded in the TODO deferral log).

### Account authentication, sessions, authorization and recovery (HF-301/HF-302/HF-303/HF-304)

Start the development stack with `.\scripts\Run-Dev.ps1 -Migrate`. Send JSON with `email`, `password` (15–128 character passphrase) and `fullName` to `POST /api/v1/auth/register`; the response is `201` with a user ID and the server assigns only the Candidate role (any submitted `role`/`roles` fields are ignored).

For local development, open the verification email under `backend/src/HireFlow.API/App_Data/private-storage/email-pickup/` (or the configured `Storage__Root`). Submit `userId` and `token` to `POST /api/v1/auth/verify-email` (`204`); tokens expire after 24 hours and are single-use. Then `POST /api/v1/auth/login` with `email`/`password` returns a 10-minute JWT access token, `expiresIn` and sanitized `user` (`userId`, `displayName`, `roles`) after lockout and verification checks, and sets the refresh/CSRF cookie pair. Five failed attempts lock the account for 15 minutes (`429 ACCOUNT_LOCKED`); auth endpoints are also rate-limited per IP (`429 TOO_MANY_REQUESTS`).

`POST /api/v1/auth/refresh` requires the refresh/CSRF cookies, matching `X-CSRF-Token` header and an allowed `Origin`; it rotates the refresh token atomically and returns a new access token and `expiresIn`. Refresh tokens are opaque, stored only as SHA-256 hashes with a `FamilyId` and replacement link; presenting an already-rotated/revoked token revokes the whole family, and disabled/expired sessions are rejected. `POST /api/v1/auth/logout` uses the same cookie/CSRF/Origin checks, revokes the refresh family, clears both cookies and returns `204`. Access tokens carry a session id (`sid`) bound to the refresh family; protected requests check account active/email-confirmed status, security stamp, and an active family on the real database, so logout, password change/reset and family revocation take effect immediately. Refresh and CSRF cookies are `Secure`, `SameSite=Strict` and scoped to `/api/v1/auth` (`hf_refresh` HttpOnly; `hf_csrf` readable for the header). Tokens are never logged or persisted in localStorage by the API; raw refresh/CSRF tokens are stored only in cookies and response bodies (access token only).

`POST /api/v1/auth/forgot-password` always returns generic `202` for valid-format email addresses and sends a reset token (`Password reset token:` line in the local pickup message) only for active, verified accounts. `POST /api/v1/auth/reset-password` accepts `userId`, `token` and `newPassword` (`204`), is single-use, unlocks the account, revokes refresh families and invalidates existing access tokens. `POST /api/v1/auth/change-password` requires `Authorization: Bearer <accessToken>`, revokes refresh families and invalidates previous access tokens after success. Disabled/unverified accounts are denied at login, refresh, reset and protected requests. `GET /api/v1/auth/me` returns the authenticated account's `userId`, `displayName` (staff display name from `EmployeeProfile`), `roles`, `permissions` and `scope` (`{ candidateOnly }` plus optional `departmentId` for staff with an employee profile); login and refresh JWTs carry the same role-derived `perm` claims. The six-role permission catalog (24 codes, 48 role mappings) is seeded in `Permissions`/`RolePermissions`; `Admin` intentionally has no `Offer.CompensationRead`, `CandidateDocument.Read`, `Offer.Approve` or approval permissions. Authorization uses a default-deny fallback policy; permission policies (`perm:<code>`) and resource-scoped policies (`perm-scope:<code>:<kind>` for ownership, recruiter assignment, department or panel assignment) are evaluated without any admin bypass, and workflow-scoped checks require explicit allowed states. `NegativeAuthTests` covers TC-01–TC-04 and TC-07 at integration level (verification/sign-in candidate-only flow, lockout + throttling + generic reset, refresh replay family revocation and deactivated-user denial, registration role-escalation rejection + forged/expired token rejection, cross-origin/missing-CSRF refresh/logout rejection). The TC-04 unauthorized role-update checks are covered by `RoleAdministrationTests` (HF-403); the requisition scope part of TC-05 is covered by `RequisitionTests` (HF-504), while its job/publish part waits for HF-601/HF-604; TC-06 waits for HF-702/HF-801/HF-802/HF-1102, and browser E2E TC-01 is part of HF-1301.

Deployed environments send via authenticated TLS SMTP. Configure `Email__FromAddress` if the SMTP username is not the sender mailbox. Development pickup files contain usable verification/reset tokens and should stay in private storage.

### Staff administration, master data, permissions and demo seed (HF-401–HF-404)

- **Staff accounts** (`Users.Read` to read, `Users.Manage` to change): `GET /api/v1/users` (paged; `page`, `pageSize` ≤ 100, `search`, `sort=email|fullName`, `direction`, `isActive`, `role`, `departmentId`), `GET /api/v1/users/reference-data`, `GET /api/v1/users/{userId}`, `POST /api/v1/users`, `PUT /api/v1/users/{userId}`, `PATCH /api/v1/users/{userId}/status` and `POST /api/v1/users/{userId}/revoke-sessions`. Responses are sanitized staff/employee-profile DTOs with no tokens or password hashes and carry `ETag`; update/status require `If-Match` (428 missing, 412 stale). Creating a staff account sends a 24-hour invitation email; the invited person opens `/auth/accept-invitation#userId=...&token=...`, sets a 15–128 character passphrase, and `POST /api/v1/auth/accept-invitation` completes account setup once. Role changes, deactivation and revoke-sessions rotate the security stamp and revoke refresh sessions so existing access tokens stop working immediately; self-deactivation and self-removal of the Admin role are blocked. Audit actions: `StaffCreated`, `StaffUpdated`, `StaffRolesChanged`, `StaffStatusChanged`, `StaffSessionsRevoked`, `StaffInvitationAccepted`.
- **Master data** (`Masters.Read` for authenticated reads, `Masters.Manage` for writes): `/api/v1/masters/{type}` for `departments`, `designations`, `locations`, `skills`, `employment-types`, `work-modes`, `interview-types` and `rejection-reasons`; list with `page`, `pageSize`, `search` and `includeInactive` (honored only for managers), detail, create and update with `ETag`/`If-Match`. There is no delete route: values are deactivated and referenced records are retained. Inactive values are hidden from non-manager lookups. Audit actions: `MasterCreated`, `MasterUpdated`, `MasterActivated`, `MasterDeactivated`.
- **Role permissions** (`Admin` role + `Roles.Manage`; history also needs `Audit.Read`): `GET /api/v1/roles`, `GET /api/v1/permissions`, `GET/PUT /api/v1/roles/{id}/permissions` (role-version ETag, `If-Match` 428/412) and `GET /api/v1/roles/{id}/permission-history` (25 per page with `before` cursor). Guard rails keep `Users.Manage`/`Roles.Manage` Admin-only, prevent removing `Roles.Manage` from Admin and restrict the Candidate role to candidate permissions. Saving rotates member security stamps (old tokens 401; refresh reloads updated permissions) and records `RolePermissionGranted`/`RolePermissionRemoved` audit history.
- **Development demo seed** (`HF-404`): run `.\scripts\Run-Dev.ps1 -SeedDemo` (or set `Seed__Enabled=true`) in Development with `Storage:Provider=LocalPrivate` outside the web root. On startup the idempotent seeder guards on pending migrations, takes a SQL Server application lock, creates synthetic masters plus one synthetic confirmed account per role (`admin@`, `hr@`, `recruiter@`, `manager@`, `interviewer@`, `candidate@hireflow.example`) with runtime-generated random passwords, writes credentials only to private storage `demo-seed/credentials-*.json`, and preserves local edits/passwords on reruns. It never runs in Production or when disabled.

### Requisitions and approval workflow (HF-501–HF-504)

- **API** (permission policies; actor from JWT; ETag/`If-Match` on update and transitions with 428 missing / 412 stale):
  - `GET /api/v1/requisitions` (`Requisition.Read`): scoped paged list (`page`, `pageSize` ≤ 100, `search`, `sort=requestNo|status|createdAtUtc|updatedAtUtc|expectedJoiningDate|vacancyCount`, `direction`, `status`, `departmentId`, `fromUtc`, `toUtc`).
  - `POST /api/v1/requisitions` (`Requisition.Create`): creates a `Draft` for the manager's own department with generated `REQ-<year>-<0001>` request number → `201` with `Location` and `ETag`.
  - `GET /api/v1/requisitions/{id}` and `GET /api/v1/requisitions/{id}/history` (`Requisition.Read`): detail with derived `actions`, ETag and ordered transition/approval history; cross-department manager requests are concealed as `404 REQUISITION_NOT_FOUND`.
  - `PUT /api/v1/requisitions/{id}` (`Requisition.Create`, owner manager, Draft/Returned): editable fields with `If-Match`.
  - `POST /api/v1/requisitions/{id}/submit` (`Requisition.Create`, owner manager, Draft/Returned): validates fields and active masters at submission.
  - `POST /api/v1/requisitions/{id}/approve|return|reject` (`Requisition.Approve`, Submitted, not request owner): optional approval comment or required return/reject reason; self-review is `403 REQUISITION_SELF_APPROVAL`.
  - `POST /api/v1/requisitions/{id}/cancel` (owner manager on Draft/Returned, HR Head on Approved; reason required): terminal cancellation.
- Validation failures return `400 REQUISITION_INVALID` with field `errors` (vacancy count, ordered experience/salary ranges, ISO 4217 currency, priority `Low|Medium|High|Urgent`, bounded reason/comment, active masters and distinct skill IDs); invalid transitions return `409 INVALID_REQUISITION_TRANSITION`; approved records are immutable. Each transition writes the `RequisitionApprovals` row, audit entry and durable outbox event (`RequisitionSubmitted`/`Approved`/`Returned`/`Rejected`/`Cancelled`) in the same transaction; create/update write audit in the same transaction.
- **Angular**: `/staff/requisitions` shows the scoped list with filters/sort/search/pagination and an HR approval-inbox tab; `/staff/requisitions/new` and `/staff/requisitions/:id/edit` provide the form with active master lookups, scope-locked department and server field-error mapping; `/staff/requisitions/:id` shows detail, skills, history and permission/state-derived actions with accessible confirm dialogs. Plain Angular templates/SCSS, responsive down to 360px, covered by `requisition-list.spec.ts`, `requisition-form.spec.ts` and `requisition-detail.spec.ts`.

### Configuration and secrets

[`.env.example`](.env.example) lists every configuration key required by the Deployment §2 template with placeholders. Supply real values through `dotnet user-secrets`, environment variables or a deployment vault; `.env` files, certificates and connection strings are git-ignored. Required keys are validated on startup (`ValidateOnStart`), including `ConnectionStrings:HireFlow`, `Auth:Issuer/Audience/SigningKey`, `Storage:Provider/Root` (plus `Storage:ConnectionString` when `Provider=AzureBlob`), `Email:Host/Port/Username/Password`, `Notifications:MaxAttempts`, `PublicBaseUrl` and `Seed:Enabled`. Local demo seeding is gated by `Seed__Enabled` (default `false`; Development + private local storage only) and uses runtime-generated credentials written to private storage `demo-seed/credentials-*.json` — never static passwords in source.

### CI

[`.github/workflows/ci.yml`](.github/workflows/ci.yml) runs on pushes to `main`/`develop`/`feature/**` and pull requests targeting `main` with read-only `contents` permission: backend restore/build, clean migration application to a fresh CI database, architecture tests and real SQL Server integration tests (SQL Server 2022 service container, credentials from optional repository secret `SQL_SA_PASSWORD` or a per-run generated password), plus frontend `npm ci`, Vitest and production build. Do not add a CI badge until the workflow has actually run green.

## Demo (populate after implementation)

- Live demo: TBD
- Screenshots: add synthetic data screenshots when the demo is available
- Demo accounts: generated at runtime by the HF-404 seeder (`.\scripts\Run-Dev.ps1 -SeedDemo`) and written to private storage `demo-seed/credentials-*.json`; credentials are local-only and never committed or published
- Tests and CI badges: CI workflow is green (latest run `52771087621`, commit `d840015`; prior run `52557012522`, commit `8c48ca8`); no badges added yet

## Contributing

Read [AGENTS.md](AGENTS.md) first. Pick the next unchecked issue in [TODO.md](TODO.md) (one feature at a time), branch from `main` as `feature/HF-xxx-short-name`, follow the PR template and definition of done, and update TODO/traceability only with test evidence. Do not fabricate history, badges, metrics or completed checks. Report environment/setup issues in the issue tracker.

## License

No license is currently granted. The project owner has not selected a license; no `LICENSE` file is included and all rights are reserved by default. Choose and add a license before any public distribution or reuse. Use only your own code and permitted assets.
