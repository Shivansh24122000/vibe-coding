# AGENTS.md — guide for agents working on HireFlow

Read this file first. It is the operating guide for any AI or human contributor. It summarizes the authoritative specifications in [`docs/`](docs/); when this summary and a specification disagree, the specification wins **unless** it breaks the non-negotiable rules in §6, in which case stop and record the conflict instead of guessing.

Companion documents:

- [`TODO.md`](TODO.md) — checkbox tracker of all 56 backlog issues (`HF-xxx`), sprint gates and release gates. Pick work from here.
- [`docs/ImplementationPlan.md`](docs/ImplementationPlan.md) — phase-by-phase build sequence, dependencies, risks, cut list.
- [`docs/SprintBacklog.md`](docs/SprintBacklog.md) — source of issue IDs, estimates, milestones and issue template.

## 1. Project at a glance

HireFlow is a portfolio-oriented, single-organization Applicant Tracking System (ATS) covering the complete hiring lifecycle: manager submits a requisition → HR Head approves → recruiter publishes a job → candidate applies → recruiter screens/shortlists → interviews and panel evaluations → manager selects → recruiter prepares an offer → HR Head approves → recruiter releases → candidate accepts/declines → recruiter confirms joining or records no-show.

- **Six roles:** Admin, HR Head, Recruiter, Manager, Interviewer, Candidate. A staff user may hold several internal roles.
- **Clients:** one Angular SPA containing a public career portal, candidate portal and internal staff portal; mobile browser support only (no native app).
- **Target:** a tested, documented, repeatable `v1.0.0` release meeting [SRS §7](docs/SRS.md) release gates. MVP is one organization, one database, one deployment unit for the API.
- **Current status (2027-01-02):** Weeks 1-8 implemented; Week 3, Week 4, Week 5, Week 6, Week 7 and Week 8 gates passed and `v0.1.0`, `v0.2.0` plus `v0.3.0` tagged (Week 4 CI run [52557012522](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52557012522) green on `8c48ca8`). `backend/` has the .NET 10 solution (4 source + 3 xUnit test projects) with layer architecture tests (9 passing), unit tests (111 passing: permission catalog, resource-scope evaluator, requisition rules, job rules/snapshot, candidate profile rules and application rules), EF Core SQL Server `DbContext` + `InitialCreate`, `CandidateIdentity`, `AddRefreshTokens`, `AddAuthorizationCatalog`, `AddStaffDirectory`, `AddMasterData`, `AddRequisitions`, `AddJobs`, `AddCandidateProfileDetails`, `AddCandidateDocuments` and `AddApplications` migrations (`AuditLogs`, `OutboxMessages`, Identity GUID tables, `CandidateProfiles`, `CandidateEducation`, `CandidateExperience`, `CandidateSkills`, `CandidateDocuments`, `JobApplications`, `ApplicationStatusHistory`, `ApplicationNotes`, `RefreshTokens`, `Permissions`, `RolePermissions`, `Departments`, `Designations`, `EmployeeProfiles`, `Locations`, `Skills`, `EmploymentTypes`, `WorkModes`, `InterviewTypes`, `RejectionReasons`, `HiringRequisitions`, `RequisitionSkills`, `RequisitionApprovals`, `JobOpenings`, `JobSkills`, `JobRecruiters`), Problem Details (`code`/`traceId`/field `errors`), Serilog structured logging, `/health/live` + `/health/ready`, validated options (including optional `Auth:RateLimit:*`), `/api/v1/auth/me` (staff display name + `scope.departmentId`), JWT `perm` claims, default-deny permission+scope policies with no admin bypass for compensation/resumes, staff administration with one-time invitations (`/api/v1/users`, `/api/v1/auth/accept-invitation`), master data for all eight allowlisted types (`/api/v1/masters/{type}`), role permission administration with audit history (`/api/v1/roles`, `/api/v1/permissions`), a Development-only demo seeder gated by `Seed:Enabled` with runtime-generated passwords, requisitions (`/api/v1/requisitions` scoped list/detail/create/update with ETag/`If-Match`, BR-01 submit/approve/return/reject/cancel transitions with history, audit and outbox in the same transaction, owner/department scope and self-approval denial), jobs (`/api/v1/jobs` scoped list/detail/create/update with ETag/`If-Match`, BR-02 publish/hold/resume/close/cancel transitions with reason handling, audit and outbox in the same transaction, allocation caps under requisition row locks, assigned-recruiter/department scope, post-publish description-change audit; anonymous `/api/v1/public/jobs`, `/api/v1/public/jobs/{slug}` and `/api/v1/public/jobs/filters` exposing only Published unexpired jobs with concealed 404 otherwise), candidates (`/api/v1/candidates/me` profile GET/PUT with ETag/`If-Match` and active skills, owner-only scope; `/api/v1/candidates/me/documents` PDF-only versioned private upload with SHA-256, fail-closed scan states and orphan cleanup; owner-only `/api/v1/documents/{id}/download` for Ready files as attachments with concealed 404 for non-owners/recruiters and 403 for Admin), and applications (`POST /api/v1/jobs/{jobId}/applications` apply with verified candidate, accepting published unexpired job, ready owned resume and immutable v1 profile/job-requirement snapshots plus resume id, `APP-<year>-<0001>` numbering under serializable transaction + `sp_getapplock`, application/history/audit/outbox atomic writes and concurrent duplicate `409 APPLICATION_DUPLICATE`; scoped `GET /api/v1/applications` list, public-safe `GET /api/v1/applications/me`, role-specific `GET /api/v1/applications/{id}` with ETag/`If-Match`, BR-03 `screen|shortlist|reject|select` transitions with required reasons and manager-scoped selection/reversal, internal confidential notes `GET/POST /notes`, restricted internal vs candidate-safe `GET /history`, owner-only `POST /withdraw` blocked after `OfferAccepted` with offer-release/interview-cancellation hooks as no-ops until Weeks 9/11; job cancel blocked while live applications exist `409 JOB_HAS_LIVE_COMMITMENTS`; `/api/v1/documents/{id}/download` extended to authorized assigned-application staff while Admin stays 403 and unrelated/non-ready files remain concealed 404); real SQL Server integration fixture (80 passing integration tests, including `CandidateIdentityTests`, `AuthAccountTests`, `AuthSessionTests`, `AuthorizationTests`, `NegativeAuthTests`, `StaffAdministrationTests`, `MasterDataTests`, `RoleAdministrationTests`, `DemoSeedTests`, `RequisitionTests`, `JobTests`, `CandidateProfileTests`, `CandidateDocumentTests` and `ApplicationTests`); `frontend/hireflow-web/` has the Angular 22 auth shell plus permission-aware `/staff/users`, `/staff/roles`, `/staff/masters`, `/staff/requisitions` (list/approval inbox, form, detail/history with confirm/approve/return/reject dialogs), `/staff/jobs` (list, form, detail with publish/hold/resume/close/cancel dialogs), `/staff/applications` (scoped pipeline list, detail with action dialogs, notes, restricted history and resume download), public careers home, `/careers/jobs` search/filter list and `/careers/jobs/:slug` detail with auth-gated apply flow, `/candidate/profile` (My profile editor, resume upload/version list/scan status/download), `/candidate/applications` (list/detail with safe status/history, resume download and withdraw confirmation), and `/auth/accept-invitation` screens (in-memory access token, bearer/Problem-Details/single-flight-refresh/safe-retry interceptor, guards, `/auth/me`-driven menus, public/candidate/staff layouts under `/careers`, `/candidate`, `/staff`, `/auth`; plain templates/SCSS, Angular Material deferred) with 83 passing Vitest specs across 24 files. HF-101, HF-102, HF-104, HF-201–HF-204, HF-301–HF-304, HF-401–HF-404, HF-501–HF-504, HF-601–HF-604, HF-701–HF-704 and HF-801–HF-804 are done (31/56; GitHub backlog issues #1–#56 with epic labels `HF-01`–`HF-14` and milestones `v0.1.0`–`v1.0.0` created 2027-01-02 and `main` branch protection enabled blocking force-push/deletion; HF-103 open only for Project board columns pending a `project`-scope credential; prior CI runs: HF-302 [52321044606](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52321044606), HF-303 [52327097607](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52327097607), HF-304 [52328795885](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52328795885); Week 4 CI run [52557012522](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52557012522) green on `8c48ca8`; Week 5 CI run [52771087621](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52771087621) green on `d840015`); Week 3, Week 4, Week 5, Week 6, Week 7 and Week 8 gates passed; Week 6 verification (TC-13, TC-14 at integration + Angular component level, TC-08 sort/filter injection, job scope/TC-05 job part verified at integration level; browser E2E TC-12/TC-14 remain tracked to HF-1301, job cancellation live-commitment check to Weeks 8/11, background auto-close worker deferred) was followed by Week 6 CI run [52784633989](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52784633989) green on commit `3d85b9f`; `v0.2.0` is tagged on the Week 6 evidence commit. Week 7 verification (TC-06 document part and TC-09 pass at integration level; profile/resume UI covered by Angular Vitest; browser 360px/Playwright checks deferred to HF-1301, assigned-application document access deferred to Week 8) passed locally 2027-01-01: Release build 0 warnings/0 errors; architecture 9/9; unit 63/63; integration 73/73 on `DESKTOP-NBCGOQ1\SQLEXPRESS`; frontend Vitest 66/66 across 20 files; production build succeeded; `AddCandidateProfileDetails` and `AddCandidateDocuments` applied to `HireFlow_Dev` and a fresh database; Week 7 CI run [53161141543](https://github.com/Shivansh24122000/vibe-coding/actions/runs/53161141543) green on commit `15f73f0`. Week 8 verification (TC-15–TC-19 at integration + Angular component level; browser E2E TC-18 and 360px checks deferred to HF-1301; TC-19 interview-cancellation-while-scheduling waits for Week 9, offer-release hook for Week 11; interviewer panel scope waits Week 9) passed locally 2027-01-02: Release build 0 warnings/0 errors; architecture 9/9; unit 111/111; integration 80/80 on `DESKTOP-NBCGOQ1\SQLEXPRESS` (including `ApplicationTests` 7/7); frontend Vitest 83/83 across 24 files; production build succeeded (initial 305.73 kB raw / 82.54 kB estimated transfer); `AddApplications` applied to `HireFlow_Dev` and a fresh database (11 migrations); Week 8 CI run `53304346469` green on commit `d4d34cb`; annotated tag `v0.3.0` created on the Week 8 evidence commit. HF-103 stays open only for the GitHub Project board columns (`project` scope unavailable in stored git credential), Week 9 interviews are next, and later workflow features (interviews, offers) are not implemented yet. Section 3 shows the current layout plus targets.

## 2. Read before you work

Read in this order, as deep as your task requires:

1. [`TODO.md`](TODO.md) — find the unchecked issue you are implementing and its **Done when** criteria.
2. [`docs/ImplementationPlan.md`](docs/ImplementationPlan.md) — confirm the phase/week and gate you are in.
3. Task-specific specifications:

| If your task touches… | Authoritative documents |
|---|---|
| Roles, permissions, page inventory, functional scope | [FRD](docs/FRD.md), [Security §3–4](docs/Security.md) |
| State transitions, invariants, approval rules | [BusinessRules](docs/BusinessRules.md) |
| Tables, keys, constraints, indexes, report definitions | [DatabaseDesign](docs/DatabaseDesign.md) |
| Endpoints, payloads, status codes, ETags, validation errors | [APIReference](docs/APIReference.md) |
| Project boundaries, transactions, concurrency, background work | [Architecture](docs/Architecture.md), [ADR-0001](docs/ADR/0001-Architecture.md) |
| Uploads, tokens, logging, privacy, deployment checklist | [Security](docs/Security.md) |
| Tests and acceptance evidence | [TestCases](docs/TestCases.md), [SRS](docs/SRS.md) |
| Local setup, config keys, CI, native release/runbook | [Deployment](docs/Deployment.md) |
| Requirement → test mapping and review record | [Traceability](docs/Traceability.md) |
| Explicitly out-of-scope ideas | [FutureEnhancements](docs/FutureEnhancements.md) |

`docs/APIReference.md` is design input, not a generated OpenAPI contract. After endpoints exist, OpenAPI is generated from implemented controllers and DTOs; do not treat the Markdown table as hand-written source code.

If you find a contradiction between specs, do not silently pick one. Record the decision in the deferral/decision log in [`TODO.md`](TODO.md) (or add an ADR for architecture decisions) and update the affected specification before or alongside the code.

## 3. Repository structure (current scaffold and target)

```text
HireFlow/
  AGENTS.md  TODO.md  README.md  .editorconfig  .env.example  .gitignore
  .github/
    ISSUE_TEMPLATE/{feature,bug}.md  pull_request_template.md  workflows/ci.yml
  backend/
    HireFlow.slnx  global.json  .config/dotnet-tools.json  (dotnet-ef 10.0.16)
    src/
      HireFlow.API/             Program.cs, appsettings*.json, launchSettings.json, Configuration/ (validated options, DemoSeedStartup), Middleware/ (Problem Details, trace), Auth/ (auth + staff invitation controllers, JWT issuer, email sender), Authorization/ (permission policy provider, scoped resource handler), Admin/ (UsersController, RolesController, MastersController), Requisitions/ (RequisitionsController), Jobs/ (JobsController, PublicJobsController), Candidates/ (CandidateProfileController, DocumentsController), Applications/ (ApplicationsController); target Hubs/
      HireFlow.Domain/          Common/ (AuditLog, OutboxMessage, AuditableEntity), Organization/ (EmployeeProfile, Department, Designation, master entities), Requisitions/ (HiringRequisition, RequisitionSkill, RequisitionApproval), Jobs/ (JobOpening, JobSkill, JobRecruiter), Candidates/ (CandidateProfile, CandidateEducation, CandidateExperience, CandidateSkill, CandidateDocument), Applications/ (JobApplication, ApplicationStatusHistory, ApplicationNote); target Interviews/ Offers/ Events/
      HireFlow.Application/     Auth/ (account/session ports), Authorization/ (permission catalog, resource-scope evaluator), Admin/ (staff, masters, roles contracts), Requisitions/ (contracts, rules), Jobs/ (contracts, public contracts, rules, requirement snapshot), Candidates/ (contracts, rules), Applications/ (contracts, rules), Common/Interfaces/ (storage/scanner ports), Common/Models/, Common/Exceptions/; target Features/<Module>/ Validation/
      HireFlow.Infrastructure/  DependencyInjection.cs, Persistence/ (+ Configurations/, Migrations/), Identity/ (AccountService, RefreshTokenService), Authorization/ (permission/role seed data), Admin/ (UserDirectory, UserAdministration, MasterDataService, RoleAdministration, DemoDataSeeder), Requisitions/ (RequisitionService), Jobs/ (JobService, PublicJobService), Candidates/ (CandidateProfileService), Applications/ (ApplicationService), Storage/ (StorageOptions, LocalPrivateFileStorage, FileScanners); target Email/ BackgroundJobs/ Reporting/
    tests/
      HireFlow.UnitTests/  (Authorization/ permission catalog + resource-scope evaluator tests, Requisitions/ requisition rules tests, Jobs/ job rules + snapshot tests, Candidates/ candidate profile rules tests, Applications/ application rules tests)
      HireFlow.IntegrationTests/  (real SQL Server fixture + health/Problem Details/outbox/options/auth/authorization/negative-auth/staff/master/role/demo-seed/requisition/job/candidate/application tests)
      HireFlow.ArchitectureTests/  (layer dependency + purity tests)
  frontend/hireflow-web/
    angular.json  package.json  package-lock.json  proxy.conf.json  README.md
    src/app/      app.ts, app.html, app.config.ts, app.routes.ts, app.spec.ts, core/auth/ (service, interceptor, guards, menus, models), layouts/ (public/candidate/staff), features/ (applications [application.models], careers [careers-home, job-search, job-detail, public-job.models], auth [login, register, accept-staff-invitation], candidate [candidate-profile, candidate-application-list, candidate-application-detail], staff [user-directory, staff-account-editor, roles-page, masters-page, requisition-list, requisition-form, requisition-detail, requisition.models, job-list, job-form, job-detail, job.models, application-list, application-detail], shared)
  database/    (planned)
  docs/        local-only specifications, ImplementationPlan.md, ADR/ (excluded from Git via .git/info/exclude; do not stage or push)
  scripts/     Run-Dev.ps1 (native local launcher)
```

Create module folders as the relevant issue needs them. Keep migrations in `HireFlow.Infrastructure`. Do not invent a different architecture without an ADR.

## 4. Stack and toolchain

| Area | Decisions |
|---|---|
| Backend | C# / ASP.NET Core 10 Web API with controllers, EF Core, ASP.NET Core Identity |
| Database | Microsoft SQL Server (EF Core migrations are schema source of truth; selected parameterized ADO.NET queries/stored procedures for reports) |
| Frontend | Angular 22 (CLI 22.3.2, framework 22.3.4; zoneless, Vitest + jsdom), TypeScript 6, SCSS, standalone components, lazy feature routes, reactive forms, signals for local UI state, RxJS for async streams; Angular Material **not installed yet** — current auth/admin/requisition/job/careers/candidate/application screens use plain Angular templates/SCSS (decision logged in `TODO.md` deferral log) |
| Auth | Short-lived (10-min) in-memory JWT access token + rotating hashed opaque refresh token in a Secure HttpOnly SameSite cookie; CSRF + Origin checks on refresh/logout |
| Tests | xUnit 2.9.3 backend tests (architecture + unit tests for authorization catalog/scope evaluator + real SQL Server `WebApplicationFactory` integration tests); Playwright browser E2E; Vitest for Angular unit tests |
| Background/email | Durable `OutboxMessages` table + hosted-service worker (optionally Hangfire, **never both**); MailKit SMTP adapter; optional SignalR (cut-first) |
| Logging/ops | Serilog structured logs with trace/correlation IDs; `/health/live` and `/health/ready`; GitHub Actions CI; native local/demo release (no Docker); Azure optional/cut |
| Pin | .NET SDK via `global.json`; NuGet versions; `dotnet-ef` as local tool; Node/npm lockfile; release artifacts are the published native build outputs |

Environment snapshot (2026-12-27): .NET SDK 10.0.405, Node v24.19.0, npm 12.0.2, Git 2.55.0; SQL Server instances running locally, with **`DESKTOP-NBCGOQ1\SQLEXPRESS` (Windows integrated auth)** used for local development/integration tests (override with `HIREFLOW_TEST_SQL_SERVER`/`HIREFLOW_TEST_SQL_USER`/`HIREFLOW_TEST_SQL_PASSWORD`); **Docker CLI not detected and not used locally** (project-owner decision 2026-12-27 — native local run against local SQL Server; CI uses a GitHub-hosted runner SQL Server 2022 service container); global `dotnet ef` not installed — `dotnet-ef` 10.0.16 is a local tool in `backend/.config/dotnet-tools.json`. Angular 22.3.2 engines accept Node 24.19.0; toolchain and provider pins are recorded in [ADR-0002](docs/ADR/0002-Implementation-Baseline.md). License: project owner has not selected one; no `LICENSE` file is present — do not add one without owner approval. Use trusted development certificates — never disable TLS validation. Never commit secrets, connection strings or real applicant data; use user-secrets/environment variables and `.env.example` placeholders only. `docs/` is local-only (excluded via `.git/info/exclude`) — do not stage or push it.

Current verified commands (update this list when scripts change):

- From the repository root, run `.\scripts\Run-Dev.ps1` to start the API and Angular app. Use `-Migrate` to apply the EF migrations to the configured development database, `-SeedDemo` to enable the Development-only demo seeder (`Seed__Enabled=true`, creates synthetic accounts/masters with runtime-generated passwords written to private storage `demo-seed/credentials-*.json`), or `-Check` to verify both servers and shut them down.

- From `backend/`: `dotnet tool restore`; `dotnet build HireFlow.slnx --configuration Release` (0 warnings/errors); `dotnet test HireFlow.slnx --configuration Release` runs architecture tests (9 passing), unit tests (111 passing) and real SQL Server integration tests (80 passing as of 2027-01-02 on `DESKTOP-NBCGOQ1\SQLEXPRESS`; full-suite runs create/drop throwaway `HireFlow_IT_*` databases).
- Migrations (connection string only via environment/user-secrets, never committed): from `backend/`, set `$env:ConnectionStrings__HireFlow = "Server=<local-sql-instance>;Database=HireFlow_Dev;Trusted_Connection=True;TrustServerCertificate=True;Encrypt=True"`, then `dotnet dotnet-ef database update --project src/HireFlow.Infrastructure --startup-project src/HireFlow.API`; verified clean `InitialCreate` through `AddApplications` apply to fresh `HireFlow_Dev` on `DESKTOP-NBCGOQ1\SQLEXPRESS`.
- Run API: required configuration keys (`ConnectionStrings:HireFlow`, `Auth:Issuer/Audience/SigningKey` ≥32 chars, `Storage:Root`, `Email:Host/Username/Password`, etc.) must be supplied via user-secrets/environment or startup fails validation; `dotnet run --project src/HireFlow.API --launch-profile http` → http://localhost:5058; HTTPS profile listens on https://localhost:7058 (+ http 5058); `/health/live` and `/health/ready` exist; trust the dev cert with `dotnet dev-certs https --trust`.
- From `frontend/hireflow-web/`: `npm ci`, `npm start` → http://localhost:4200 with `/api` proxied by `proxy.conf.json` to http://localhost:5058, `npx ng test --watch=false` (83 passing Vitest specs across 24 files), `npm run build` (production bundle). No frontend lint script exists yet.
- CI: `.github/workflows/ci.yml` green on GitHub - latest [run 53304346469](https://github.com/Shivansh24122000/vibe-coding/actions/runs/53304346469) (commit `d4d34cb`, Week 8; prior Week 7 run [53161141543](https://github.com/Shivansh24122000/vibe-coding/actions/runs/53161141543), commit `15f73f0`, Week 6 run [52784633989](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52784633989), commit `3d85b9f`, Week 5 run [52771087621](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52771087621), commit `d840015`, and Week 4 run [52557012522](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52557012522), commit `8c48ca8`): backend restore/build/fresh migration/architecture/unit/SQL Server integration + frontend tests/build; re-verify after workflow or dependency changes.

## 5. Architecture rules (must follow)

- **Modular monolith, Clean Architecture layers.** Domain depends on nothing. Application depends on Domain and owns ports/interfaces. Infrastructure implements ports and depends on Application + Domain. API is the composition root. Enforce with architecture tests (`NFR-06`).
- **Feature organization.** Group code by module/feature, not by generic technical layers. No generic repository abstraction over EF Core; no full CQRS framework or event sourcing. Use explicit status history tables.
- **Commands and queries.** Commands: authorize actor → load aggregate → validate → execute domain behavior → persist history/audit/outbox → commit. Queries: read-only DTO projections, `AsNoTracking`, SQL pagination, scope filter applied **before** count/pagination. Never return EF entities or Identity objects from controllers.
- **Cross-module writes** go through application handlers, not controllers directly. A single database transaction protects invariants spanning modules; SQL reporting is read-only.
- **Concurrency.** Mutable business rows carry `rowversion`; detail responses carry ETag and user-driven writes/actions require `If-Match` (428 missing, 412 stale). Capacity and scheduling invariants use explicit row locks in consistent ID order plus database constraints.
- **Durable events.** A state change that needs email/notification writes an `OutboxMessages` row with a stable `EventKey` in the same transaction as the state change. The worker claims with a lease, processes idempotently, retries with bounded exponential backoff, records attempts, and never loses events. External email is at-least-once.
- **Files.** Storage abstraction with random object keys; `LocalPrivate` outside web root for development, private container for cloud. Validate/signature-check uploads, quarantine until scanned, fail closed, hash content, make ready versions immutable, authorize every download.
- **Angular.** Standalone components, lazy-loaded feature routes under `/careers`, `/candidate`, `/staff`, `/auth`; distinct public/candidate/internal layouts. Auth token in memory only. Interceptor handles bearer token, Problem Details, single-flight refresh and **one** retry on eligible 401 — never blindly retry failed writes. Guards redirect but are not a security boundary; the API enforces access. Navigation/menus come from `/auth/me`.
- **Errors.** Central exception handling produces Problem Details (`type`, `title`, `status`, `detail`, `code`, `traceId`, plus field `errors` for validation). Unexpected 500s expose only a trace ID. Log unexpected exceptions with trace ID and no sensitive payload.
- **Async and cancellation.** Default to async I/O and pass `CancellationToken` through handlers/queries.

## 6. Non-negotiable invariants

These come from [BusinessRules](docs/BusinessRules.md), [Security](docs/Security.md), [SRS](docs/SRS.md) and [DatabaseDesign](docs/DatabaseDesign.md). They are never optional and are never cut for time.

### Authorization and identity

- Registration is candidate-only; a candidate cannot register as staff or assign themselves roles. Internal accounts are provisioned by Admin. Disabled accounts are denied on protected requests.
- The actor is always derived from the access token — never accepted from a request body/query as authorization input.
- Every sensitive request enforces permission **and** resource scope: ownership, assigned recruiter, department, panel assignment, or current workflow. Default deny. No unrestricted admin bypass for salary/resume contents or files.
- No one approves their own requisition or offer (HR Head self-approval denied even if they also hold the authoring role).
- Candidates never see internal notes, confidential rejection reasons, other candidates' data, evaluations, or offers that are not their own released revisions. Interviews expose no other candidate's personal details.
- Refresh tokens: opaque, stored only as hash, rotated atomically, reuse revokes the whole family; sessions revoked on password reset/change, deactivation or admin revoke. No tokens in localStorage, query strings or logs.

### Workflow and concurrency

- All transitions are server-side, use canonical state strings, validate current state + permission + scope, and append history/audit (and outbox event when notification is required) **in the same transaction**. No arbitrary status PATCH. Invalid transition → 409; invalid input → 400; unauthorized → 403 or concealed 404.
- **Requisitions (BR-01):** approved records are immutable in MVP; extra headcount needs a new requisition. Total job allocations must never exceed approved vacancy count (lock requisition row). Rejection/return require a reason. Rejected and Cancelled are terminal.
- **Jobs (BR-02):** publish/resume require approved requisition, valid allocation, assigned recruiter and a future deadline. Public queries exclude non-accepting/expired jobs regardless of background worker state. Closing a job does not terminate existing applications. Cancellation is blocked while live applications/offers/hires exist. Published description changes are audited; existing applications rely on their frozen requirement snapshot.
- **Applications (BR-03):** one lifetime application per job + candidate (database unique constraint; concurrent duplicate → one 201, one 409 `APPLICATION_DUPLICATE`). Apply requires a verified candidate, accepting job before deadline, and a ready resume owned by that candidate. Persist profile snapshot, job-requirements snapshot and immutable resume version; later profile/resume edits must not change the submission. Withdrawal is allowed by the owning candidate until an offer is accepted; it atomically releases open offers and cancels scheduled interviews. Rejected/Withdrawn/Joined/NotJoined are terminal in MVP.
- **Interviews (BR-04):** ordered rounds unique per job; required rounds are not redesigned after interviewing starts. One active interview slot per application/round. Start < end and future (UTC). Check overlaps for both candidate and panel with half-open intervals (`existing.StartUtc < proposed.EndUtc AND existing.EndUtc > proposed.StartUtc`) inside a transaction with locks in consistent ID order. Conflict → 409 `INTERVIEW_OVERLAP` without leaking others' details. Reschedule clears confirmation, audits the old time and emits an event. Cancelled/NoShow permit a new attempt. Next required round starts only after the previous round is completed with all required feedback submitted.
- **Evaluations and selection (BR-05):** one evaluation per assigned panel member. Scores for required criteria are integers 1–5; weights are positive and total 100 per rubric version; weighted rating = `sum(score × weight) / 100`. Draft is editable; Submitted is immutable except an authorized HR Head reopen with reason before final selection, preserving a restricted snapshot revision. Manager selection is department-scoped and requires every required round Completed and all assigned panel feedback Submitted; record reason. Scoring never auto-rejects.
- **Offers and capacity (BR-06):** offer only for a Selected application; one nonterminal offer revision per application; compensation within the approved requisition range, valid ISO currency, future expiry, joining date and reporting manager set. Approved/released terms are never edited — create a new revision after closure. Release reserves one vacancy under a transaction lock on the job row: `reserved = Released + Accepted`, `filled = Joined`, `available = AllocatedVacancies − reserved − filled` and never negative. Accept is owning-candidate-only, strict `now < expiry`, with current ETag, exactly once; a recruiter can never accept on the candidate's behalf. Decline/expire/rescind release the reservation and return the application to Selected unless it is Withdrawn; no-show on Accepted releases the reservation and marks NotJoined. Cancelled jobs cannot release offers. Offer letter PDFs are generated server-side from approved immutable terms.

### API and data conventions

- Base route `/api/v1`; camelCase JSON; ISO 8601 UTC timestamps; enum strings; GUIDs for Identity user IDs; bigint integer business IDs; decimal amounts paired with ISO currency; `Problem Details` errors with stable `code` and `traceId`.
- Create → 201 + `Location`; read/action returning representation → 200; no-body → 204. GET detail includes ETag (base64 rowversion); mutable updates/actions require `If-Match` (428/412). 409 conflict/invalid state/duplicate/allocation; 400 invalid input; 401; 403; 404 for absent or concealed; 413 oversize; 415 unsupported type; 429 rate limited.
- Lists: `page=1&pageSize=20&sort=field&direction=asc` plus optional filters; page size capped at 100; server-side sort/filter allowlist; deterministic ordering with secondary ID sort.
- SQL conventions: bigint IDENTITY business keys, uniqueidentifier Identity keys, matching FK types, `nvarchar` human text, `varchar` controlled codes, `datetime2(7)` UTC, `decimal(19,4)` amounts, `char(3)` currency; audit columns (`CreatedAtUtc`, `UpdatedAtUtc`, `CreatedBy`, `UpdatedBy`) and `rowversion` on mutable business rows; immutable history tables carry actor/time/reason; explicit delete policies (restrict business history, cascade only owned draft children); index FK columns; check constraints in SQL Server as well as domain validation. Never rely on UI-only validation.
- Migrations live in `HireFlow.Infrastructure`, are versioned and reviewed, applied as a separate step; production application principal does not modify schema. Do not run down migrations casually in production.

### Security, files and privacy

- Uploads: PDF resumes only (max 5 MB), verify file signature and media type, generate random storage keys, store outside the web root, keep files quarantined until scanning succeeds, fail closed when the scanner is unavailable, expose scan status to the candidate, make ready versions immutable, delete orphan objects on failure. Downloads require API authorization, serve ready files only as attachments; never expose public resume URLs.
- Never log request bodies, tokens/passwords, resumes, candidate contact data, salary/compensation or detailed evaluation comments. Audit logs record actor, time, entity, action, state transition and reason only, and are append-only (application account cannot update/delete them).
- CSV exports: allowlist report columns, parameterize queries, and neutralize spreadsheet formula injection.
- Seed only fabricated/synthetic people and data. Never seed static passwords in source — demo credentials are generated at runtime for local use only. Remove secrets/demo accounts before sharing.

## 7. Canonical status strings

Use these exact strings; do not invent aliases.

| Entity | States |
|---|---|
| Requisition | `Draft`, `Submitted`, `Returned`, `Approved`, `Rejected`, `Cancelled` |
| Job opening | `Draft`, `Published`, `OnHold`, `Closed`, `Cancelled` |
| Application (internal) | `Applied`, `Screening`, `Shortlisted`, `Interviewing`, `Selected`, `Offered`, `OfferAccepted`, `Joined`, `NotJoined`, `Rejected`, `Withdrawn` |
| Application (candidate-visible mapping) | `Submitted`, `Under review`, `Shortlisted`, `Interview`, `Under consideration` (Selected), `Offer available`, `Offer accepted`, `Joined`, `Not proceeding`, `Withdrawn`, `Not joined` |
| Interview | `Scheduled`, `Confirmed`, `Completed`, `Cancelled`, `NoShow` |
| Evaluation | `Draft`, `Submitted` |
| Offer | `Draft`, `PendingApproval`, `Approved`, `Returned`, `Rejected`, `Released`, `Accepted`, `Declined`, `Expired`, `Rescinded`, `Joined`, `NotJoined` |
| Candidate document scan | `Quarantined` → `Ready` or `Rejected` |

Transitions are defined authoritatively in [BusinessRules](docs/BusinessRules.md); the table above lists states only. Key report metric definitions are in [DatabaseDesign §6](docs/DatabaseDesign.md) — use those cohorts, not current-stage counts.

## 8. Testing and evidence

- **Unit tests:** domain state machines, validation, weighted ratings and calculations. Aim for ≥80% domain branch coverage; coverage does not replace scenario tests.
- **Integration tests:** `WebApplicationFactory` + isolated **real SQL Server** database (local SQL Server instance locally; CI SQL Server service/instance). Do not use EF InMemory for constraints, transactions or rowversion. Cover permissions/resource scope, negative cases, concurrency, rollback/outbox atomicity, ETag 412/428 and pagination/sort injection.
- **E2E:** Playwright fixtures per test with isolated seed data; complete happy path and role navigation; fake clock and synthetic PDF fixture; never wait real days.
- **Test doubles:** injected clock for expiry, fake SMTP transport, test storage/scanner doubles. Production code must still fail closed for uploads.
- **Test roles** from [TestCases](docs/TestCases.md): M1 (manager, IT), M2 (manager, Sales), H1 (HR Head), R1 (assigned IT recruiter), R2 (unrelated recruiter), I1/I2 (panel), C1/C2 (candidates), A1 (admin). Use synthetic data only.
- **Traceability:** reference `TC-xx` in tests/issues. Update [Traceability](docs/Traceability.md) review record and tick items in [`TODO.md`](TODO.md) **only with concrete evidence** (test names/links, CI run, command output). Never fabricate commits, badges, screenshots, metrics or results; if you did not run a check, say so.

## 9. Agent workflow

1. **Pick work.** Take the next unchecked issue from [`TODO.md`](TODO.md) in phase/week order unless the user directs otherwise. Keep one feature in progress (WIP = 1). If asked for work not in the backlog, map it to the relevant `FR-xx`/`BR-xx` and stay within MVP scope.
2. **Prepare.** Mark the issue in progress if you are maintaining the board; create a short-lived branch like `feature/HF-501-requisition` (from `main`, or `develop` if the chosen model uses it). Read the issue, the specs in §2 and the existing code before editing.
3. **Implement the slice.** Schema/migration → domain rules → application handler → API contract → Angular UI → tests, as applicable. Keep changes scoped; do not do unrelated refactors or add unrequested features. Follow surrounding style once code exists.
4. **Verify.** Run the relevant build, tests and lint (current verified commands are in §4; see [Deployment](docs/Deployment.md) for the target pipeline). Run integration tests against real SQL Server when constraints/transactions/locks change. Add a failing regression test before fixing a bug where practical.
5. **Record.** Tick the issue in `TODO.md` only when its **Done when** criteria and the PR checklist in §10 are met; update the progress counts. At sprint close, tick the sprint gate, update traceability evidence, tag milestones only when the whole milestone is satisfied, and log cuts/deferrals/decisions in the deferral log.
6. **Report.** Summarize changes, tests actually run, evidence and any remaining risks/blockers. Do not mark work done or claim a test passed without running it.

**If you are blocked or face a missing decision:** choose the conservative option consistent with the specs, do not cut security/integrity safeguards, record the decision in the deferral log (or ADR for architecture changes), and tell the user. Time-pressure cuts are allowed only in the pre-approved order in [`TODO.md`](TODO.md): permission editor → rich calendar → PDF styling → SignalR → advanced exports → Azure deployment.

## 10. Definition of done (per PR/issue)

- [ ] Linked to `HF-xxx`; requirement/rule IDs (`FR-xx`, `BR-xx`) and test IDs (`TC-xx`) referenced.
- [ ] Server validates payload, state transition, permission and resource scope; actor comes from the token.
- [ ] State change writes history/audit and outbox event in the same transaction where applicable.
- [ ] Mutable writes honor rowversion/ETag and `If-Match`; concurrency-sensitive paths use locks/constraints with tests.
- [ ] DTO projections only; no EF entities or Identity objects exposed; no confidential fields in routine projections.
- [ ] Tests added/updated at the right levels and passing; negative, permission and concurrency cases covered where applicable.
- [ ] UI (if any) is accessible (labels, keyboard, focus/errors), responsive down to 360px, and handles loading/empty/error states.
- [ ] No secrets, real PII, salary or evaluation comments in code, seed, logs or commits; migrations reviewed and apply cleanly to a fresh database.
- [ ] `TODO.md`, traceability and relevant docs updated only with evidence; unrelated changes excluded.

## 11. Do not do

- Do not implement [FutureEnhancements](docs/FutureEnhancements.md) (`FUT-01`–`FUT-14`), multi-tenancy, SSO/OIDC, native mobile, payroll, onboarding automation, background checks, job-board integrations, video hosting, resume parsing, AI screening/ranking or automated rejection before v1.0.0.
- Do not introduce microservices, full CQRS/event sourcing, generic repositories, EF InMemory integration tests, public resume URLs, localStorage tokens, static seeded passwords, or real applicant data.
- Do not run both a hosted-service worker and Hangfire for the same job; pick one and record the decision.
- Do not edit generated OpenAPI by hand to fake contract compliance; generate it from implemented controllers/DTOs.
- Do not mark requirements/tests/issues complete without evidence, and do not claim features status, CI badges, demo links or measured numbers that do not exist.
- Do not commit `.env`, secrets, connection strings, certificates or private keys.

## 12. Where to record what

| What | Where |
|---|---|
| New issue/status, estimates, sprint scope | [`docs/SprintBacklog.md`](docs/SprintBacklog.md) + `TODO.md` |
| What you are working on / completed / deferrals | [`TODO.md`](TODO.md) (checkboxes, progress counts, deferral log) |
| Test evidence and requirement status | [`docs/Traceability.md`](docs/Traceability.md) review record |
| Architecture decision or deviation | New ADR in `docs/ADR/` (and note in deferral log) |
| Requirement, rule, schema, API or security change | The relevant spec in `docs/`, corrected before/with code |
| Observed environment issues, setup commands, runbook | [`docs/Deployment.md`](docs/Deployment.md) and README |

## 13. Keeping this guide current

Update `AGENTS.md` whenever the scaffold adds real commands/scripts, package choices, folder names, test fixtures or workflow conventions that differ from §3–§4. Keep it concise and pointer-based — do not copy full specifications here. Changes to §6 invariants require a corresponding, reviewed change to the source specs (and an ADR if architectural).
