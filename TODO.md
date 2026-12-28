# HireFlow implementation TODO

Tracking companion to the [Implementation Plan](docs/ImplementationPlan.md); working rules for contributors and agents are in [AGENTS.md](AGENTS.md). Issue IDs, estimates and sprint deliverables come from [Sprint Backlog](docs/SprintBacklog.md); acceptance criteria come from [FRD](docs/FRD.md), [BusinessRules](docs/BusinessRules.md), [APIReference](docs/APIReference.md), [DatabaseDesign](docs/DatabaseDesign.md), [Security](docs/Security.md), [TestCases](docs/TestCases.md) and [Deployment](docs/Deployment.md).

**Current status (2026-12-28):** Week 2 complete and gate passed; Week 3 has HF-301 identity/account flows, HF-302 session/refresh/revocation flows and HF-303 authorization policies/Angular auth shell (candidate-only registration, email verification, password policy/lockout/throttling, generic forgot/reset, change password, disabled-account denial, 10-minute JWT access tokens bound to refresh families with `perm` claims, rotating hashed opaque refresh tokens with reuse-detection family revocation, Secure/HttpOnly/SameSite cookies scoped to auth routes, CSRF/Origin checks, logout/session revocation, 24-code permission catalog and six-role seed, `/auth/me`, default-deny authorization with permission+resource-scope policies and no admin salary/resume bypass, Angular in-memory auth service, bearer/Problem-Details/single-flight-refresh/safe-retry interceptor, guards, permission-driven menus and public/candidate/staff layouts under `/careers`, `/candidate`, `/staff` and `/auth`), and HF-304 negative auth matrix tests (TC-01 register/verify/sign-in, TC-02 lockout/throttling/generic reset, TC-03 refresh replay family revocation + deactivated-user denial, TC-04 registration escalation rejection + forged/expired token rejection, TC-07 cross-origin/missing-CSRF refresh/logout rejection; TC-05/TC-06, the unauthorized role-update endpoint and browser E2E TC-01 remain with their owning slices/HF-1301). EF Core SQL Server `DbContext` migrations (`InitialCreate`, `CandidateIdentity`, `AddRefreshTokens`, `AddAuthorizationCatalog`) applied cleanly to `HireFlow_Dev` and throwaway integration databases; Problem Details/trace logging/health endpoints/validated options and CI workflow remain green (HF-301 run [52318398183](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52318398183) on `04396ef`; HF-302 run [52321044606](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52321044606) on `b3f3c01`; HF-303 run [52327097607](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52327097607) on `292c633`; HF-304 run [52328795885](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52328795885) on `6e53339`). **11 / 56 issues complete** (HF-101, HF-102, HF-104, HF-201, HF-202, HF-203, HF-204, HF-301, HF-302, HF-303, HF-304); Week 3 gate passed (TC-01–04 and TC-07 verified at integration level; TC-05/TC-06, role-update endpoint and browser E2E TC-01 are tracked with their owning slices/HF-1301); HF-103 awaits owner GitHub board setup; Week 4 admin/masters and business workflow features remain open.

## How to use this tracker

- Work on one feature at a time (WIP limit 1). Move issues through Backlog → Ready → In Progress → Review → Testing → Done.
- Check `[x]` only when the issue's **Done when** criteria and the cross-cutting definition of done in the plan are met. Do not mark work complete based on documentation alone.
- After checking an issue, update the progress summary counts below. At sprint close, check the sprint gate, update evidence in [Traceability](docs/Traceability.md), and tag the milestone when listed.
- Record cuts, deferrals and decisions in the [Deferral and decision log](#deferral-and-decision-log). Never cut the safeguards listed in the plan.
- Suggested issue branch: `feature/HF-501-requisition`. Reference requirement, rule and test IDs in commits and PRs.

## Progress summary

| Phase | Weeks | Milestone | Issues done | Est. hours | Status |
|---|---:|---|---:|---:|---|
| 1. Foundation, identity & administration | 1–4 | v0.1.0 | 11 / 16 | 59 | In progress |
| 2. Requisitions & jobs | 5–6 | v0.2.0 | 0 / 8 | 33 | Not started |
| 3. Candidates & applications | 7–8 | v0.3.0 | 0 / 8 | 35 | Not started |
| 4. Interviews, evaluations & offers | 9–11 | v0.4.0 | 0 / 12 | 54 | Not started |
| 5. Notifications, reports & dashboard | 12 | v0.5.0 | 0 / 4 | 18 | Not started |
| 6. Hardening & release | 13–14 | v1.0.0 | 0 / 8 | 34 | Not started |
| **Total** | **14** | | **11 / 56** | **233** | **In progress** |

Status values: Not started · In progress · Blocked · Done.

## Milestones

- [ ] **v0.1.0** (end of Week 4) — setup, auth, masters
- [ ] **v0.2.0** (end of Week 6) — approved requisition and public jobs
- [ ] **v0.3.0** (end of Week 8) — candidate application and screening
- [ ] **v0.4.0** (end of Week 11) — interview, offer and joining; complete P0 demo
- [ ] **v0.5.0** (end of Week 12) — notifications and reporting
- [ ] **v1.0.0** (end of Week 14) — tested, documented, repeatable release

---

## Phase 1 — Foundation, identity and administration (Weeks 1–4) → v0.1.0

### Week 1 — HF-01 Planning

- [x] **HF-101** Confirm MVP, roles and permission matrix (2h)
  - Done when: single-organization MVP lifecycle, six roles and the permission matrix are reviewed against FRD §2/§7 and the cut list; open decisions (license, PDF library, scanner, SMTP, deployment target, retention, permission-editor scope) are decided or assigned an owner.
  - Done 2026-12-27: decisions recorded in [ADR-0002](docs/ADR/0002-Implementation-Baseline.md) (toolchain pins, PDFsharp/MigraDoc, ClamAV fail-closed scanner, MailKit SMTP, hosted outbox worker, **native local demo target — no Docker** per owner decision 2026-12-27, provisional illustrative retention). License remains unselected per owner decision 2026-12-27 (no `LICENSE` file); GitHub remote still pending owner action; permission editor kept for now (revisit end of Week 3).
- [x] **HF-102** ER and state diagrams (4h)
  - Done when: DatabaseDesign ER diagrams and BusinessRules state machines are checked for consistency (canonical status strings, approval versioning, composite candidate/document FK, index coverage) and any corrections are committed before schema work begins.
  - Done 2026-12-27: reviewed ER diagrams and BR-01–BR-07 state machines against the API catalog and DB dictionary. No blocking contradictions found; implementation clarifications logged below (EvaluationCriteria FK to RoundId, strict `now < deadlineUtc` for apply, request-time expiry checks plus Week 12 worker sweep, audit viewer under FR-14/FR-15). No blocking spec edits required before Week 2; no license/schema-dependent code written yet.
- [ ] **HF-103** Repo and issue templates (2h)
  - Done when: Git repository initialized; `.gitignore`, `.editorconfig`, `.env.example` placeholders and README/issue templates in place; branching model chosen; GitHub board columns (Backlog, Ready, In Progress, Review, Testing, Done) and backlog issues created; no secrets committed.
  - Progress 2026-12-27: Git initialized on `main`; branch model chosen (short-lived `feature/HF-xxx-*` branches); `.gitignore`, `.editorconfig`, `.env.example`, `.github/ISSUE_TEMPLATE/feature.md`, `.github/ISSUE_TEMPLATE/bug.md` and `.github/pull_request_template.md` created. GitHub remote added (`origin` → https://github.com/Shivansh24122000/vibe-coding) and `main` pushed (merge commit `ab26060`; remote placeholder README superseded by project README). **Pending (project owner in GitHub UI):** enable protected `main`, configure project board columns (Backlog, Ready, In Progress, Review, Testing, Done) and create backlog issues from SprintBacklog.
- [x] **HF-104** Scaffold and build (4h)
  - Done when: .NET 10 SDK pinned via `global.json`; Angular 22 ↔ Node/npm compatibility verified and lockfile committed; backend solution with Domain/Application/Infrastructure/API and test projects created with references per Deployment §1; Angular `hireflow-web` (routing, SCSS, standalone) builds; dev proxy, HTTPS dev certificate and ports (4200/5058) documented; license decided or recorded as pending.
  - Done 2026-12-27: .NET SDK 10.0.405 pinned in `backend/global.json`; `HireFlow.slnx` with 4 source projects + 3 xUnit test projects (references verified); Angular CLI 22.3.2 / Angular 22.3.4 / Node 24.19.0 (satisfies `^24.15.0` engines) with committed `package-lock.json`; proxy `proxy.conf.json` and ports 5058/7058/4200 documented in README. Verified: `dotnet build HireFlow.slnx --configuration Release` (0 warnings, 0 errors); backend `dotnet test` exits 0 with no tests yet; `npx ng test --watch=false` (2/2 passing); `npm run build` succeeds. License recorded as pending owner decision in ADR-0002.

- [ ] **Week 1 gate:** docs committed; backend and frontend build succeeds; issue board populated.
  - Status 2026-12-27: builds/tests pass and local commits created; gate stays open only for GitHub remote, board columns and backlog issue creation (HF-103, project owner).

### Week 2 — HF-02 Foundation

- [x] **HF-201** Layer references (3h)
  - Done when: reference graph matches Architecture §1 (Domain → none; Application → Domain; Infrastructure → Application + Domain; API → Application + Infrastructure) and all projects build cleanly.
  - Done 2026-12-27: `HireFlow.ArchitectureTests` (`LayerDependencyTests`, 9 passing) enforces the exact project reference graph and assembly dependencies (Domain has no project/package refs; Application → Domain only; Infrastructure → Application + Domain; API → Application + Infrastructure; Domain references none of EF Core/ASP.NET/Infrastructure/Application, Application none of EF Core/ASP.NET/Infrastructure/API, Infrastructure none of API/ASP.NET). Verified: `dotnet build HireFlow.slnx --configuration Release` — 0 warnings, 0 errors.
- [x] **HF-202** DB and migrations (5h)
  - Done when: SQL Server `DbContext` with DatabaseDesign §1 conventions (UTC `datetime2(7)`, `decimal(19,4)`, `char(3)` currency, bounded strings, audit columns, rowversion, state checks); foundation tables `AuditLogs` and `OutboxMessages` plus outbox writer abstraction; `dotnet-ef` pinned as local tool; `InitialCreate` migration applies cleanly to a fresh database; no connection strings committed.
  - Done 2026-12-27: `HireFlowDbContext` applies `datetime2(7)` to all `DateTime` properties, `decimal(19,4)` to decimals, `char(3)` to `Currency`-named properties, bounds `varchar` codes, configures `rowversion` on `AuditableEntity` for future mutable entities, and rejects audit log modification/deletion in `SaveChanges`. `AuditLogs`/`OutboxMessages` configurations define check constraints (`CK_OutboxMessages_Status`, `CK_OutboxMessages_PayloadJson`, `CK_OutboxMessages_Attempts_NonNegative`, blank guards) and indexes (`IX_AuditLogs_Object_OccurredAt`, `IX_AuditLogs_OccurredAt`, `UQ_OutboxMessages_EventKey`, `IX_OutboxMessages_Poll`). Added Application ports `IOutboxWriter`/`IAuditLogWriter` with Infrastructure writers. `dotnet-ef` 10.0.16 pinned in `backend/.config/dotnet-tools.json` (`dotnet tool restore` verified). `InitialCreate` applied cleanly via `dotnet dotnet-ef database update` to fresh `HireFlow_Dev` on `DESKTOP-NBCGOQ1\SQLEXPRESS` (Windows auth; connection string supplied only via `ConnectionStrings__HireFlow` env var for the command, none committed), verified tables/constraints/indexes via sqlcmd and integration tests. Integration tests cover column types, unique `EventKey`, invalid status/JSON, outbox validation and audit immutability.
- [x] **HF-203** Problem Details and logging (4h)
  - Done when: central exception handling maps 400/401/403/404/409/412/413/415/428/429/500 to Problem Details with `code` and `traceId`; structured logging with correlation/trace ID and no bodies, tokens, resumes, salary, contact data or evaluation comments; `/health/live` and `/health/ready` behave correctly (DB outage fails readiness, liveness stays healthy); configuration options validate the keys in Deployment §2.
  - Done 2026-12-27: `ExceptionHandlingMiddleware` maps `AppException` subclasses for all listed statuses to Problem Details (`type,title,status,detail,code,traceId`, validation `errors`); 500 returns generic detail only and logs the exception with trace id; `StatusCodePages` and invalid-model-state factory emit the same shape. Serilog structured console logging with `TraceId` in `LogContext`, response header `X-Trace-Id`, request template excluding query strings/bodies; no bodies/tokens/credentials logged. `/health/live` (no checks) and `/health/ready` (DB check; 503 when DB unreachable and no exception text leaked) covered by `HealthEndpointTests`. Deployment §2 keys validated on startup via `ValidateOnStart` (`Auth`, `Storage`, `Email`, `Notifications`, `PublicBaseUrl`, `Seed`, `ConnectionStrings:HireFlow`; AzureBlob requires connection string) covered by `OptionsValidationTests`. Verified 2026-12-27: build 0 warnings/0 errors; architecture tests 9/9; full integration suite 31/31 against real SQL Server `DESKTOP-NBCGOQ1\SQLEXPRESS` (Windows auth; includes 12 `OptionsValidationTests`, 5 outbox/audit persistence & schema tests, 2 health tests and 12 Problem Details tests).
- [x] **HF-204** Architecture tests and CI (3h)
  - Done when: architecture tests enforce dependency direction and Domain purity; integration test host uses a real SQL Server fixture (no EF InMemory for constraints/transactions/rowversion); CI workflow runs restore/build/tests; baseline CI is green.
  - Done 2026-12-27: architecture tests (9/9) enforce exact project graph and assembly purity for Domain/Application/Infrastructure/API. `SqlServerFixture` creates a unique throwaway real SQL Server database (`HireFlow_IT_<guid>`), runs `Database.MigrateAsync()`, tests against it and drops it; local default server `DESKTOP-NBCGOQ1\SQLEXPRESS` Windows auth, CI overrides via `HIREFLOW_TEST_SQL_SERVER`/`HIREFLOW_TEST_SQL_USER`/`HIREFLOW_TEST_SQL_PASSWORD`; no EF InMemory. Local full backend test run: 9 architecture + 31 integration passing. CI workflow `.github/workflows/ci.yml` (commit `d21cd6d`) green on GitHub: [run 52147099527](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52147099527) — backend job passed Initialize containers, SQL Server readiness, restore tools, restore/build Release, fresh CI database migration (`HireFlow_CI`) and architecture + real SQL Server integration tests; frontend job passed `npm ci`, Vitest unit tests and production build. (An earlier workflow attempt `09005c7` failed at container health check; replaced by an explicit SQL Server readiness step.)

- [x] **Week 2 gate:** clean migrations apply to a fresh database; CI build, architecture tests and integration fixture pass.
  - Done 2026-12-27: clean `InitialCreate` migration verified locally on fresh `HireFlow_Dev` on `DESKTOP-NBCGOQ1\SQLEXPRESS`; architecture (9/9) and real-SQL integration (31/31) tests pass locally; CI run [52147099527](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52147099527) green (backend + frontend).

### Week 3 — HF-03 Auth

- [x] **HF-301** Identity and email verification (5h)
  - Done when: ASP.NET Core Identity configured with GUID keys; candidate-only registration; verification email/token flow (dev transport double), password policy, lockout and throttling, generic forgot/reset responses, change password; candidate cannot self-assign staff roles; disabled accounts are denied.
  - Done 2026-12-28: ASP.NET Core Identity configured with GUID users/roles, `CandidateProfiles`, seeded Candidate role and `CandidateIdentity` migration (verified no pending model changes; applied fresh by integration fixture). Candidate-only registration ignores submitted `role`/`roles` fields and assigns only Candidate; 24-hour purpose-bound email confirmation and password-reset tokens are delivered via local private-storage pickup in Development/Testing and SMTP in deployed environments. Passwords require 15–128 characters; failed sign-in enforces Identity lockout (5 attempts/15 minutes, `429 ACCOUNT_LOCKED`) and per-IP fixed-window throttling policies for auth/password-reset (`429 TOO_MANY_REQUESTS`, defaults 30/min and 5/min with optional `Auth:RateLimit:*` overrides). `forgot-password` returns generic `202` for unknown/unverified/inactive accounts without email; `reset-password` is single-use, unlocks the account, invalidates access tokens, and returns generic `400 INVALID_PASSWORD_RESET` for invalid tokens/users; `change-password` requires a valid bearer token and updates the security stamp. Disabled/unverified accounts are denied at login, reset and protected requests (access-token validation checks `IsActive`, confirmed email and current security stamp on the real database). Minimal 10-minute JWT access-token issuance/validation is implemented for login and change-password; refresh cookies, rotation/reuse detection, logout/revocation and CSRF/Origin checks remain HF-302. Verified 2026-12-28 against real SQL Server `DESKTOP-NBCGOQ1\SQLEXPRESS`: Release build 0 warnings/0 errors; architecture 9/9; full integration suite 38/38 (including `CandidateIdentityTests` 2/2 and `AuthAccountTests` 5/5 covering register/verify/login, role escalation payload ignored, unverified/disabled denial, lockout, per-IP throttle, generic reset and single-use reset, change-password invalidation).
- [x] **HF-302** JWT, refresh and revoke (6h)
  - Done when: 10-minute JWT access token validated for issuer/audience/signature/expiry; opaque refresh token stored hashed with `FamilyId`, rotation and reuse detection that revokes the family; `Secure`, `HttpOnly`, `SameSite` cookie scoped to auth routes; CSRF token/header and Origin checks on refresh/logout; logout revokes the family; deactivated user/session revocation is checked on protected requests; tokens never persisted in localStorage or logged.
  - Done 2026-12-28: `AddRefreshTokens` migration creates `RefreshTokens` with `TokenId`, `UserId` FK, unique `TokenHash` binary(32), `FamilyId`, `CsrfTokenHash` binary(32), expiry/revocation/replacement metadata and indexes; raw opaque refresh/CSRF tokens are random 32-byte Base64Url values and only SHA-256 hashes are stored. Login creates a refresh family and issues the 10-minute HMAC JWT with `sid=FamilyId`; `/auth/refresh` rotates atomically under a serializable transaction with `UPDLOCK`, rotates CSRF too, links `ReplacedByTokenId`, and rejects invalid/expired/revoked tokens. Replaying an already-rotated/revoked token revokes the whole family; disabled users and expired sessions fail refresh and protected requests. `hf_refresh` is `Secure; HttpOnly; SameSite=Strict; Path=/api/v1/auth`; `hf_csrf` is `Secure; SameSite=Strict; Path=/api/v1/auth` and is required as `X-CSRF-Token` with an allowed `Origin` (request origin or configured `PublicBaseUrl`) on refresh/logout, validated against the stored CSRF hash and double-submit pair (`403 CSRF_INVALID` / `CSRF_ORIGIN_INVALID`). `/auth/logout` revokes the family, clears both cookies and returns `204`; password change/reset revoke all user refresh families; JWT validation checks active/email-confirmed account, security stamp and an active refresh family on every protected request. Tokens are not logged and raw refresh/CSRF tokens are never returned in JSON bodies or persisted client-side by the API. Verified 2026-12-28 against real SQL Server `DESKTOP-NBCGOQ1\SQLEXPRESS`: Release build 0 warnings/0 errors; architecture 9/9; full integration suite 44/44 (new `AuthSessionTests` 6/6 covering hash-only storage + cookie attributes, rotation/replay family revocation, logout/session invalidation, Origin/CSRF rejection, disabled/expired sessions, and password change/reset family revocation); `dotnet ef migrations has-pending-model-changes` clean; `AddRefreshTokens` applied to `HireFlow_Dev` and fresh integration databases. Angular in-memory token handling/localStorage check and `/auth/me` remain HF-303; full TC-01–07 matrix remains HF-304. CI run [52321044606](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52321044606) green on commit `b3f3c01`.
- [x] **HF-303** Policies, guards and Angular auth shell (4h)
  - Done when: permission catalog and six-role permission seed exist; policies combine permission with ownership/assignment/department/panel/workflow scope with default deny and no admin bypass for salary/resume; Angular auth service keeps tokens in memory, interceptor adds bearer token, maps Problem Details, performs single-flight refresh with one retry on eligible 401 (never retries a failed write blindly); guards, `/auth/me`-driven menus and public/candidate/internal layouts exist.
  - Done 2026-12-28: Application `AuthorizationCatalog` defines 24 permission codes across admin/master data, requisitions, jobs, applications, interviews, offers, candidate documents, reports and audit plus six-role mappings (`Admin`, `HR Head`, `Recruiter`, `Manager`, `Interviewer`, `Candidate`); `PermissionCatalogTests` covers catalog integrity and role matrix. `AddAuthorizationCatalog` migration seeds six Identity roles (`Candidate` keeps its original ID), `Permissions` (24 rows) and `RolePermissions` (48 rows), verified in `HireFlow_Dev` and fresh integration databases; no pending model changes. `Admin` deliberately lacks `Offer.CompensationRead`, `CandidateDocument.Read` and `Offer.Approve`, and `PermissionCatalogTests`/`AuthorizationTests` prove there is no implicit admin bypass. `ResourceScopeEvaluator` + `ScopedPermissionRequirement` + `IScopedResource` implement pure default-deny permission + ownership/recruiter-assignment/department/panel/workflow scope (unit tests 6/6 in `ResourceScopeEvaluatorTests`); API `PermissionPolicyProvider` resolves `perm:<code>` and `perm-scope:<code>:<kind>` policies against the catalog and returns no policy for unknown codes or workflow-scoped names, while `ScopedResourceAuthorizationHandler` evaluates scopes with the same pure evaluator; default-deny fallback policy protects mapped endpoints unless explicitly `[AllowAnonymous]` (health/live, health/ready, auth endpoints, dev OpenAPI), and unmatched routes remain 404 Problem Details. Login/refresh load role-derived permissions and issue `perm` claims; `GET /api/v1/auth/me` returns `userId`, `displayName`, `roles`, `permissions` and `scope: { candidateOnly }` for the authenticated active account. Integration `AuthorizationTests` 4/4 cover `/auth/me` auth + candidate payload/permission claim match, seeded catalog/role mappings, staff multi-role permissions with no admin salary/resume access, and default-deny/scoped policy evaluation. Angular `AuthService` keeps the access token only in memory (never localStorage/sessionStorage/cookie), attaches CSRF/`withCredentials` for refresh/logout, normalizes Problem Details to `ApiProblem` with `traceId`/field errors, and shares one single-flight refresh promise; `authInterceptor` adds Bearer tokens and retries eligible safe 401s (GET/HEAD/OPTIONS) once after refresh but never retries failed writes or loops; guards (`authGuard`, `guestGuard`, `candidateGuard`, `staffGuard`, `permissionGuard`, `roleGuard`) plus `/auth/me`-permission-filtered `STAFF_MENU`/`CANDIDATE_MENU` drive lazy-loaded public/candidate/staff layouts and routes under `/careers`, `/auth`, `/candidate`, `/staff`. Verified 2026-12-28 locally: Release build 0 warnings/0 errors; architecture 9/9; unit 10/10; full integration suite 48/48 on real SQL Server `DESKTOP-NBCGOQ1\SQLEXPRESS`; frontend Vitest 22/22 across 5 spec files; `npm run build` production bundle succeeds (initial 281.44 kB raw / 75.52 kB estimated transfer). CI run [52327097607](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52327097607) green on commit `292c633`.
- [x] **HF-304** Negative auth tests (3h)
  - Done when: TC-01 (register/verify/sign-in), TC-02 (lockout/throttle, generic reset), TC-03 (refresh replay revokes family, deactivated user denied), TC-04 (candidate cannot escalate to Admin) and TC-07 (cross-origin refresh/logout without CSRF rejected) pass; remaining TC-01-07 coverage is documented.
  - Done 2026-12-28: Added `HireFlow.IntegrationTests/NegativeAuthTests.cs` (5 tests, real SQL Server) explicitly mapped to TC-01–TC-04 and TC-07. TC-01: register → unverified login denied (`401 INVALID_CREDENTIALS`) → verify with the delivered pickup token → login succeeds with only `Candidate` role, no raw token field, `/auth/me` returns `candidateOnly` and candidate permission claims matching JWT, and the database account is email-confirmed with only `Candidate`. TC-02: forgot-password for unknown vs known verified emails returns identical `202` empty body/content type, sends no mail to unknown and one reset mail to known; four wrong passwords yield `401 INVALID_CREDENTIALS`, fifth and correct-while-locked yield `429 ACCOUNT_LOCKED` with active lockout stored; a separate throttled factory returns `429 TOO_MANY_REQUESTS` on the third login (existing `AuthAccountTests` also covers per-IP login and password-reset throttling). TC-03: refresh rotation + replaying the old refresh token returns `401 INVALID_REFRESH_TOKEN`, revokes every row in the family, rejects the newest refresh and existing access token (`401 UNAUTHENTICATED`), and a deactivated user is denied at refresh, `/auth/me` and login. TC-04: registration submitting `role: Admin`, `roles: [Admin, HR Head]` and `isAdmin: true` still creates only `Candidate` in Identity/JWT/`/auth/me`; candidate permission claims cannot satisfy `Users.Manage`/`Roles.Manage` policies; a JWT with a tampered signature and a correctly signed but expired JWT are rejected `401 UNAUTHENTICATED`. TC-07: refresh and logout with evil/missing `Origin` or missing/wrong `X-CSRF-Token` are rejected `403 CSRF_ORIGIN_INVALID`/`CSRF_INVALID` without revoking the session, and the legitimate refresh/logout still succeed. Remaining TC-01–07 coverage documented: TC-01 browser-level Playwright flow belongs to HF-1301 (integration flow passes now); TC-04 unauthorized role-update endpoint arrives with HF-401 (Week 4); TC-05 (requisition/job scope) arrives with HF-501/HF-601/HF-604 (Weeks 5–6); TC-06 (document/application/offer IDOR and notes) arrives with HF-702/HF-801/HF-802/HF-1102 (Weeks 7–11). Existing feature tests (`CandidateIdentityTests`, `AuthAccountTests`, `AuthSessionTests`, `AuthorizationTests`) and frontend auth specs remain part of the matrix. Verified 2026-12-28 locally: Release build 0 warnings/0 errors; architecture 9/9; unit 10/10; full integration suite 53/53 on real SQL Server `DESKTOP-NBCGOQ1\SQLEXPRESS` (including `NegativeAuthTests` 5/5); frontend Vitest 22/22 across 5 files; no schema/migration changes. CI run [52328795885](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52328795885) green on commit `6e53339`.

- [x] **Week 3 gate:** TC-01-07 relevant checks pass.
  - Done 2026-12-28: HF-301–HF-304 complete; TC-01, TC-02, TC-03, TC-04 and TC-07 pass at integration level (`NegativeAuthTests` plus earlier auth/authorization suites, 53/53 integration, 10/10 unit, 9/9 architecture, 22/22 frontend Vitest). TC-05/TC-06 and the role-update endpoint do not have endpoints yet and are tracked with HF-401/HF-501/HF-601/HF-702/HF-801/HF-1102; browser E2E TC-01 is part of HF-1301 per the implementation plan (see deferral log). CI run [52328795885](https://github.com/Shivansh24122000/vibe-coding/actions/runs/52328795885) green on commit `6e53339`.

### Week 4 — HF-04 Admin

- [ ] **HF-401** Staff CRUD (4h)
  - Done when: admin user list/create/update/status/revoke-sessions endpoints with sanitized DTOs (no tokens/hashes); employee profile and multiple roles supported; role/status changes audited and invalidate cached claims; admin users UI works and is permission-aware.
- [ ] **HF-402** Masters (4h)
  - Done when: `/masters/{type}` works for all eight allowlisted types; create/update; referenced records deactivate, never delete; inactive values hidden from non-admin lookups; admin masters UI has search and pagination; TC-10 passes.
- [ ] **HF-403** Permission UI (4h)
  - Done when: `GET /roles`, `GET /permissions` and `PUT /roles/{id}/permissions` are wired to the admin UI; permission changes are audited. If time-constrained, defer this issue as the first permitted cut, keep seeded policies and record the deferral below.
- [ ] **HF-404** Seed and demo (2h)
  - Done when: idempotent development-only seeder gated by `Seed__Enabled` creates roles, permissions, masters and one synthetic demo account per role with runtime-generated passwords (never static passwords in source); data is synthetic and the seed can be rerun safely.

- [ ] **Week 4 gate:** role-scoped screens work; TC-03, TC-04 and TC-10 pass; **v0.1.0 tagged**.

---

## Phase 2 — Requisitions and jobs (Weeks 5–6) → v0.2.0

### Week 5 — HF-05 Requisitions

- [ ] **HF-501** Requisition schema and handlers (5h)
  - Done when: `HiringRequisitions`, `RequisitionSkills`, `RequisitionApprovals` created with checks (vacancy count > 0, ordered experience/salary ranges, valid currency, active masters), unique `RequestNo`, rowversion; scoped list/detail/create/update for M/H/R; ETag/`If-Match` (428/412); history, audit and outbox hook written in the same transaction.
- [ ] **HF-502** Requisition approval transitions (4h)
  - Done when: BR-01 implemented server-side: Draft/Returned → Submitted → Approved/Returned/Rejected, cancel rules, required reasons, actor derived from token, HR Head self-approval denied, approved immutable, terminal states enforced, invalid transition → 409; history endpoint returns transitions/approvals.
- [ ] **HF-503** Manager and HR requisition UI (5h)
  - Done when: manager requisition list/form/detail/history and HR Head approval inbox/review work, with approve/return/reject dialogs (reason required for return/reject) and confirm dialogs; permission-aware menus; responsive and keyboard-accessible.
- [ ] **HF-504** Requisition tests (3h)
  - Done when: TC-11 (invalid salary/count → 400; self-approval denied), TC-12 E2E (submit → return with reason → edit → approve; history/approval timestamp; approved record immutable) and the requisition scope part of TC-05 pass.

- [ ] **Week 5 gate:** approve/return/reject flow works with history and immutable approved record.

### Week 6 — HF-06 Jobs

- [ ] **HF-601** Job allocations and publish (5h)
  - Done when: `JobOpenings`, `JobSkills`, `JobRecruiters` created; BR-02 transitions Publish/Hold/Resume/Close/Cancel implemented with conditions (approved requisition, allocation, future deadline on publish/resume, assigned recruiter); allocation under requisition row lock never exceeds approved capacity; cancellation blocked with live applications/offers/hires; post-publish description changes audited; job requirement snapshot frozen for existing applications.
- [ ] **HF-602** Career portal search (4h)
  - Done when: anonymous `/public/jobs` and `/public/jobs/{slug}` exclude non-accepting/expired jobs regardless of worker state; search by title/location/skills, filters, pagination max 100 with deterministic secondary ID sort, server-side sort whitelist; only public-safe fields; held/cancelled/dead jobs concealed (404).
- [ ] **HF-603** Job and careers screens (4h)
  - Done when: recruiter job list/form/detail with lifecycle actions and reason dialogs; public careers home, jobs list and job detail with filters, loading/empty/error states and auth-gated apply call-to-action; usable at 360px and desktop.
- [ ] **HF-604** Job tests (3h)
  - Done when: TC-13 (unapproved job/excess allocation/invalid publish → conflict; public excludes invalid jobs), TC-14 E2E (search title/location, page through 25 results deterministically, hold job removes it from public list) and the sort/filter injection part of TC-08 pass.

- [ ] **Week 6 gate:** public active jobs only; TC-13 and TC-14 pass; **v0.2.0 tagged**.

---

## Phase 3 — Candidates and applications (Weeks 7–8) → v0.3.0

### Week 7 — HF-07 Candidates

- [ ] **HF-701** Candidate profiles (5h)
  - Done when: `CandidateProfiles`, `CandidateEducation`, `CandidateExperience`, `CandidateSkills` created; `GET/PUT /candidates/me` manage contact, education, experience, skills, experience months, notice days; candidate-only ownership scope; ETag; candidate profile UI works.
- [ ] **HF-702** Private file storage and scan (6h)
  - Done when: storage abstraction with `LocalPrivate` outside web root; multipart upload accepts PDF only up to 5 MB, verifies signature/content type, uses random object keys, SHA-256 hash and sequential version per candidate; `Quarantined → Ready/Rejected` scan pipeline fails closed when scanning is unavailable (test/dev double allowed outside Production); orphan cleanup on failure; ready version immutable; `GET /documents/{id}/download` allows only owner or assigned-application context for Ready files with attachment disposition.
- [ ] **HF-703** Candidate profile UI (4h)
  - Done when: candidate profile editor covers contact, education, experience and skills; document upload shows scan status and handles 413/415 errors; forms are labeled, keyboard-operable and usable at 360px.
- [ ] **HF-704** Candidate tests (3h)
  - Done when: TC-06 document IDOR (C2 cannot download C1's document or read metadata) and TC-09 (oversized → 413, disguised executable → 415, path-style filename safe, unscanned/quarantined PDF not downloadable) pass; storage/scanner test doubles cover failure paths.

- [ ] **Week 7 gate:** versioned ready resume works with secure upload and authorized download.

### Week 8 — HF-08 Applications

- [ ] **HF-801** Apply and snapshot (4h)
  - Done when: `JobApplications`, `ApplicationStatusHistory`, `ApplicationNotes` created with `UQ(JobId, CandidateId)`, composite candidate/document FK, JSON checks on snapshots; apply validates verified candidate, accepting job before deadline, ready owned resume; profile + job requirements snapshots and immutable resume ID stored; single transaction writes application, history, audit and outbox; unique violation maps to 409 `APPLICATION_DUPLICATE`.
- [ ] **HF-802** Screening, history and notes (5h)
  - Done when: BR-03 screen/shortlist/reject-with-reason and confidential recruiter notes work; candidate withdraw works atomically (releases open offers when present, cancels scheduled interviews; blocked after acceptance); public-safe candidate status mapping hides notes/evaluations; scoped internal history; ETag/`If-Match` on actions.
- [ ] **HF-803** Pipeline UI (5h)
  - Done when: recruiter application list with filters/pipeline view, detail with resume download, notes and actions; candidate applications list/detail with public-safe status and withdraw confirmation; permission-aware navigation; empty/loading/error states.
- [ ] **HF-804** Application concurrency tests (3h)
  - Done when: TC-15 (concurrent duplicate apply: one 201, one 409, one record/history), TC-16 (deadline/unpublished/unverified rejected with no data), TC-17 (v1 snapshot/resume preserved after v2/profile edit), TC-18 E2E (applied → screen → shortlist; reject terminal with reason), TC-19 withdrawal checks available before offers, and transaction rollback/audit checks pass.

- [ ] **Week 8 gate:** TC-15–19 pass; **v0.3.0 tagged**.

---

## Phase 4 — Interviews, evaluations and offers (Weeks 9–11) → v0.4.0

### Week 9 — HF-09 Interviews

- [ ] **HF-901** Rounds and rubric (4h)
  - Done when: `JobInterviewRounds` and `EvaluationCriteria` created; round number unique per job; criteria weights positive and total 100 per rubric version; endpoints for ordered rounds/rubric; edits allowed only before interviewing starts; reads are scoped.
- [ ] **HF-902** Schedule conflict locks (6h)
  - Done when: `Interviews` and `InterviewPanel` created; BR-04 statuses Scheduled/Confirmed/Completed/Cancelled/NoShow; scheduling allowed only for Shortlisted/Interviewing with start < end and in the future; half-open overlap checks for candidate and panel run in a transaction locking resource rows in consistent ID order; 409 `INTERVIEW_OVERLAP` leaks no candidate details; reschedule clears confirmation, audits old time and emits event; confirm candidate-only; complete/no-show rules; next required round gated on preceding completion and feedback.
- [ ] **HF-903** Calendar and interview UI (5h)
  - Done when: scoped `GET /interviews` and range-based `GET /interviews/calendar`; recruiter schedule/reschedule/cancel screens, interviewer assigned list/detail, candidate confirm action; accessible and responsive.
- [ ] **HF-904** Interview tests (3h)
  - Done when: TC-20 (concurrent overlapping panel/candidate schedules: one succeeds, adjacent slot allowed), TC-21 E2E (schedule → confirm → reschedule → cancel; confirmation reset, old time in history, notifications queued) and the interview-cancellation part of TC-19 pass.

- [ ] **Week 9 gate:** TC-20 and TC-21 pass.

### Week 10 — HF-10 Evaluations and selection

- [ ] **HF-1001** Feedback handler (5h)
  - Done when: `InterviewEvaluations`, `EvaluationRatings` and `EvaluationRevisions` created; one evaluation per assigned panel member; draft save and submit with complete required criterion scores 1–5; weighted rating = `sum(score × weight) / 100`; submitted feedback immutable; HR Head reopen with reason only before final selection preserves a restricted snapshot; non-panel submissions denied.
- [ ] **HF-1002** Evaluation UI (4h)
  - Done when: assigned panel member sees own interview/evaluation editor with rubric validation, draft save and submit; evaluation history view; HR reopen dialog; H/M/R see authorized evaluations while interviewers see only their own.
- [ ] **HF-1003** Manager selection (4h)
  - Done when: `POST /applications/{id}/select` is department-manager scoped and succeeds only when every required round is Completed and all assigned panel feedback is Submitted; reason recorded; otherwise 409; selection updates application status and writes history, audit and outbox atomically.
- [ ] **HF-1004** Evaluation tests (3h)
  - Done when: TC-22 (non-panel denied, missing required score 400, score 6 rejected), TC-23 (50%×4 + 50%×2 = 3.0; edit blocked after submit; authorized reopen works), TC-24 (selection before required rounds/feedback → 409, then succeeds) pass.

- [ ] **Week 10 gate:** TC-22–24 pass.

### Week 11 — HF-11 Offers

- [ ] **HF-1101** Offer draft and approval (5h)
  - Done when: `JobOffers` and `OfferApprovals` created; offer allowed only for Selected applications; one nonterminal revision per application; new revision allowed after rejected/declined/expired/rescinded while still Selected; compensation within approved range, valid currency, future expiry, joining date and reporting manager validated; Draft/Returned → PendingApproval → Approved/Returned/Rejected transitions enforce ETag, reason rules and approver ≠ author; approved/released terms immutable; recruiter offer list/editor, HR approval and candidate released-offer views exist.
- [ ] **HF-1102** Capacity and acceptance (6h)
  - Done when: release/accept/decline/expire/rescind/join/no-show implemented; capacity checks lock the job row, reserved = Released/Accepted, filled = Joined, available = allocated − reserved − filled never negative; one live released offer per application enforced in the database; release blocked for cancelled jobs; accept is owning-candidate-only, strict `now < expiry`, current ETag, once only, recruiter cannot accept on candidate's behalf; decline/expire/rescind release reservation and return application to Selected unless Withdrawn; no-show releases reservation and marks NotJoined; expiry handled automatically (clock check/worker).
- [ ] **HF-1103** Offer PDF and joining UI (5h)
  - Done when: offer letter PDF generated server-side from approved immutable terms; `GET /offers/{id}/document` returns it only to authorized users (candidate only own released revision); recruiter release/record joining/no-show screens, HR approval and candidate accept/decline exist; joining records actual joining date, marks Joined and converts reservation to filled.
- [ ] **HF-1104** Offer tests (4h)
  - Done when: TC-25 E2E (create → return → edit → approve → release; only approved terms released; PDF authorization), TC-26 (salary outside range, expired accept, self-approval rejected with no invalid state), TC-27 (two concurrent releases for the final vacancy: exactly one reserved, other 409), TC-28 (accept → join fills one; decline/expire/no-show fixtures free reservation) pass; accept-then-withdraw is blocked; P0 happy path reaches Joined with reserved = 0, filled = 1, available = 0.

- [ ] **Week 11 gate:** end-to-end core and TC-25–28 pass; **v0.4.0 tagged**.

---

## Phase 5 — Notifications, reporting and dashboards (Week 12) → v0.5.0

### Week 12 — HF-12 Notifications and Reports

- [ ] **HF-1201** Outbox and worker (5h)
  - Done when: hosted-service worker (or Hangfire if chosen — never both) claims outbox messages with a lease, processes idempotently, retries with bounded exponential backoff and tracks attempts/next attempt/lease/status; failed events are visible with an operator retry path; all transitions since Week 5 drain; expired jobs and released offers are processed idempotently; interview reminders are keyed by slot version + offset and suppress duplicates.
- [ ] **HF-1202** Email and inbox (4h)
  - Done when: `Notifications` unique `(RecipientUserId, EventKey)` and `EmailLogs` unique `(EventId, RecipientUserId, AttemptNo)`; MailKit SMTP adapter, templates and test double/local sandbox; invite/interview/offer/reminder emails carry no salary, resume, internal notes or secrets; own inbox list with unread filter, idempotent mark-read, Angular inbox; SignalR only if optional and time allows.
- [ ] **HF-1203** ADO.NET reports and CSV (5h)
  - Done when: parameterized read queries/stored procedures produce scoped reports with UTC half-open ranges and documented cohorts: funnel (ever-reached stages), department hiring, time to hire (applied → acceptance), time to fill (approved requisition → actual joining), offer acceptance (concluded; pending separate), vacancies (allocated/reserved/filled/available), interview workload; zero-division handled; allowlisted CSV export neutralizes spreadsheet formula injection.
- [ ] **HF-1204** Dashboard (4h)
  - Done when: role-specific `/dashboard/summary` and Angular dashboard/report pages with metric definitions, filters and CSV download work with empty/error states; TC-29 (outbox processed twice and temporary SMTP failure → one inbox notification, retry tracked, no lost event), TC-31 (cohort metrics, scoped CSV, no divide-by-zero) and TC-40 (cross-inbox denial, reminder rerun suppressed) pass.

- [ ] **Week 12 gate:** TC-29, TC-31 and TC-40 pass; **v0.5.0 tagged**.

---

## Phase 6 — Hardening and release (Weeks 13–14) → v1.0.0

### Week 13 — HF-13 Hardening

- [ ] **HF-1301** End-to-end tests (5h)
  - Done when: Playwright runs the full happy path from TestCases §2 with isolated fixtures, synthetic users, fake clock and synthetic PDF (through Joined; asserts reserved = 0, filled = 1, available = 0, audit history, public-safe status, notification, report and permissions) plus role-specific navigation specs; TC-38 passes from a clean install using the README.
- [ ] **HF-1302** Security checks (5h)
  - Done when: TC-05, TC-06, TC-07, TC-08, TC-09, TC-30, TC-32 and the Token replay/CSRF/IDOR/upload/audit-immutability tests pass; Security §7 checklist reviewed; secret and dependency scans run in CI; no unresolved blocker or critical security issue.
- [ ] **HF-1303** Load and accessibility (4h)
  - Done when: TC-34 load baseline on the documented reference environment (10k applications, 100 jobs, 20 concurrent clients) records p95/throughput/errors against NFR-01 with index tuning evidence; TC-35 accessibility review covers 360px viewport, keyboard forms, focus and error states with no critical horizontal overflow; TC-39 readiness/liveness verified.
- [ ] **HF-1304** Defects (4h)
  - Done when: defects are logged with the template/severity; no unresolved blocker/critical issue; major deferrals documented in the deferral log; P1 items resolved or explicitly deferred.

- [ ] **Week 13 gate:** critical unit/integration/E2E/security tests pass; load and accessibility evidence recorded.

### Week 14 — HF-14 Release

- [ ] **HF-1401** Release packaging and CI (5h) — *no containers; Docker is not used (owner decision 2026-12-27, ADR-0002)*
  - Done when: native local/demo layout documented and scripted (Angular production build served same-origin with `/api` forwarded to the API, API publish output run as a native process with `/health/live` and `/health/ready`, SQL Server and private storage outside the web root, separate migration step, no sample passwords); GitHub Actions CI runs backend/frontend build, lint, unit, integration against a real SQL Server (service container or runner-installed SQL Server) with migrations, E2E, dependency/secret scans, and publishes versioned native release artifacts on tags with pinned actions.
- [ ] **HF-1402** Deployment and restore (5h)
  - Done when: CI artifact deployed to staging/demo with dedicated migration principal and validated secrets; smoke tests pass (login, jobs, applications, health, permissions); backup → restore to an isolated database rehearsed with measured RTO/RPO (TC-36); retention/deletion rehearsal (TC-37) completed; rollback/runbook verified.
- [ ] **HF-1403** Docs and screenshots (4h)
  - Done when: README accurately lists installed versions, implemented features and status; live demo link, synthetic screenshots under `docs/screenshots/` and local-only generated demo account instructions added; CI badges added only after successful runs; Traceability review record updated with evidence; release notes and license finalized; no secrets or real PII committed.
- [ ] **HF-1404** Release demo (2h)
  - Done when: every release gate below is checked; `v1.0.0` tagged; demo walkthrough recorded; deferred P1/future items documented.

- [ ] **Week 14 gate:** all release gates pass; **v1.0.0 tagged**.

---

## Release gates (v1.0.0)

- [ ] Functional acceptance for FR-01–FR-15 complete; [Traceability](docs/Traceability.md) updated with evidence and review record.
- [ ] CI build, lint, unit and integration tests pass; Playwright end-to-end workflow passes.
- [ ] Security checklist reviewed; no unresolved blocker or critical security issue.
- [ ] Migration and rollback rehearsed; restore tested to an isolated database; retention rehearsal completed.
- [ ] README accurately describes installed versions, feature status, demo access and known deferrals; license set.

## Pre-approved cut list (only if time-constrained, in order)

Cut in this order and log each one below. Never cut object authorization, transaction constraints, history, core tests, secure uploads or reproducible local setup.

1. Configurable permission editor (HF-403) — keep seeded policies.
2. Rich calendar (HF-903) — simplify to a scoped list/range view.
3. PDF styling (HF-1103) — plain but correct/authorized PDF.
4. SignalR live updates — use periodic inbox refresh.
5. Advanced exports (HF-1203) — keep essential reports/CSV only.
6. Azure deployment (HF-1402) — native local/demo run remains acceptable (Docker is not used).

## Deferral and decision log

Populate as work progresses; do not delete history.

| Date | Issue / ID | Decision or deferral | Reason | Decided by | Follow-up / release note |
|---|---|---|---|---|---|
| 2026-12-27 | HF-101 / HF-104 | Implementation baseline recorded in [ADR-0002](docs/ADR/0002-Implementation-Baseline.md): .NET 10.0.405 + Angular 22.3.2, PDFsharp/MigraDoc (MIT), ClamAV fail-closed scanner adapter + dev/test double, MailKit SMTP, hosted outbox worker (no Hangfire unless needed; never both), local/Docker demo minimum deployment, provisional illustrative retention (365/90/90/730 days). | Week 1 baseline decisions | Agent (technical; owner may revise) | Verify PDF package/TFM at HF-1103; implement retention in HF-1402/TC-37; log revisions below. |
| 2026-12-27 | HF-101 | License pending project-owner approval; proposal is MIT; no `LICENSE` file yet and README placeholder remains in force. | Legal choice belongs to owner | Project owner (pending) | Decide before public distribution; add LICENSE and update README. |
| 2026-12-27 | HF-103 | GitHub remote host/visibility, push, protected `main`, project board columns and backlog issues from SprintBacklog are pending owner action. Local git init, templates and `.env.example` are done. | No remote configured | Project owner (pending) | Complete HF-103 and Week 1 gate when remote is available. |
| 2026-12-27 | HF-102 | ER/state review clarifications: (a) `EvaluationCriteria.JobRoundId` maps to `JobInterviewRounds.RoundId`; (b) apply is allowed only while `now < deadlineUtc` (on-deadline rejected per TC-16); (c) expiry is enforced in request-time queries immediately and swept idempotently by the Week 12 worker; (d) audit viewer UI is covered under FR-14/FR-15 admin scope. No blocking contradictions found. | Pre-schema review | Agent | Apply in migrations/handlers/tests (e.g. TC-16, HF-1201). |
| 2026-12-27 | HF-403 | Permission editor kept as planned; first permitted cut if schedule slips; revisit at end of Week 3. | Pre-approved cut list | Agent | Confirm keep/cut before Week 4. |
| 2026-12-27 | HF-101 / HF-1401 | Owner decisions received: **no license selected at this time** (no `LICENSE` file; all rights reserved by default); **Docker is not used** — release runs natively/locally against local SQL Server; HF-1401 re-scoped from containers to native release packaging and CI. | Project-owner direction | Project owner | Release gate wording "license set" → documented as owner-deferred until public distribution; see ADR-0002. |
| 2026-12-27 | HF-103 | `docs/` removed from pushed Git history per owner direction and kept local-only (excluded via `.git/info/exclude`); root `README.md`, `AGENTS.md` and `TODO.md` remain tracked. Do not stage or push `docs/`. | Owner direction ("don't push docs") | Project owner | Local specs remain authoritative for contributors with local access; keep doc-out-of-remote rule when pushing. |
| 2026-12-27 | HF-202 / HF-204 | Local dev/integration SQL Server instance is `DESKTOP-NBCGOQ1\SQLEXPRESS` with Windows integrated auth; CI uses `HIREFLOW_TEST_SQL_SERVER=localhost` with SQL auth against SQL Server 2022 service container. Connection strings and secrets come only from environment variables/user-secrets; no connection strings committed. | Owner-selected local instance; Docker not used locally | Project owner / Agent | CI uses `SQL_SA_PASSWORD` secret when configured, otherwise a per-run generated throwaway password; local commands accept `ConnectionStrings__HireFlow` env var. |
| 2026-12-28 | HF-301 | Minimal 10-minute JWT access-token login and protected-request status/security-stamp validation are included in HF-301 so change-password and disabled-account denial are testable; refresh-token cookie, rotation/reuse detection, logout/revocation and CSRF/Origin checks remain scoped to HF-302. | HF-301 done-when requires lockout, change-password and disabled-account denial before HF-302. | Agent | Extend/align token issuance in HF-302 without exposing refresh tokens in localStorage/logs. |
| 2026-12-28 | HF-301 | Per-IP auth rate limits are optional validated config (`Auth:RateLimit:*`) with defaults 30/min (auth) and 5/min (password-reset); integration tests raise them in the shared fixture and use a dedicated low-limit factory for the 429 test. | Deterministic throttling tests without flaky cross-test shared-IP buckets; production defaults stay conservative. | Agent | Document optional env keys in `.env.example`; revisit distributed throttle store when multi-instance deployment is considered. |
| 2026-12-28 | HF-302 | Refresh tokens also store a SHA-256 `CsrfTokenHash` and `CreatedAtUtc`; CSRF uses a readable `hf_csrf` cookie + `X-CSRF-Token` header bound to the refresh-token row, plus an Origin allowlist (request origin or `PublicBaseUrl`). Access JWTs carry `sid` (refresh `FamilyId`) and protected requests check an active refresh family, active/confirmed user and current security stamp. | Session-bound CSRF defense consistent with the Security §3 threat model; immediate logout/session revocation without stateless token exposure. | Agent | `docs/DatabaseDesign.md` RefreshTokens row updated locally; HF-303 must keep access/CSRF tokens in memory (CSRF read from cookie if needed) and never localStorage/logs. |
| 2026-12-28 | HF-303 | Permission catalog is code-defined in Application (`PermissionCatalog`/`PermissionCodes`/`AppRoles`) and seeded by EF migration into `Permissions`/`RolePermissions`; Admin is intentionally not granted `Offer.CompensationRead`, `CandidateDocument.Read`, `Offer.Approve` or approval permissions. Scope is enforced additively by `ResourceScopeEvaluator` (no role-name shortcuts); `perm-scope:` policies cover Ownership/RecruiterAssignment/Department/PanelAssignment, while Workflow scope is authorized imperatively with explicit allowed states (policy names for workflow fail closed). Concrete resource loaders and department resolution from employee profiles arrive with the owning feature slices; `/auth/me` currently returns `scope: { candidateOnly }`. | Matches FRD/Security §4 default-deny and no-admin-bypass rules without fabricating resource tables before their slices. | Agent | Later slices must load resources server-side into `IScopedResource`, call the scoped policy/evaluator, and never accept scope inputs from request bodies; `/auth/me` scope expands with employee profile data in Week 4. |
| 2026-12-28 | HF-403 | End-of-Week-3 review: the permission editor remains in HF-403 scope (Week 4) now that Week 3 closed on schedule; it stays the first pre-approved cut if Week 4 slips. | Week 3 gate passed with 11/56 issues done; no need to cut yet. | Agent | Revisit during Week 4 only if schedule slips; never cut authorization enforcement. |
| 2026-12-28 | HF-303 | Default-deny fallback policy requires authenticated mapped endpoints unless explicitly `[AllowAnonymous]`; unmatched routes short-circuit to 404 so status code pages still emit Problem Details. Angular app uses no Angular Material yet (planned with UI slices), keeps the access token only in memory, reads the readable `hf_csrf` cookie for the refresh/logout header, and retries only safe methods (GET/HEAD/OPTIONS) once after single-flight refresh; failed writes never retry automatically. | Security §3/§4 and the pre-existing Material plan; avoids unexpected retries of non-idempotent writes and prevents fallback authorization from breaking 404 Problem Details. | Agent | Add Angular Material with the first real UI slice; keep new POST/PUT/PATCH/DELETE calls out of automatic retry paths; revisit session bootstrap UX with Playwright in HF-304. |
| 2026-12-28 | HF-304 | TC-01–TC-04 and TC-07 are verified at integration level now. Browser E2E TC-01 is deferred to the Playwright suite (HF-1301, Week 13); the TC-04 unauthorized role-update endpoint is deferred to HF-401 (Week 4); TC-05 requisition/job scope waits for HF-501/HF-601/HF-604 (Weeks 5–6); TC-06 document/application/offer IDOR and notes wait for HF-702/HF-801/HF-802/HF-1102 (Weeks 7–11). | No admin role-update, requisition/job, candidate document/application/offer endpoints exist yet, and Playwright scaffolding is scheduled for Week 13; the plan states remaining TC-01–07 checks are covered as their endpoints land. | Agent | Each owning issue must add its TC coverage (TC-04 role-update, TC-05, TC-06); HF-1301 must add the TC-01 register/verify/sign-in browser flow. |
