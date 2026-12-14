# dotnet-backend-starter

A production-ready, multi-tenant SaaS backend built with **.NET 10**, **Clean Architecture**, **CQRS**, **PostgreSQL**, and **JWT authentication**. Fork it, rename the namespaces, and ship vertical slices on top of a fully-wired foundation — without ever writing auth, tenancy, RBAC, logging, rate limiting, or auditing from scratch again.

---

## Using this starter in your project

This repo is the reference template every project copies its backend from. The checklist below is everything an inheriting app does on day one — each step is written against the code as it actually ships.

### One repository or two

`dotnet-backend-starter` and `react-admin-starter` stay separate and are the **source of truth**. Choose the layout for each new project, and inherit from the `stage` branch.

This section takes precedence over steps 1 and 9 of the day-one checklist: keep the starter's history, and take updates from `stage`.

| Choose | When |
|---|---|
| One repository | Same team, changes usually touch both sides, released together |
| Two repositories | Separate teams, access or release schedules, or one side is reused alone |

#### One repository (`backend/` + `frontend/`)

Create it with `git subtree`:

```bash
git init -b main my-project
cd my-project
git commit --allow-empty -m "chore: initial commit"
git subtree add --prefix=backend https://github.com/yasserbraidy/dotnet-backend-starter.git stage --squash
git subtree add --prefix=frontend https://github.com/yasserbraidy/react-admin-starter.git stage --squash
git remote add origin <your-repo-url>
git push -u origin main
git switch -c stage
git push -u origin stage
git switch -c development
git push -u origin development
```

Then adjust the new project:

- Move the workflows to the root `.github/workflows/`, give them unique names, and add `paths:` filters and working directories. GitHub ignores workflows in subfolders.
- Update deployment paths (Docker context, copied files, `strip_components`).
- `run-starter.bat` expects two sibling folders with the starter names. Point it at `backend/` and `frontend/`.
- Add a short root `CLAUDE.md` that points to `backend/CLAUDE.md` and `frontend/CLAUDE.md`. Keep each folder's `.gitignore` and `.claude/`.
- The two apps still run and deploy separately. Serving React from the .NET app (`wwwroot`) is **not built into the starters yet**.

Take starter updates (clean working tree; pull only the side that changed):

```bash
git switch development
git switch -c chore/starter-update
git subtree pull --prefix=backend https://github.com/yasserbraidy/dotnet-backend-starter.git stage --squash
git subtree pull --prefix=frontend https://github.com/yasserbraidy/react-admin-starter.git stage --squash
```

Merge that pull request with a **merge commit**. Squash or rebase merging can break later subtree pulls.

#### Two repositories

Clone each starter and keep it as the `upstream` remote. Do not use "Use this template", a ZIP download or a fresh `git init`: they drop the shared history. For this repository (repeat in the other starter):

```bash
git clone https://github.com/yasserbraidy/dotnet-backend-starter.git my-project-backend
cd my-project-backend
git remote rename origin upstream
git remote set-url --push upstream DISABLED
git remote add origin <your-repo-url>
git switch --no-track -C main upstream/stage
git push -u origin main
git switch -c stage
git push -u origin stage
git switch -c development
git push -u origin development
```

Take starter updates:

```bash
git switch development
git switch -c chore/starter-update
git fetch upstream
git merge upstream/stage
```

#### After every update

- Resolve conflicts, keeping the project's own behaviour, then build and test.
- If both sides added EF Core migrations, check the model snapshot, run `dotnet ef migrations has-pending-model-changes --project Core.Infrastructure --startup-project Core.Api`, and apply all migrations to a fresh database.
- Renaming the `Core.*` projects and namespaces makes every later update and patch harder to apply. Decide that on day one.

#### Sending a fix back to the starter

Put each shared fix in its **own commit**, titled `fix(starter): ...`, with no project-specific code. In the starter, create a branch from `development`, then:

- **From a one-repository project**, export the commit in the project and apply it in the starter:

  ```bash
  # in the project root
  git format-patch -1 <sha> --relative=backend -o ../starter-patches
  # in the starter
  git am -3 <path-to-the-patch-file>
  ```

- **From a two-repository project**, in the starter:

  ```bash
  git fetch <project-repo-url> development
  git cherry-pick <sha>
  ```

Open a pull request into `development`. Projects receive the fix after it reaches `stage`. Do not use `git subtree push`, and never merge a project branch into a starter: both can carry project code with them.

### Day-one checklist

1. **Copy the repo and repoint it at your own remote.**

   ```bash
   git clone https://github.com/yasserbraidy/dotnet-backend-starter.git my-project-backend
   cd my-project-backend
   git remote remove origin                # or: rm -rf .git && git init
   git remote add origin <your-repo-url>
   ```

2. **Rename (optional but recommended).** Global find-and-replace `Core` → `YourProject` (namespace prefix and assembly names), rename the five project folders and their `.csproj` files (`Core.Api` → `YourProject.Api`, `Core.Application`, `Core.Domain`, `Core.Infrastructure`, `Core.Test`), update `BackendStarter.slnx` to the new paths, and rename the solution file itself if you like. Nothing outside the names depends on `Core`, so the rename is mechanical — `dotnet build` is the check that it worked.

3. **Point it at your own database.** `ConnectionStrings:CoreDb` decides where the API connects (`Database=starter-db` in `appsettings.json` is only the shipped default). If you keep `run-starter.bat`, edit the `DB_*`/port variables at the top so your app gets its own container, database name, and ports — never share the starter's `starter-postgres-demo`/`starter-db`. Set `Jwt:Issuer` and `Jwt:Audience` (both default to `Core.Api`) to your app's name.

4. **Set the required configuration for every non-Development environment.** The app *refuses to start* on an unsafe JWT setup, and it skips admin seeding without seed credentials:

   | Variable | Why it is required |
   |---|---|
   | `Jwt__Key` | HMAC-SHA256 signing key — **≥ 32 UTF-8 bytes** (`openssl rand -base64 48`). `JwtOptionsValidator` via `ValidateOnStart` rejects a missing or short key in every environment, the committed dev key (`appsettings.Development.json`) outside Development, and the old shipped placeholder key everywhere |
   | `Jwt__Issuer` / `Jwt__Audience` | Must be non-empty — same startup validator |
   | `Seed__AdminEmail` / `Seed__AdminPassword` | First platform admin, seeded at startup only while no platform admin exists. Outside Development there is no fallback — without these, seeding is skipped (a warning is logged) and no one can log in |
   | `ConnectionStrings__CoreDb` | Your PostgreSQL database |
   | `Cors__AllowedOrigins__0…n` | Your frontend's exact origins — the refresh cookie is credentials-mode, so `*` is not an option |
   | `App__FrontendBaseUrl` | Base URL for links sent in emails (invite links today) |
   | `ForwardedHeaders__Enabled=true` | Only when the API is reachable solely through a reverse proxy — the per-IP rate limiters need it to see the real client IP |

5. **Run it locally.** Easiest on Windows: `run-starter.bat` — it starts the starter's own Postgres container (`starter-postgres-demo` on port **5440**, deliberately not 5432 so it can't collide with another project's database), applies migrations, starts the API on `https://localhost:7025`, and starts the sibling `react-admin-starter` frontend on `5173`. Anything already running is reused. Manually: create your database, run `dotnet ef database update --project Core.Infrastructure --startup-project Core.Api` (always both flags), then `dotnet run --project Core.Api` (Development binds `https://localhost:7025` and `http://localhost:5120`). Or `docker compose up --build` for the containerized stack on `http://localhost:5000`.
   **Pulling code does not apply migrations** — rerun `dotnet ef database update` after every pull (`dotnet ef migrations list`, same two flags, shows `(Pending)` rows).

6. **Sign in and rotate the seeded admin.** Development seeds `admin@example.com` / `Admin@1234`; other environments seed whatever `Seed__*` you set. The seeded admin is flagged `MustChangeCredentials`, so the first login unlocks only three calls — `POST /api/v1/account/credentials/initial`, `POST /api/v1/auth/refresh`, `POST /api/v1/auth/logout`; everything else answers **403 `Auth.CredentialsChangeRequired`**. You must change **both** the email and the password in that one call — resubmitting either unchanged is a 422 (`Auth.EmailUnchanged` / `Auth.PasswordUnchanged`). The ordinary change-password/change-email endpoints cannot clear the flag.

7. **Turn on what you need — several features are deliberately off or stubbed.** Provider credentials never live in `appsettings.json`: they go into `AppIntegration` rows via `PUT /api/v1/integrations/{id}` (the Integrations page in the reference frontend, platform-admin only), with secret-typed fields encrypted at rest.

   | Feature | Ships as | How to enable |
   |---|---|---|
   | Email verification gate | Off — `AppSettings.RequireEmailVerification` seeded `false` (the token engine and `/auth/verify-email` + `/account/email/resend-verification` endpoints exist and work) | Platform admin `PUT /api/v1/settings` — once a real email sender is configured and the verify screens exist |
   | Email sender | `Email:Provider="Logging"` — writes to the log | `Email:Provider="Resend"` + fill the `resend-email` row (`apiKey` secret, `defaultFrom`, `defaultFromDisplayName`); verify with `POST /api/v1/integrations/{id}/send-test-email` (add `"useCodeTemplate": true` to also prove the published `Email:CodeTemplateAlias` template, which needs `Email:SupportEmail` and `App:FrontendBaseUrl` set) |
   | SMS sender | `Sms:Provider="Logging"` | `Sms:Provider="Twilio"` + the `twilio` row (`accountSid`, `authToken` secret, `fromPhoneNumber`) |
   | WhatsApp sender | `WhatsApp:Provider="Logging"` | `WhatsApp:Provider="Twilio"` — shares the `twilio` row |
   | Push sender | `Push:Provider="Logging"` | `Push:Provider="Firebase"` + the `firebase-push` row (`projectId`, `serviceAccountJson` secret) |
   | File storage | `FileStorage:Provider="Local"` — disk | `FileStorage:Provider="Cloudflare"` + the `cloudflare-storage` row (`accountId`, `bucketName`, `accessKeyId`, `secretAccessKey` secret, `publicBaseUrl`) |
   | MFA | `AppSettings.MfaFeatureEnabled` seeded `true` | TOTP works with no provider. Email/SMS/WhatsApp/Push channels complete setup but only *deliver* once the matching sender above is real |
   | Local avatar serving | Uploads land on disk but are not served back yet | Plan.md Phase 1 adds the static-file endpoint; Cloudflare R2 works once its row is filled (Phase 4 rolls it out for real) |

   **A delivery service is *active* only when a real provider is configured and its settings are valid.** Email, SMS, WhatsApp and Push are each active when the resolved sender really delivers (`Resend`/`Twilio`/`Firebase`, not the `Logging` stubs) **and** its integration row is enabled with the required settings present (Resend: `apiKey` + `defaultFrom`; Twilio: `authToken` + `accountSid` + `fromPhoneNumber`; Firebase: `serviceAccountJson` + `projectId`). The check only reads those rows — it never calls the provider. With the default config (all `Logging`) **no service is active, and only TOTP MFA is on**: every feature that needs an inactive service is refused with **403 `Feature.Disabled`**, while registration, login (an MFA channel whose service is inactive is skipped, so nobody is locked out), TOTP, in-app notifications and everything else keep working. Configuring a provider with valid settings turns its features back on with no code change. `GET /api/v1/me/policy` tells the frontend what is on right now; the API gate is the truth.

8. **Porting into an existing project's database?** Most migrations are additive, but two *data* migrations overwrite existing rows — check them before applying:

   - `SeedRequireEmailVerificationOff` unconditionally sets `RequireEmailVerification = false` on the `AppSettings` singleton (`…00a0`). If you had already turned the gate on, it gets switched back off — re-enable via `PUT /api/v1/settings` after migrating.
   - `AddMustChangeCredentials` adds the column (default `false`) and then flags **only** the starter's runtime-seeded admin row `00000000-0000-0000-0000-000000000100` via raw SQL. If your database was created by an earlier copy of this starter and your real admin *is* that row, it will be forced through credential rotation again — either let them rotate, give the row a different Id/your own admin first, or clear the flag after migrating (`UPDATE "Users" SET "MustChangeCredentials" = false WHERE "Id" = '00000000-0000-0000-0000-000000000100'`). An admin with any other Id is untouched. The startup `DatabaseSeeder` never creates a second platform admin — it no-ops once one exists — and any admin it does seed is flagged by design.

   The `HasData` seeds (Admin/User roles, the 16 permissions, "Default Organization" workspace, the `seed@system.local` row, the `AppSettings` singleton, the four `AppIntegration` rows) are idempotent upserts by stable GUID — safe to apply, just know those rows will appear in your DB.

9. **Take later starter updates from tags.** Per `Plan.md`, each roadmap phase ships as **its own tagged release** of the starter — one phase per release, each with release notes. To pull an update: `git remote add starter https://github.com/yasserbraidy/dotnet-backend-starter.git`, `git fetch starter --tags`, read the release notes for the tag you want, merge or cherry-pick that tag's diff, and apply the new migrations. Namespace renames are the usual conflict surface — resolve toward your own names. After every update, rerun the repo's `docs-sync` and `api-collection-sync` skills (`.claude/skills/`) so your docs and API collections stay truthful.

### What works today

- JWT access tokens (15 min default) + rotating HttpOnly refresh-cookie sessions — hashed at rest, reuse-detection breach cascade, per-device session list/revocation, per-session workspace switching
- Forced initial-credentials rotation for the seeded admin (`POST /api/v1/account/credentials/initial`)
- Multi-channel MFA engine — TOTP end-to-end; Email/SMS/WhatsApp/Push channels fully implemented behind the provider switches above
- Flat-workspace multi-tenancy: workspaces + memberships, invites (preview/accept), scoped RBAC (16 permissions, role levels), platform admin via `User.IsPlatformAdmin`
- User administration + self-service account: profile, addresses, phone numbers, social links, sessions, data export, deactivation, notification preferences, avatar upload
- Notification center with a SignalR real-time hub; admin compose/send
- Tickets, app changelog API, global activity log + per-user activity timeline
- App-wide behavior settings (`GET`/`PUT /api/v1/settings`) and the encrypted `AppIntegration` credential store (4 seeded provider rows: `resend-email`, `twilio`, `firebase-push`, `cloudflare-storage`)
- Serilog + correlation IDs, security headers, CORS, global `auth` + per-IP MFA rate limits, JWT signing-key startup guard, health endpoints (`/health`, `/health/ready`), Redis permission/feature-switch cache (optional, fail-open), data-retention worker, OpenAPI + Swagger in Development (elsewhere only with `Swagger:Enabled=true`)
- Image pipeline (SkiaSharp → WebP) behind `IFileStorageService` — Local disk today, Cloudflare R2 code-complete (Phase 4 makes it real)
- ~490-test Testcontainers integration suite, CI + weekly CVE-scan workflows, Dockerfile and a staging reference stack (`deploy/staging/`) — deployment itself is per project

### Coming soon — the roadmap

One feature per phase, each shipped as its own tagged release of the starter. Scope, dependencies and exit criteria live in **[Plan.md](Plan.md)**.

| Phase | Feature | In one line |
|---|---|---|
| 1 | File storage fixes | Done: `Local` uploads served over HTTP (`.webp` only), delete only our own files, S3 client disposed |
| 2 | Email verification flow | Link-style verify emails + verify page/banner/resend UI |
| 3 | Forgot / reset password | Public reset flow — single-use token, kills all sessions |
| 4 | Cloudflare R2 rollout | Real credentials + smoke test; flip `FileStorage:Provider` |
| 5 | Username login | `User.Username` as an alternate sign-in identifier |
| 6 | Phone & SMS | Done in code: confirmable phone number (SMS code), MFA number lock, hardened Twilio SMS sender. Open: login-by-phone, a real Twilio round trip (no credentials, nothing sent for real) |
| 7 | Push notifications | Done in code: device registry (`/account/push-devices`: register, list, remove, test-send), Firebase error classification that prunes dead tokens, MFA push over registered devices. A real Firebase send was not run (no credentials) and getting a token in the browser (Firebase web SDK) is not built |
| 8 | 2FA rollout | Auto-send rules, three stacked recovery paths (recovery codes, delayed self-service email reset, platform-admin override), `docs/auth.md` |
| 9 | Social login — Google | **Done**: Google ID-token sign-in, link/unlink, last-method guard; set `GoogleSignIn:ClientId` to turn it on |
| 10 | WhatsApp channel | Done in code: per-type templates, retrying outbox + dead-letter, hardened Twilio sender (real sandbox sends need credentials: not yet run) |
| 11 | Workspace branding | Done: display name, logo, timezone, currency per workspace (`/workspaces/mine/settings`, `/workspaces/mine/logo`) |
| 12 | Invite management | List / resend / revoke pending invites — **done** |
| 13 | Workspace API keys | `X-Api-Key` server auth — read-only scopes, revocable, hashed at rest — **done** |
| 14 | Outbound webhooks | HMAC-signed event delivery with retries + dead-letter — **done** |
| 15 | Admin impersonation | Time-boxed, fully audited "act as user" |
| 16 | PlatformSupport | Audited cross-workspace support access, mandatory reason |
| 17 | Workspace suspend/reactivate | Done: direct platform-admin suspend switch, separate from the user-deactivation cascade |
| 18 | Rotation anomaly signal (optional) | Read-only per-session refresh-rotation view |
| 19 | Security checkup | 14-point audit + sign-off — the gate over the risky phases above |

---

## Reference

Everything below documents the starter as it exists — architecture, endpoints, configuration, patterns.

### Table of Contents

1. [What Ships in the Box](#what-ships-in-the-box)
2. [Architecture Overview](#architecture-overview)
3. [Project Structure](#project-structure)
4. [Tech Stack & Libraries](#tech-stack--libraries)
5. [Domain Model](#domain-model)
6. [Design Patterns](#design-patterns)
7. [SOLID Principles in Practice](#solid-principles-in-practice)
8. [Security](#security)
9. [Authentication & Authorization Flow](#authentication--authorization-flow)
10. [Database & Persistence](#database--persistence)
11. [API Endpoints Reference](#api-endpoints-reference)
12. [Middleware Pipeline](#middleware-pipeline)
13. [Logging & Observability](#logging--observability)
14. [File Storage](#file-storage)
15. [Activity Logging & Audit Trail](#activity-logging--audit-trail)
16. [Health Checks](#health-checks)
17. [Docker](#docker)
18. [CI/CD Pipelines](#cicd-pipelines)
19. [Prerequisites](#prerequisites)
20. [Running Locally (Development)](#running-locally-development)
21. [Configuration Reference](#configuration-reference)
22. [Testing](#testing)
23. [Adding a Vertical Slice](#adding-a-vertical-slice)

---

## What Ships in the Box

| Capability | Detail |
|---|---|
| **Authentication** | JWT access token + rotating HttpOnly refresh token, reuse-detection cascade, per-session workspace switching |
| **Forced credentials rotation** | Seeded admin must rotate email + password before anything else works |
| **MFA engine** | TOTP (works today) + Email/SMS/WhatsApp/Push channels (deliver once a provider is configured) |
| **Multi-tenancy** | Flat workspaces; all queries scoped via WorkspaceMembership |
| **RBAC** | Permission-based authorization with 16 built-in permissions; platform admin via `User.IsPlatformAdmin` |
| **Workspace invites** | Email invite → preview → accept (join or create account); admins list, resend and revoke open invites (Phase 12) |
| **Workspace API keys** | Admins mint hashed, scoped, expirable keys (secret shown once); `X-Api-Key` authenticates as the workspace on an explicit allow-list of read endpoints only (Phase 13) |
| **Account self-service** | Profile, addresses, phone numbers, social links, sessions, data export, deactivation |
| **Notifications** | In-app inbox + SignalR real-time push; admin compose/send |
| **Integrations store** | `AppIntegration` rows hold provider credentials, secrets encrypted at rest |
| **App settings** | Singleton `AppSettings` row — email-verification and MFA feature toggles |
| **Background jobs** | Hangfire engine with per-run logs and progress, retention, manual trigger, editable cron schedules, platform-admin Jobs API and a SignalR hub; two sample jobs ship |
| **Tickets & changelog** | Workspace-scoped tickets; app-wide changelog API |
| **Audit fields** | `CreatedAt`, `CreatedBy`, `UpdatedAt`, `UpdatedBy` on every entity, auto-populated |
| **Activity log** | Structured event log for every write operation + per-user activity timeline |
| **Structured logging** | Serilog with correlation IDs, console + rolling file sinks |
| **Rate limiting** | Fixed-window `auth` bucket + per-IP `mfa-*` partitions |
| **Security headers** | X-Content-Type-Options, X-Frame-Options, Referrer-Policy |
| **CORS** | Configured via `appsettings.json`, credentials-safe |
| **Avatar upload** | Local disk or Cloudflare R2, SkiaSharp validation & resize (Local files not served back until Phase 1) |
| **Health checks** | Liveness (`/health`) + readiness (`/health/ready` with DB probe) |
| **Integration tests** | Testcontainers spins up a real PostgreSQL for every test run |
| **Docker** | Multi-stage build; non-root runtime image; docker-compose for local dev |
| **CI/CD** | GitHub Actions — build + test on every push; weekly CVE scan |

---

## Architecture Overview

The project follows **Clean Architecture** (also known as Onion Architecture). Dependencies only point inward: the outer layers depend on the inner ones, never the reverse.

```
┌─────────────────────────────────────────────────────────┐
│  Core.Api          (HTTP, controllers, middleware, DI)  │
│  ┌───────────────────────────────────────────────────┐  │
│  │  Core.Infrastructure  (EF Core, JWT, hashing,     │  │
│  │                        repos, file storage)       │  │
│  │  ┌─────────────────────────────────────────────┐  │  │
│  │  │  Core.Application  (CQRS handlers,          │  │  │
│  │  │                     validators, behaviors)  │  │  │
│  │  │  ┌───────────────────────────────────────┐  │  │  │
│  │  │  │  Core.Domain   (entities, value       │  │  │  │
│  │  │  │                 objects, no deps)     │  │  │  │
│  │  │  └───────────────────────────────────────┘  │  │  │
│  │  └─────────────────────────────────────────────┘  │  │
│  └───────────────────────────────────────────────────┘  │
└─────────────────────────────────────────────────────────┘
```

**Dependency rule:** `Core.Api` → `Core.Application` ← `Core.Infrastructure`. Both outer layers depend on `Core.Domain`. Nothing inside the domain knows about the web, the database, or any framework.

### Layer Responsibilities

| Layer | Responsibility | Key types |
|---|---|---|
| `Core.Domain` | Business entities, value objects, zero framework deps | `User`, `Workspace`, `Role`, `Permission`, `ActivityLog`, `AuditableEntity` |
| `Core.Application` | Use-case logic, CQRS contracts, interfaces, pipeline behaviors | Commands, Queries, Handlers, Validators, `Result<T>`, `IRepository<T>` |
| `Core.Infrastructure` | EF Core, PostgreSQL, JWT, password hashing, file storage, repositories | `CoreDbContext`, `JwtTokenProvider`, `PasswordHasher`, `ActivityLogService` |
| `Core.Api` | ASP.NET Core entry point, controllers, middleware, auth policies | Controllers, Middleware, `PermissionAuthorizationHandler`, `Program.cs` |
| `Core.Test` | Integration tests with real PostgreSQL via Testcontainers | `PgContainerFixture`, `IntegrationTestBase`, test classes |

---

## Project Structure

```
dotnet-backend-starter/
│
├── BackendStarter.slnx                      # Solution file (.slnx format, .NET 10+)
│
├── Core.Api/                                # ASP.NET Core web host
│   ├── Authorization/
│   │   ├── PermissionAuthorizationHandler.cs
│   │   ├── PermissionPolicyProvider.cs      # Dynamically creates policies from "Permission:x.y"
│   │   └── PermissionRequirement.cs
│   ├── Common/
│   │   ├── Mapping/
│   │   │   └── ResultToActionResultMapper.cs # Result<T> → IActionResult extension
│   │   ├── Responses/
│   │   │   ├── BaseResponse.cs
│   │   │   ├── BaseResponse{T}.cs           # Wraps payload + status + error
│   │   │   ├── PagedResponse{T}.cs
│   │   │   └── PaginationMeta.cs
│   │   └── Serialization/
│   │       └── DateTimeOffsetFormatConverter.cs # ddMMyyyy HH:mm:ss UTC for every timestamp
│   ├── Controllers/
│   │   ├── AccountAddressesController.cs
│   │   ├── AccountBillingController.cs
│   │   ├── AccountController.cs
│   │   ├── AccountDataExportController.cs
│   │   ├── AccountLifecycleController.cs
│   │   ├── AccountLogsController.cs
│   │   ├── AccountMfaController.cs
│   │   ├── AccountNotificationSettingsController.cs
│   │   ├── AccountPhoneNumbersController.cs
│   │   ├── AccountSecurityController.cs
│   │   ├── AccountSessionsController.cs
│   │   ├── AccountSocialLinksController.cs
│   │   ├── ActivityController.cs
│   │   ├── AuthController.cs
│   │   ├── ChangelogController.cs
│   │   ├── IntegrationsController.cs
│   │   ├── InvitesController.cs
│   │   ├── NotificationsAdminController.cs
│   │   ├── NotificationsController.cs
│   │   ├── PermissionsController.cs
│   │   ├── RolesController.cs
│   │   ├── SettingsController.cs
│   │   ├── TicketsController.cs
│   │   ├── UserAvatarsController.cs
│   │   ├── UserCredentialsController.cs
│   │   ├── UsersController.cs
│   │   └── WorkspacesController.cs
│   ├── Health/
│   │   └── DatabaseHealthCheck.cs
│   ├── Hubs/
│   │   ├── JobsHub.cs                       # SignalR hub for job run status/progress/logs (platform admin)
│   │   └── NotificationHub.cs               # SignalR hub for real-time notifications
│   ├── Jobs/
│   │   └── JobsHosting.cs                   # AddJobsEngine (Hangfire storage + server) and the startup schedule sync
│   ├── Logs/                                # Rolling daily Serilog output files
│   ├── Middleware/
│   │   ├── CorrelationIdMiddleware.cs
│   │   ├── SecurityHeadersMiddleware.cs
│   │   └── UserContextEnrichmentMiddleware.cs
│   ├── OpenApi/
│   │   └── BearerSecuritySchemeTransformer.cs
│   ├── Properties/launchSettings.json
│   ├── Services/
│   │   ├── ClaimsUserIdProvider.cs
│   │   ├── SignalRJobRunEventPublisher.cs   # Overrides Infrastructure's NullJobRunEventPublisher
│   │   └── SignalRNotificationPusher.cs     # Overrides Infrastructure's NullNotificationPusher
│   ├── appsettings.json                     # Dev config (never production secrets)
│   ├── appsettings.Development.json
│   ├── appsettings.Production.json          # Production overrides (env vars preferred)
│   └── Program.cs                           # Composition root
│
├── Core.Application/                        # Use-case / business logic
│   ├── Common/
│   │   ├── Authorization/
│   │   │   ├── UserLookupService.cs         # Loads user by ID for scoping checks
│   │   │   └── UserScopeAuthorizer.cs       # Enforces shared-workspace scope rules
│   │   ├── Behaviors/
│   │   │   ├── CapabilityBehavior.cs        # 403 Feature.Disabled when a request's capability (service) is inactive
│   │   │   ├── CredentialsChangeEnforcementBehavior.cs # 403s everything while MustChangeCredentials
│   │   │   ├── EmailVerificationBehavior.cs   # Gates IRequireVerifiedEmail when the policy requires verification
│   │   │   ├── LoggingBehavior.cs           # Logs every command/query + outcome
│   │   │   ├── UnhandledExceptionBehavior.cs
│   │   │   └── ValidationBehavior.cs        # Short-circuits on FluentValidation failures
│   │   ├── Cqrs/
│   │   │   ├── ICommand.cs                  # Marker interface for void commands
│   │   │   ├── ICommand{T}.cs               # Marker interface for value-returning commands
│   │   │   └── IQuery{T}.cs                 # Marker interface for queries
│   │   ├── Interfaces/
│   │   │   ├── IActivityLogService.cs
│   │   │   ├── ICallerContextService.cs
│   │   │   ├── ICurrentUserService.cs
│   │   │   ├── IFileStorageService.cs
│   │   │   ├── IImageProcessor.cs
│   │   │   ├── IJwtTokenProvider.cs
│   │   │   ├── IPasswordHasher.cs
│   │   │   ├── ITokenIssuanceService.cs
│   │   │   ├── Notifications/               # INotificationDispatcher + INotificationStrategy
│   │   │   ├── … (senders, MFA, security-alert & misc interfaces — 28 files total)
│   │   │   └── Repositories/
│   │   │       ├── IActivityLogRepository.cs
│   │   │       ├── IAppIntegrationRepository.cs
│   │   │       ├── IAppSettingsRepository.cs
│   │   │       ├── IPermissionRepository.cs
│   │   │       ├── IRefreshTokenRepository.cs
│   │   │       ├── IRoleRepository.cs
│   │   │       ├── IUserQueryRepository.cs
│   │   │       ├── IUserRepository.cs
│   │   │       ├── IWorkspaceMembershipRepository.cs
│   │   │       ├── IWorkspaceRepository.cs
│   │   │       └── … (19 repository interfaces total)
│   │   ├── Options/
│   │   │   ├── AppUrlOptions.cs             # FrontendBaseUrl — links sent in emails
│   │   │   ├── FileStorageOptions.cs
│   │   │   ├── ImageProcessingOptions.cs
│   │   │   ├── JwtOptions.cs
│   │   │   ├── JwtOptionsValidator.cs       # Startup guard — refuses missing/short/known keys
│   │   │   ├── NotificationProviderOptions.cs # Email/Sms/WhatsApp/Push provider switches
│   │   │   └── PasswordPolicyOptions.cs
│   │   └── Result/
│   │       ├── Error.cs
│   │       ├── ErrorType.cs
│   │       ├── Errors.cs                    # Static error catalogue
│   │       ├── Result.cs
│   │       └── Result{T}.cs
│   ├── Features/
│   │   ├── Account/Commands/{AddAddress,AddPhoneNumber,AddSocialLink,
│   │   │   ChangeInitialCredentials,ConfirmMfa,DeactivateAccount,DeleteAddress,
│   │   │   DeletePhoneNumber,DeleteSocialLink,DisableMfa,EnableMfa,
│   │   │   RegenerateRecoveryCodes,ResendEmailVerification,RevokeOtherSessions,
│   │   │   RevokeSession,UpdateAddress,UpdateMyNotifications,UpdateMyProfile,
│   │   │   UpdateMySecurity,UpdatePhoneNumber,UpdateSocialLink}/
│   │   ├── Account/Queries/{ExportMyData,GetMyAddresses,GetMyBilling,GetMyNotifications,
│   │   │   GetMyPhoneNumbers,GetMyProfile,GetMySessions,GetMySocialLinks}/
│   │   ├── AccountLogs/Queries/GetMyLogs/
│   │   ├── ActivityLog/Queries/GetActivityLog/
│   │   ├── Auth/Commands/{Logout,Refresh,Register,SendMfaCode,SwitchWorkspace,
│   │   │   VerifyEmail,VerifyMfa}/
│   │   ├── Auth/Queries/{GetMyWorkspaces,GetUserWorkspaces,Login}/
│   │   ├── Changelog/Commands/{AddChangelogEntry,CreateChangelogRelease,
│   │   │   DeleteChangelogEntry,DeleteChangelogRelease,UpdateChangelogRelease}/
│   │   ├── Changelog/Common/
│   │   ├── Changelog/Queries/{GetChangelog,GetChangelogReleaseById}/
│   │   ├── Integrations/Commands/{DeleteAppIntegrationIcon,UpdateAppIntegration,
│   │   │   UploadAppIntegrationIcon}/
│   │   ├── Integrations/Queries/GetAppIntegrations/
│   │   ├── Notifications/Commands/{ArchiveNotification,DeleteSentNotification,
│   │   │   DeleteUserNotification,MarkAllNotificationsRead,MarkNotificationRead,
│   │   │   SendNotification}/
│   │   ├── Notifications/Queries/{GetNotifications,GetSentNotificationById,
│   │   │   GetSentNotifications,GetUnreadCount}/
│   │   ├── Permissions/Queries/{GetMyPermissions,GetPermissions}/
│   │   ├── Profile/Commands/{ChangeEmail,ChangePassword,DeleteAvatar,UploadAvatar}/
│   │   ├── Roles/Commands/{AssignRolePermissions,CreateRole,UpdateRole}/
│   │   ├── Roles/Queries/{GetAssignableRoles,GetRoles}/
│   │   ├── Settings/Commands/UpdateAppSettings/
│   │   ├── Settings/Queries/GetAppSettings/
│   │   ├── Tickets/Commands/{AddTicketComment,AssignTicket,CreateTicket,
│   │   │   UpdateTicketStatus}/
│   │   ├── Tickets/Queries/{GetMyTickets,GetTicketById}/
│   │   ├── Users/Commands/{CreateUser,DeleteUser,ResetPassword,RestoreUser,UpdateUser}/
│   │   │   Queries/{GetUserById,GetUsers}/
│   │   └── Workspaces/Commands/{AcceptWorkspaceInvite,AddWorkspaceMember,CreateWorkspace,
│   │       DeleteWorkspace,InviteWorkspaceMember,LeaveWorkspace,RemoveWorkspaceMember,
│   │       UpdateWorkspace,UpdateWorkspaceMemberRole}/
│   │       Queries/{GetWorkspaceAssignableRoles,GetWorkspaceInvite,GetWorkspaceMembers,GetWorkspaces}/
│   └── DependencyInjection.cs
│
├── Core.Domain/                             # Pure business model — zero framework deps
│   ├── Activity/
│   │   ├── UserActivityEvent.cs
│   │   └── UserActivityGroup.cs
│   ├── Audit/
│   │   └── ActivityLog.cs
│   ├── Changelog/
│   │   ├── ChangelogEntry.cs
│   │   ├── ChangelogEntryType.cs
│   │   └── ChangelogRelease.cs
│   ├── Common/
│   │   ├── AuditableEntity.cs               # CreatedAt/By, UpdatedAt/By
│   │   └── Entity.cs                        # Guid Id base
│   ├── Identity/
│   │   ├── Address.cs
│   │   ├── AppIntegration.cs
│   │   ├── AppSettings.cs
│   │   ├── EmailVerificationToken.cs
│   │   ├── Gender.cs
│   │   ├── MfaChannel.cs
│   │   ├── MfaOneTimeCode.cs
│   │   ├── MfaSettings.cs
│   │   ├── NotificationSettings.cs
│   │   ├── Permission.cs
│   │   ├── PermissionCatalog.cs             # 16 permissions with stable GUIDs
│   │   ├── PhoneNumber.cs
│   │   ├── RecoveryCode.cs
│   │   ├── RefreshToken.cs
│   │   ├── Role.cs
│   │   ├── RolePermission.cs
│   │   ├── SocialLink.cs
│   │   ├── User.cs
│   │   ├── Workspace.cs
│   │   ├── WorkspaceInvite.cs
│   │   └── WorkspaceMembership.cs
│   ├── Notifications/
│   │   ├── Notification.cs
│   │   ├── NotificationChannel.cs
│   │   ├── NotificationRecipient.cs
│   │   ├── NotificationType.cs
│   │   ├── RecipientType.cs
│   │   ├── TargetScope.cs
│   │   └── UserNotification.cs
│   └── Tickets/
│       ├── Ticket.cs
│       ├── TicketComment.cs
│       └── TicketStatus.cs
│
├── Core.Infrastructure/                     # EF Core, JWT, hashing, storage, repos
│   ├── Audit/
│   │   └── ActivityLogService.cs
│   ├── FileStorage/
│   │   ├── CloudflareFileStorageService.cs
│   │   ├── ImageProcessor.cs
│   │   ├── LocalFileStorageService.cs
│   │   └── StorageUrlOwnership.cs
│   ├── Identity/
│   │   ├── AppIntegrationSecretProtector.cs
│   │   ├── CallerContextService.cs
│   │   ├── CurrentUserService.cs
│   │   ├── JwtTokenProvider.cs
│   │   ├── MfaChallengeTokenService.cs
│   │   ├── PasswordHasher.cs
│   │   ├── RecoveryCodeIssuer.cs
│   │   ├── RefreshTokenGenerator.cs
│   │   ├── SessionWorkspaceResolver.cs
│   │   ├── TokenHasher.cs
│   │   ├── TokenIssuanceService.cs
│   │   ├── TotpSecretProtector.cs
│   │   └── TotpService.cs
│   ├── Persistence/
│   │   ├── Configurations/                  # EF Fluent API entity configs
│   │   ├── Migrations/                      # EF Core migration files
│   │   ├── Repositories/                    # Concrete repository implementations
│   │   ├── AuditableEntityInterceptor.cs    # Auto-populates audit fields on SaveChanges
│   │   └── CoreDbContext.cs
│   ├── Services/
│   │   ├── AppIntegrationSettingsProvider.cs
│   │   ├── EmailNotificationStrategy.cs
│   │   ├── FcmErrorClassifier.cs           # FCM v1 error response -> PushSendException (token invalid / transient)
│   │   ├── FirebasePushSender.cs           # Real push — wired when Push:Provider="Firebase"
│   │   ├── LoggingEmailSender.cs           # Default dev stub (Email:Provider="Logging")
│   │   ├── LoggingPushNotificationSender.cs
│   │   ├── LoggingSmsSender.cs
│   │   ├── LoggingWhatsAppSender.cs
│   │   ├── NotificationDispatcher.cs
│   │   ├── NullNotificationPusher.cs        # Default no-op; Program.cs overrides with SignalRNotificationPusher
│   │   ├── PushDeliveryService.cs          # Fan-out to a user's registered devices, prunes tokens Firebase rejects
│   │   ├── PushNotificationStrategy.cs
│   │   ├── ResendEmailSender.cs            # Real email — wired when Email:Provider="Resend"
│   │   ├── SecurityAlertDispatcher.cs
│   │   ├── SmsNotificationStrategy.cs
│   │   ├── TwilioSmsSender.cs              # Real SMS — wired when Sms:Provider="Twilio"
│   │   ├── TwilioWhatsAppSender.cs         # Real WhatsApp — wired when WhatsApp:Provider="Twilio"; classifies failures, no secrets in logs
│   │   ├── UserActivityTimelineService.cs
│   │   └── WhatsAppNotificationStrategy.cs
│   └── DependencyInjection.cs
│
├── Core.Test/                               # Integration tests
│   ├── Infrastructure/
│   │   ├── IntegrationTestBase.cs
│   │   ├── PgContainerFixture.cs            # Starts PostgreSQL in a Docker container
│   │   └── TestContext.cs
│   ├── AccountBillingTests.cs
│   ├── AccountDataExportTests.cs
│   ├── AccountDeactivationTests.cs
│   ├── AccountEmailVerificationTests.cs
│   ├── AccountLogsTests.cs
│   ├── AccountMfaTests.cs
│   ├── AccountNotificationsTests.cs
│   ├── AccountProfileTests.cs
│   ├── AccountSecurityTests.cs
│   ├── AccountSessionsTests.cs
│   ├── ActivityLogScopingTests.cs
│   ├── AddressManagementTests.cs
│   ├── AppSettingsTests.cs
│   ├── AuthTests.cs
│   ├── AvatarManagementTests.cs
│   ├── AvatarUploadTests.cs
│   ├── BaseResponseSerializationTests.cs
│   ├── CapturingEmailSender.cs
│   ├── CapturingPushNotificationSender.cs
│   ├── CapturingSmsSender.cs
│   ├── CapturingWhatsAppSender.cs
│   ├── ChangelogManagementTests.cs
│   ├── CreateWorkspaceTests.cs
│   ├── DateTimeOffsetFormatConverterTests.cs
│   ├── ForcedCredentialsChangeTests.cs
│   ├── IntegrationCollection.cs
│   ├── JwtOptionsValidatorTests.cs
│   ├── NotificationTests.cs
│   ├── OrphanBackfillTests.cs
│   ├── PermissionCatalogTests.cs
│   ├── PermissionDelegationTests.cs
│   ├── PermissionQueryTests.cs
│   ├── PhoneNumberManagementTests.cs
│   ├── RefreshTokenTests.cs
│   ├── RoleLevelConstraintTests.cs
│   ├── RoleManagementTests.cs
│   ├── RoleQueryTests.cs
│   ├── SessionWorkspaceTests.cs
│   ├── SocialLinkManagementTests.cs
│   ├── WorkspaceDeactivationCascadeTests.cs
│   ├── ApiKeyHttpTests.cs
│   ├── ApiKeyTests.cs
│   ├── WorkspaceInviteManagementTests.cs
│   ├── WorkspaceInviteTests.cs
│   ├── WorkspaceManagementTests.cs
│   ├── WorkspaceSuspensionTests.cs
│   ├── WorkspaceMemberManagementTests.cs
│   ├── WorkspaceRenameContractTests.cs
│   ├── WorkspaceScopingTests.cs
│   ├── WorkspaceSwitchingTests.cs
│   ├── TestCurrentUserService.cs
│   ├── TicketManagementTests.cs
│   ├── UserManagementTests.cs
│   ├── UserQueryTests.cs
│   └── ValidationTests.cs
│
├── .github/
│   └── workflows/
│       ├── ci.yml                           # Build + test on push/PR
│       └── security.yml                     # Weekly CVE scan
│
├── Dockerfile                               # Multi-stage build → ~250 MB runtime image
├── docker-compose.yml                       # API + PostgreSQL for local dev
├── Plan.md                                  # Full delivery roadmap
└── CLAUDE.md                                # Claude Code instructions
```

---

## Tech Stack & Libraries

### Runtime

| Package | Version | Purpose |
|---|---|---|
| .NET / ASP.NET Core | 11.0 | Web framework, DI, middleware |
| Npgsql.EntityFrameworkCore.PostgreSQL | 11.0.0 | PostgreSQL driver + EF Core provider |
| Microsoft.EntityFrameworkCore | 11.0.0 | ORM, migrations, interceptors |
| Microsoft.AspNetCore.OpenApi | 11.0.0 | OpenAPI document generation |
| Swashbuckle.AspNetCore.SwaggerUI | 11.0.1 | Swagger UI served over the generated OpenAPI document |
| Hangfire.AspNetCore / Hangfire.Core | 1.8.24 / 1.8.0 | Background jobs server and scheduling (no public Hangfire dashboard) |
| Hangfire.PostgreSql | 1.21.1 | Job storage in CoreDb's dedicated `hangfire` schema |
| Cronos / CronExpressionDescriptor / TimeZoneConverter | 0.10.0 / 2.34.0 / 7.2.0 | Cron parsing, human-readable schedule text, IANA time zones for the Jobs API |

### Authentication & Security

| Package | Version | Purpose |
|---|---|---|
| Microsoft.AspNetCore.Authentication.JwtBearer | 11.0.0 | JWT middleware |
| System.IdentityModel.Tokens.Jwt | 8.0.1 | Token generation & validation |
| Microsoft.IdentityModel.Tokens | 8.0.1 | Signing keys, symmetric security key |
| Otp.NET | 1.4.0 | TOTP code generation/validation for MFA |
| Microsoft.AspNetCore.DataProtection.EntityFrameworkCore | 11.0.0 | Persists Data Protection keys so encrypted TOTP secrets survive restarts |

### Application Layer

| Package | Version | Purpose |
|---|---|---|
| MediatR | 12.2.0 | CQRS dispatcher — sends commands/queries to handlers |
| FluentValidation | 11.10.0 | Request validation in pipeline behaviors |
| FluentValidation.DependencyInjectionExtensions | 11.10.0 | Auto-registers validators from the assembly |

### Logging

| Package | Version | Purpose |
|---|---|---|
| Serilog.AspNetCore | 8.0.3 | Structured logging, HTTP request logging |
| Serilog.Sinks.File | 6.0.0 | Rolling daily log files |

### File Handling

| Package | Version | Purpose |
|---|---|---|
| SkiaSharp | 4.154.0 | Image validation, resize, WebP conversion — MIT license, no key needed. `SkiaSharp.NativeAssets.Linux.NoDependencies` ships the native library inside the publish output, so the Linux container needs no extra system packages. |

### Testing

| Package | Version | Purpose |
|---|---|---|
| xunit | 2.9.2 | Test framework |
| Microsoft.NET.Test.Sdk | 17.12.0 | Test runner |
| Testcontainers.PostgreSql | 4.16.0 | Real PostgreSQL in Docker for integration tests |

---

## Domain Model

### Entity Hierarchy

```
Entity (Guid Id)
├── AuditableEntity (CreatedAt, CreatedBy, UpdatedAt, UpdatedBy)
│   ├── Workspace
│   ├── WorkspaceMembership
│   ├── WorkspaceInvite
│   ├── User
│   ├── Role
│   ├── Permission
│   ├── RefreshToken
│   ├── RecoveryCode
│   ├── EmailVerificationToken
│   ├── MfaOneTimeCode
│   ├── PhoneNumber
│   ├── SocialLink
│   ├── Notification
│   ├── Ticket
│   ├── ChangelogRelease
│   ├── AppSettings
│   └── AppIntegration
├── ActivityLog
├── TicketComment
├── UserNotification
├── NotificationRecipient
├── UserActivityEvent
├── UserActivityGroup
├── ChangelogEntry
└── Address

Owned / join types with no Entity base: MfaSettings, NotificationSettings (one-to-one
per user), RolePermission (Role↔Permission join).
```

### Identity Aggregate

```
Workspace (aggregate root)
  ├── Id: Guid
  ├── Name: string                   ← workspaces are flat, names are not unique
  ├── Kind: WorkspaceKind            ← Personal (public sign-up) or Managed (platform-admin
  │                                     created for a client); init-only, fixed at creation
  ├── IsActive: bool                 ← false only through the user-deactivation cascade
  ├── IsSuspended / SuspendedAt / SuspendedBy / SuspensionReason
  │                                  ← direct platform-admin suspension (Phase 17), its own flag;
  │                                     access needs IsActive && !IsSuspended
  └── (members via WorkspaceMembership)

User
  ├── Id: Guid
  ├── Email: string
  ├── FirstName / LastName: string?  ← no DisplayName column; compose client-side if needed
  ├── PasswordHash: string           ← PBKDF2 (Rfc2898DeriveBytes), never plain text
  ├── IsActive: bool
  ├── IsDeleted: bool                ← soft delete
  ├── ProfilePicUrl: string?         ← renamed from AvatarUrl
  ├── EmailVerified: bool
  ├── Gender: Gender?                ← enum { Male, Female } — binary by design, no third option
  ├── Addresses: List<Address>       ← Label, Street, Floor, City, PostalCode, Country
  ├── SocialLinks: List<SocialLink>  ← Name, Link
  ├── PhoneNumbers: List<PhoneNumber> ← Name?, DialCode?, Number, IsVerified, VerifiedAt?, NormalizedNumber? (SMS-code confirmation, Phase 6; E.164, unique while confirmed)
  ├── Mfa: MfaSettings               ← own table ("MfaSettings"), one row per user, UserId is
  │                                     both its PK and its FK to Users.Id — user.Mfa.*
  │     ├── IsTotpMfaEnabled: bool
  │     ├── TotpSecretEncrypted: string?  ← IDataProtector, never hashed (must decrypt to verify)
  │     ├── TotpEnabledAt: DateTimeOffset?
  │     ├── PreferredMfaChannel: MfaChannel    ← Totp/Email/Sms/WhatsApp/PushNotification
  │     ├── IsEmailMfaEnabled / IsSmsMfaEnabled / IsWhatsAppMfaEnabled / IsPushMfaEnabled: bool
  │     └── DevicePushToken: string?   ← legacy single token; registered PushDevices win (Phase 7)
  ├── PushDevices (own table, "PushDevices", no navigation on User) ← Token (unique), Platform (web/android/ios), Name?, LastSeenAt;
  │                                     max 10 per user; cascade-deleted with the user; pruned when Firebase rejects the token
  ├── Notifications: NotificationSettings ← own table ("NotificationSettings"), one row per
  │   │                                     user, UserId is both its PK and its FK to Users.Id
  │   ├── Desktop: bool              ← show desktop/browser push popups
  │   ├── UnreadMessageBadge: bool   ← show the unread-count badge on the bell icon
  │   ├── Email: string              ← jsonb array of email categories opted into, e.g. ["newsAndUpdate"]
  │   └── NotifyMeAbout: string      ← in-app "notify me about" scope, e.g. "allActivity"
  ├── IsPlatformAdmin: bool          ← platform powers, independent of workspace roles
  ├── MustChangeCredentials: bool    ← seeded true on the first platform admin; cleared only by
  │                                     POST /account/credentials/initial (change email + password)
  ├── LastWorkspaceId: Guid? → Workspace ← login/refresh fallback for the session workspace
  └── WorkspaceMemberships: List<WorkspaceMembership> ← per-workspace role, access source of truth

Role
  ├── Id: Guid
  ├── Name: string
  ├── Description: string?
  ├── Level: int                     ← 1=Admin, 2+=custom (0 retired — was the SuperAdmin role)
  ├── WorkspaceId: Guid?             ← null = global role
  └── RolePermissions: List<RolePermission>

Permission
  ├── Id: Guid (stable, seeded)
  └── Name: string                   ← e.g. "users.read"

RolePermission
  ├── RoleId: Guid
  └── PermissionId: Guid

RefreshToken
  ├── Id: Guid
  ├── UserId: Guid
  ├── SessionId: Guid                ← stable across rotation, embedded as the `sid` JWT claim
  ├── CurrentWorkspaceId: Guid?      ← the session's workspace, rewritten by switch-workspace
  ├── TokenHash: string              ← SHA-256 of the actual token, never plain text
  ├── IpAddress: string?
  ├── UserAgent: string?
  ├── ExpiresAt: DateTimeOffset
  └── RevokedAt: DateTimeOffset?     ← null = still valid

RecoveryCode                        ← single-use MFA backup codes, hashed at rest
  ├── UserId: Guid
  ├── CodeHash: string
  └── UsedAt: DateTimeOffset?

EmailVerificationToken               ← hashed token emailed to verify Users.Email
  ├── UserId: Guid
  ├── TokenHash: string
  ├── ExpiresAt: DateTimeOffset
  └── UsedAt: DateTimeOffset?

MfaOneTimeCode                       ← 6-digit code for a dispatch-based MFA channel
  ├── UserId: Guid
  ├── Channel: MfaChannel            ← Email/Sms/WhatsApp/PushNotification (never Totp)
  ├── CodeHash: string
  ├── ExpiresAt: DateTimeOffset      ← 5 minutes
  └── UsedAt: DateTimeOffset?
```

### Notifications Aggregate

```
Notification (aggregate root)
  ├── Title, Body: string
  ├── Type: NotificationType          ← Info/Success/Warning/Error/Announcement
  ├── Channels: NotificationChannel   ← [Flags] Internal 1/Email 2/SMS 4/WhatsApp 8 (only Internal and WhatsApp are delivered)
  ├── TargetScope: TargetScope        ← All/ByWorkspace/ByUser
  ├── CreatedByUserId: Guid
  ├── IsDeleted: bool
  ├── Recipients: List<NotificationRecipient>
  └── UserNotifications: List<UserNotification>

NotificationOutboxMessage            ← WhatsApp outbox (Phase 10): NotificationId (cascade), UserId, Channel, Recipient (E.164), Body,
                                          Status Pending/Sent/DeadLetter, AttemptCount, NextAttemptAt, LockedUntil, LastErrorCode, LastError, CreatedAt, CompletedAt

UserNotification                     ← per-recipient inbox state
  ├── NotificationId, UserId: Guid
  ├── IsRead: bool, ReadAt: DateTimeOffset?
  ├── IsArchived: bool
  └── DeliveredAt: DateTimeOffset
```

### Tickets Aggregate

```
Ticket (aggregate root)
  ├── WorkspaceId: Guid              ← workspace-scoped
  ├── CreatedByUserId: Guid
  ├── AssigneeUserId: Guid?
  ├── Title: string
  ├── Status: TicketStatus           ← Open/InProgress/Resolved/Closed
  └── Comments: List<TicketComment>

TicketComment
  ├── TicketId: Guid → Ticket
  ├── AuthorUserId: Guid
  ├── Body: string
  └── CreatedAt: DateTimeOffset
```

### Changelog Aggregate

```
ChangelogRelease (aggregate root)         ← app-wide, not workspace-scoped
  ├── Version: string                     ← unique, e.g. "1.3.10"
  ├── ReleasedAt: DateTimeOffset
  └── Entries: List<ChangelogEntry>

ChangelogEntry
  ├── ChangelogReleaseId: Guid → ChangelogRelease
  ├── Type: ChangelogEntryType            ← Added/Changed/Deprecated/Removed/Fixed/Security
  ├── Description: string
  └── SortOrder: int                      ← display order within its release
```

### Settings & Integrations Aggregates

```
AppSettings (aggregate root)              ← singleton row; always looked up by AppSettings.SingletonId,
  │                                          never create a second one. Backs GET/PUT /api/v1/settings
  ├── Id: Guid                            ← = AppSettings.SingletonId
  ├── RequireEmailVerification: bool      ← gates EmailVerificationBehavior app-wide; seeded false —
  │                                          a project turns it on once its email provider is configured
  ├── MfaFeatureEnabled: bool             ← when false, MFA challenges never issue and new channels
  │                                          can't be enabled, regardless of per-user settings; seeded true
  ├── TokensValidAfter: DateTimeOffset?   ← access-token revocation cutoff written by
                                             POST /platform/sessions/revoke-all; null = never used
  └── SetupCompleted: bool                ← first-run setup wizard finished (platform admin); default false

AppIntegration (aggregate root)           ← one row per third-party provider (e.g. Cloudflare for
  │                                          image storage), platform-admin-managed. Backs /api/v1/integrations
  ├── Id: Guid
  ├── Code: string                        ← stable identity; seeded only via migration HasData,
  │                                          never accepted by any command/query DTO
  ├── Name: string
  ├── Description: string
  ├── Img: string?
  ├── Category: string
  ├── SecretEncrypted: string?            ← encrypted at rest via IAppIntegrationSecretProtector,
  │                                          never the plaintext value
  └── IsEnabled: bool
```

### Activity Aggregate

```
UserActivityGroup (aggregate root)        ← one row per user per day; backs GET /account/logs
  ├── Id: Guid
  ├── UserId: Guid
  ├── Date: long                          ← epoch day bucket
  └── Events: List<UserActivityEvent>

UserActivityEvent
  ├── Id: Guid
  ├── GroupId: Guid → UserActivityGroup
  ├── Type: string
  ├── DateTime: long                      ← epoch milliseconds
  ├── Ticket: string?
  ├── Status: int
  ├── UserName: string?
  ├── UserImg: string?
  ├── Comment: string?
  ├── Tags: string?
  ├── Files: string?
  └── Assignee: string?
```

### Jobs Aggregate

```
JobDefinition                             ← app-wide (not workspace-scoped); seeded with stable ids
  ├── Key: string (unique)                ← "JobRunLogRetention", "SampleHeartbeat"
  ├── Name, Description
  ├── CronExpression: string              ← 5 or 6 fields, never more often than every 60 s
  ├── TimeZoneId: string                  ← IANA id; the only place a zone is stored
  ├── IsEnabled: bool
  ├── LogRetentionDays: int               ← 1–365 (default 45)
  └── MaxLogLinesPerRun: int              ← 1,000–200,000 (default 20,000)

JobRun                                    ← JobDefinitionId (restrict delete)
  ├── Status: Scheduled | Running | Succeeded | Failed
  ├── ScheduledAt, StartedAt?, CompletedAt?, TriggeredBy? (user id; null = scheduler)
  ├── Error?, ProgressPercent?, ProgressMessage?, ProcessedItems?, TotalItems?
  └── LogCount: int

JobRunLog                                 ← JobRunId (cascade); unique (JobRunId, Sequence)
  ├── Sequence: long, Timestamp, ElapsedMs
  ├── Level: Debug | Information | Warning | Error
  └── Message, Source?, Data? (jsonb), Exception?
```

### Permission Catalog (16 built-in permissions)

| Name | What it allows |
|---|---|
| `permissions.read` | View the permission list |
| `permissions.create` | Create permissions |
| `permissions.manage` | Manage permissions |
| `users.read` | View users within workspace scope |
| `users.create` | Create users within workspace scope |
| `users.manage` | Edit users, reset passwords |
| `users.delete` | Delete users |
| `roles.manage` | Create, edit, assign role permissions |
| `activity.read` | View the activity log |
| `notifications.manage` | Compose and manage notifications |
| `tickets.manage` | Manage and assign any ticket in scope |
| `changelog.read` | View changelog releases |
| `changelog.write` | Publish, edit, and delete changelog releases |

Permissions have **stable GUIDs** in `PermissionCatalog.Ids` — safe to reference in seed data and foreign keys across migrations.

---

## Design Patterns

### 1. CQRS with MediatR

Every operation is a **Command** (write) or a **Query** (read). Both return `Result` or `Result<T>` — never throw across layer boundaries.

```csharp
// Command — returns Result<Guid>
public sealed record CreateUserCommand(
    string Email,
    string Password,
    Guid RoleId,
    Guid? WorkspaceId) : ICommand<Guid>;

// Query — returns Result<List<UserDto>>
public sealed record GetUsersQuery(Guid? WorkspaceId) : IQuery<List<UserDto>>;
```

Feature folder layout:
```
Core.Application/Features/<Domain>/
  Commands/<ActionName>/
    <ActionName>Command.cs
    <ActionName>CommandHandler.cs
    <ActionName>CommandValidator.cs
  Queries/<QueryName>/
    <QueryName>Query.cs
    <QueryName>QueryHandler.cs
    <QueryName>QueryValidator.cs
```

### 2. MediatR Pipeline Behaviors

Every command/query passes through six behaviors **in order**:

```
Request
  → UnhandledExceptionBehavior   (catches unexpected exceptions, returns Failure)
  → LoggingBehavior              (logs request name, outcome, elapsed time)
  → ValidationBehavior           (runs FluentValidation; short-circuits with 422 on failure)
  → CapabilityBehavior           (requests tagged [RequiresCapability(...)] or implementing
  │                                ICapabilityRequest; refuses with 403 Feature.Disabled while
  │                                the capability's delivery service is not active)
  → EmailVerificationBehavior    (only for IRequireVerifiedEmail requests; blocks unless
  │                                the policy's RequireEmailVerification is false — the seeded
  │                                default, or email not active — or the caller's email is verified)
  → CredentialsChangeEnforcementBehavior  (blocks every request with 403
  │                                         Auth.CredentialsChangeRequired while
  │                                         User.MustChangeCredentials is set, except
  │                                         IAllowDuringCredentialsChange ones)
  → Handler
```

```csharp
// ValidationBehavior short-circuits before the handler runs
if (failures.Any())
    return Result.Failure(Errors.Validation.Failed("...", fieldErrors));
```

### 3. Result Pattern

All operations return `Result` or `Result<T>`. No exceptions cross layer boundaries.

```csharp
// Producing a result
return Result<Guid>.Success(user.Id);
return Result.Failure(Error.NotFound("User.NotFound", "User not found."));
return Result.Failure(Error.Conflict("User.EmailTaken", "Email is already registered."));

// Consuming in a controller
var result = await _mediator.Send(command);
return this.ToActionResult(result);
```

`Error` has six subtypes that map directly to HTTP status codes:

| `ErrorType` | HTTP Status |
|---|---|
| `Validation` | 422 Unprocessable Entity |
| `NotFound` | 404 Not Found |
| `Conflict` | 409 Conflict |
| `Unauthorized` | 401 Unauthorized |
| `Forbidden` | 403 Forbidden |
| `Failure` | 500 Internal Server Error |

The `ResultToActionResultMapper` extension handles the mapping so controllers stay thin.

### 4. Repository Pattern

All data access is abstracted behind interfaces in `Core.Application/Common/Interfaces/Repositories/`. Handlers depend on the interface, never on EF Core or `CoreDbContext` directly.

```csharp
// Application layer — no EF dependency
public class CreateUserCommandHandler(IUserRepository userRepo, ...)
{
    await _userRepo.AddAsync(user);
    await _userRepo.SaveChangesAsync();
}

// Infrastructure layer — knows about EF Core
public class UserRepository(CoreDbContext db) : IUserRepository
{
    public async Task AddAsync(User user) => await _db.Users.AddAsync(user);
}
```

There is also a dedicated **read-side repository** (`IUserQueryRepository`) for complex filtered/paged queries, keeping writes and reads separated at the data-access level.

### 5. Options Pattern

All configuration sections are bound to strongly-typed option classes via `IOptions<T>`:

```csharp
// appsettings.json
"PasswordPolicy": { "MinLength": 12, "RequireUppercase": true, ... }

// Options class
public class PasswordPolicyOptions
{
    public int MinLength { get; set; }
    public bool RequireUppercase { get; set; }
    // ...
}

// Usage in handler
public class RegisterCommandHandler(IOptions<PasswordPolicyOptions> passwordPolicy)
```

Options in use: `PasswordPolicyOptions`, `FileStorageOptions`, `ImageProcessingOptions`.

---

## SOLID Principles in Practice

| Principle | Where it's applied |
|---|---|
| **S** — Single Responsibility | Each handler does one thing. `ValidationBehavior` only validates. `LoggingBehavior` only logs. `AuditableEntityInterceptor` only sets audit fields. |
| **O** — Open/Closed | Add a new permission: add a constant to `PermissionCatalog` — no existing code changes. Add a new behavior: register it in DI — the pipeline picks it up automatically. |
| **L** — Liskov Substitution | `CloudflareFileStorageService` and `LocalFileStorageService` both implement `IFileStorageService` and are interchangeable via config. The consuming handler doesn't know which one runs. |
| **I** — Interface Segregation | `ICurrentUserService` (raw claim reading) vs `ICallerContextService` (full validated context) vs `IUserScopeAuthorizer` (cross-user scope checks) — no interface does more than one job. |
| **D** — Dependency Inversion | Every handler depends on an interface (`IUserRepository`, `IJwtTokenProvider`, `IPasswordHasher`). Concrete implementations live in Infrastructure and are wired by DI. |

---

## Security

### JWT Access Tokens

Tokens are signed with **HMAC-SHA256** (`HS256`). The validation pipeline checks:

- ✅ Issuer matches `Jwt:Issuer`
- ✅ Audience matches `Jwt:Audience`
- ✅ Signature valid with `Jwt:Key`
- ✅ Token not expired (`ValidateLifetime = true`)

**Claims embedded in the token:**

| Claim | Content |
|---|---|
| `sub` | User ID (GUID) |
| `email` | User email |
| `jti` | Unique token ID (UUID v4) |
| `sid` | Session ID — stable across refresh rotation, groups a device's tokens |
| `role_level` | Role level of the session's workspace membership (never 0) |
| `workspace_id` | Session workspace GUID — the membership used for `CallerContext` |
| `platform_admin` | `"true"` only when `User.IsPlatformAdmin` (omitted otherwise) |
| `must_change_credentials` | `"true"` only while `User.MustChangeCredentials` (omitted otherwise) |
| `permission` | One claim per permission (multi-valued) |
| `iat` | Issued-at (unix seconds) — written explicitly; JWT validation orders it against `AppSettings.TokensValidAfter` (see Refresh Token Rotation) |

Default expiry: **15 minutes** (configurable via `Jwt:ExpiresInMinutes`).

In addition to the checks above, `JwtBearerEvents.OnTokenValidated` rejects any token whose `iat`
predates `AppSettings.TokensValidAfter` (written by `POST /platform/sessions/revoke-all`). The value
is served through `IAccessTokenCutoff` — a ~5-second in-memory cache, so there is **no database
read per request**; the command drops the cache in-process when it writes. A `null` cutoff (the
default, never used) revokes nothing. Comparison is at **whole-second** granularity
(`AccessTokenCutoffRule`): a token is revoked iff its issued-at second is strictly before the
cutoff's second — tokens minted inside the same second as the cutoff stay valid, which is what lets
the command's own fresh token through. A token with no `iat` sorts as the oldest possible issue
time, so it is rejected whenever a cutoff exists.

> ⚠️ **Production:** set `Jwt__Key` to a random secret ≥ 32 bytes (e.g. `openssl rand -base64 48`) from a secrets manager (Azure Key Vault, AWS Secrets Manager, Docker secrets). Never commit real keys. The app **refuses to start** without it — the only key that works out of the box is the development-only key in `appsettings.Development.json`, which the startup guard rejects in every other environment.

### Refresh Token Rotation

1. Login → short-lived JWT (body) + long-lived refresh token (HttpOnly cookie, `Path=/api/v1/auth`)
2. On expiry → `POST /api/v1/auth/refresh` using the cookie
3. Server: verifies hash, checks not revoked, checks not expired
4. Server: revokes old token, issues new token pair (rotate-on-use)
5. Logout → revoke token + clear cookie

The refresh token is stored as **SHA-256 hash** in the `RefreshTokens` table — never the raw value.

**Native clients** send `X-Client: native` (and no `Origin`): the refresh token then travels in the request and
response body instead of the cookie. See [`docs/frontend-integration.md`](../frontend-integration.md).

**Emergency revocation** — `POST /platform/sessions/revoke-all` (platform admin, password + MFA
re-auth) revokes every refresh token of every user in one UPDATE **and** stores
`AppSettings.TokensValidAfter`, which makes JWT validation reject every access token issued before
that instant — old access *and* refresh credentials die together. The caller gets a fresh pair in
the response; every other session must log in again.

Cookie properties:
- `HttpOnly = true` — JavaScript cannot read it
- `SameSite = Strict` — never sent cross-site
- `Secure = true` in production — HTTPS only
- `Path = /api/v1/auth` — sent only to auth endpoints

### Permission-Based RBAC

```csharp
// How to protect a controller action
[Authorize(Policy = PermissionCatalog.Policies.UsersRead)]
public async Task<IActionResult> GetUsers(...)

// How the policy is checked
// PermissionPolicyProvider creates "Permission:users.read" dynamically
// PermissionAuthorizationHandler checks the "permission" claim in the JWT
```

**Role hierarchy enforced in handlers (not just DB):**
- Admins can only see/manage users who share a workspace membership with them
- Admins can only assign permissions they themselves hold
- Admins can only assign roles with a higher Level number than their own

### Security Headers

Applied by `SecurityHeadersMiddleware` to every response:

| Header | Value | Protection |
|---|---|---|
| `X-Content-Type-Options` | `nosniff` | Prevents MIME-type sniffing attacks |
| `X-Frame-Options` | `DENY` | Prevents clickjacking via iframes |
| `Referrer-Policy` | `no-referrer` | Prevents URL leakage in referrer headers |

### Rate Limiting

Fixed-window limiter on the `auth` policy (applied to `/api/v1/auth/*`):

```json
"RateLimiting": {
  "Auth": {
    "PermitLimit": 10,
    "WindowSeconds": 60
  }
}
```

Returns `429 Too Many Requests` when the window is exceeded. Configure values in `appsettings.json`.

### CORS

Only the origins listed in `Cors:AllowedOrigins` are allowed. Credentials (cookies) are permitted via `AllowCredentials()`. All headers and methods are allowed from those origins.

### Password Storage

Passwords are stored as hashed values (via `IPasswordHasher` / `PasswordHasher`). Plain-text passwords never reach the database.

### Forced Credentials Rotation

`User.MustChangeCredentials` is seeded `true` on the first platform admin — the well-known development credentials (`admin@example.com` / `Admin@1234`) are public knowledge, so the first login must rotate them before anything else works. Login and refresh responses (and a `must_change_credentials` JWT claim) surface the flag to the client; enforcement is always server-side.

- While flagged, `CredentialsChangeEnforcementBehavior` rejects every MediatR request with **403 `Auth.CredentialsChangeRequired`**, and the notifications hub refuses the connection. The flag is re-read from the DB per request — the very next call succeeds once it clears.
- Allow-list (`IAllowDuringCredentialsChange`): `ChangeInitialCredentialsCommand`, `RefreshCommand`, `LogoutCommand`. Nothing else clears the flag.
- `POST /api/v1/account/credentials/initial` `{ newEmail, newUsername, currentPassword, newPassword }` — rotates the email, the username **and** the password in one save. The seeded admin must change both; re-submitting either unchanged is a 422 field error (`Auth.EmailUnchanged` on `newEmail`, `Auth.UsernameUnchanged` on `newUsername`, `Auth.PasswordUnchanged` on `newPassword`). `newUsername` follows the username rules below; a reserved name is accepted only when the caller is a platform admin (the seeded admin is).

| Error code | Status | When |
|---|---|---|
| `Auth.InvalidCredentials` | 401 | Wrong `currentPassword` |
| `User.EmailTaken` | 409 | `newEmail` already belongs to another user |
| `Auth.CredentialsChangeNotRequired` | 409 | Caller isn't flagged |
| `Auth.CredentialsChangeRequired` | 403 | Any other request while flagged |
| `Validation.Failed` | 422 | Password policy / email format / unchanged email or password (see `errors`) |

The regular password endpoints (`POST /users/me/change-password`, `PUT /account/security`) are blocked while flagged, and for every user they also reject a new password identical to the current one with 422 `Auth.PasswordUnchanged`.

---

## Authentication & Authorization Flow

```
Client                          API                           DB
  │                              │                             │
  │── POST /auth/login ─────────►│                             │
  │   { email, password }        │── Lookup user by email ───►│
  │                              │◄─ User (with role+perms) ──│
  │                              │── Verify password hash      │
  │                              │── Generate JWT (claims:     │
  │                              │   sub, email, permissions,  │
  │                              │   workspace_id, role_level) │
  │                              │── Generate refresh token    │
  │                              │── Store SHA256(token) ─────►│
  │◄─ 200 { access_token } ─────│                             │
  │   Set-Cookie: refresh=... ───│                             │
  │                              │                             │
  │── GET /api/v1/users ────────►│                             │
  │   Authorization: Bearer ...  │── Validate JWT signature,   │
  │                              │   lifetime, issuer, audience│
  │                              │── Extract "permission" claims│
  │                              │── Check "users.read" policy  │
  │                              │── Execute handler            │
  │◄─ 200 { users: [...] } ─────│                             │
  │                              │                             │
  │── POST /auth/refresh ───────►│                             │
  │   Cookie: refresh=...        │── Hash cookie value         │
  │                              │── Lookup hash in DB ───────►│
  │                              │── Check not revoked/expired  │
  │                              │── Revoke old token ─────────►│
  │                              │── Issue new token pair       │
  │                              │── Store new hash ───────────►│
  │◄─ 200 { access_token } ─────│                             │
  │   Set-Cookie: refresh=... ───│                             │
```

---

## Database & Persistence

### Database: PostgreSQL 17

Managed via **Entity Framework Core 10** with the Npgsql provider.

### CoreDbContext

All entity configurations are applied via `ApplyConfigurationsFromAssembly()` — each entity has its own `IEntityTypeConfiguration<T>` class in `Persistence/Configurations/`.

### AuditableEntityInterceptor

Runs automatically on every `SaveChanges` / `SaveChangesAsync` call. Populates:

- `CreatedAt` / `CreatedBy` — only on `EntityState.Added`
- `UpdatedAt` / `UpdatedBy` — on every `EntityState.Modified`

`CreatedBy` / `UpdatedBy` are populated from `ICurrentUserService` (reads the `sub` claim from the JWT).

### Migrations

Migrations live in `Core.Infrastructure/Persistence/Migrations/`. Always specify both `--project` and `--startup-project`:

```bash
dotnet ef migrations add <MigrationName> \
  --project Core.Infrastructure \
  --startup-project Core.Api

dotnet ef database update \
  --project Core.Infrastructure \
  --startup-project Core.Api
```

### Seed Data

Seed data lives in `OnModelCreating` with **stable GUIDs** — re-running is idempotent:

| Seeded | Values |
|---|---|
| Roles | Admin (Level 1), User (Level 2) — Level 0 retired; platform powers live on `User.IsPlatformAdmin` |
| Permissions | All 16 entries from `PermissionCatalog` |
| Role-Permission links | Admin → all 16; User → `expenses.read`, `changelog.read` |
| Default workspace | "Default Organization" workspace (`…0010`) |
| System user | `seed@system.local` (`…0099`) — placeholder identity that owns the seeded demo activity rows |
| AppSettings singleton | `…00a0` — `RequireEmailVerification=false`, `MfaFeatureEnabled=true` |
| AppIntegration rows | `resend-email`, `cloudflare-storage`, `twilio`, `firebase-push` — all disabled/unconfigured until a platform admin fills them in |
| Platform admin (startup, not `HasData`) | Created by `DatabaseSeeder` only while no platform admin exists — Development: `admin@example.com` / `Admin@1234`; elsewhere only from `Seed:AdminEmail` + `Seed:AdminPassword`. Seeded with `MustChangeCredentials = true` — the first login must rotate both the email and the password via `POST /account/credentials/initial` before anything else works. |

### Schema Conventions

| Convention | Detail |
|---|---|
| Primary keys | UUID (`Guid`), not int — safe for distributed systems |
| Timestamps | `timestamptz` (timezone-aware) via `DateTimeOffset` |
| Money | `numeric(18,2)` for any monetary values |
| Soft delete | `IsDeleted` flag on `User`; no ON DELETE CASCADE for business entities |

---

## API Endpoints Reference

All routes are prefixed with `/api/v1`.

### Auth

| Method | Route | Auth | Description |
|---|---|---|---|
| POST | `/auth/register` | Public | Register a new user (optional `username`, see Usernames) |
| POST | `/auth/login` | Public (rate-limited) | Login with `identifier` (email, username **or** a confirmed phone number in international form; the legacy `email` property still works), returns JWT + sets refresh cookie, or an MFA challenge if enabled |
| POST | `/auth/external/google` | Public (rate-limited) | Sign in (or sign up) with a Google ID token `{ idToken, nonce }` (the nonce is generated by the client, handed to Google Identity Services and must equal the token's `nonce` claim; 422 when absent or malformed); same response as login (tokens + cookie, or an MFA challenge). 403 `Feature.Disabled` while `GoogleSignIn:ClientId` is empty. See CLAUDE.md "Google sign-in" |
| POST | `/auth/mfa/send-code` | Public (rate-limited) | Dispatch a one-time code to an Email/SMS/WhatsApp/Push MFA channel — 403 `Feature.Disabled` while that channel's service is inactive |
| POST | `/auth/mfa/verify` | Public (rate-limited) | Complete login with a TOTP/recovery/dispatched code, returns JWT + sets refresh cookie — 403 `Feature.Disabled` for a non-Totp channel whose service is inactive |
| POST | `/auth/mfa/reset/request` | Public (rate-limited) | Ask for a delayed MFA reset by `identifier` (email or username). Always 200; an eligible account (verified email, an MFA method on, not a platform admin) is emailed a cancel link and the reset takes effect after `MfaReset:DelayHours` (24-72). 403 `Feature.Disabled` while email is inactive |
| POST | `/auth/mfa/reset/status` | Public (rate-limited) | Status of a pending reset by the emailed cancel `token` (body). 401 `MfaReset.InvalidToken` |
| POST | `/auth/mfa/reset/cancel` | Public (rate-limited) | Cancel a pending reset with the emailed `token` (body). Repeat is a success; 409 `MfaReset.AlreadyCompleted` once applied |
| POST | `/auth/refresh` | Cookie | Rotate refresh token, returns new JWT |
| POST | `/auth/forgot-password` | Public | Email a 6-digit password-reset code (identifier = email or username) — always 200, never reveals whether the account exists; 403 `Feature.Disabled` while email is inactive |
| GET | `/workspaces/{workspaceId}/invites` | Workspace admin | Open (not yet accepted) invites, newest first, each `Pending` or `Expired` — 403 `Feature.Disabled` while `inviteByEmail` is off |
| POST | `/workspaces/{workspaceId}/invites/{inviteId}/resend` | Workspace admin | Resend: new token, fresh 7-day expiry, old link dies, branded email sent again — 409 `Invites.TooSoon` (same cooldown as sending), 409 `Invite.AlreadyAccepted`, 404 `Invite.NotFound`, 403 `Feature.Disabled` |
| DELETE | `/workspaces/{workspaceId}/invites/{inviteId}` | Workspace admin | Revoke: deletes the invite (its link answers invalid/expired); not behind `inviteByEmail`, so it still works when invites are switched off |
| GET | `/workspaces/{workspaceId}/webhooks/event-types` | Workspace admin | Event catalog (key, title, description) |
| GET | `/workspaces/{workspaceId}/webhooks` | Workspace admin | Endpoints of the workspace (never the secret) |
| POST | `/workspaces/{workspaceId}/webhooks` | Workspace admin | Create `{ name, url, eventTypes }`; returns `{ webhook, secret }` once |
| GET | `/workspaces/{workspaceId}/webhooks/{webhookId}` | Workspace admin | One endpoint |
| PUT | `/workspaces/{workspaceId}/webhooks/{webhookId}` | Workspace admin | Update `{ name, url, eventTypes, isEnabled }`; enabling clears the failure counter |
| DELETE | `/workspaces/{workspaceId}/webhooks/{webhookId}` | Workspace admin | Delete with its deliveries |
| POST | `/workspaces/{workspaceId}/webhooks/{webhookId}/rotate-secret` | Workspace admin | New secret, shown once; the old one stops working |
| POST | `/workspaces/{workspaceId}/webhooks/{webhookId}/test` | Workspace admin | Send one `webhook.test` event now (5 per minute); returns the delivery |
| GET | `/workspaces/{workspaceId}/webhooks/{webhookId}/deliveries` | Workspace admin | Paged delivery log, filter `status` (Pending/Succeeded/DeadLetter), `page`, `pageSize` |
| GET | `/workspaces/{workspaceId}/webhooks/{webhookId}/deliveries/{deliveryId}` | Workspace admin | One delivery with payload and attempts |
| GET | `/workspaces/mine/api-keys` | Workspace admin (user session) | The session workspace's API keys: Active/Expired/Revoked, prefix, scopes, last used — never the key; 403 `Feature.Disabled` while `apiKeys` is off |
| GET | `/workspaces/mine/api-keys/scopes` | Workspace admin | The read-only scopes a key may have (`activity.read`, `changelog.read`) and whether you can grant each |
| POST | `/workspaces/mine/api-keys` | Workspace admin | `{ name, scopes[], expiresInDays? }` — returns the plaintext `key` ONCE (`wsk_…`); 422 scope not allowed, 403 `ApiKey.ScopeNotHeld`, 409 `ApiKey.LimitReached` (25 active) |
| DELETE | `/workspaces/mine/api-keys/{apiKeyId}` | Workspace admin | Revoke (soft): refused from the next request; 404 `ApiKey.NotFound`, 409 `ApiKey.AlreadyRevoked`; not behind the feature |
| GET | `/api-key/me` | `X-Api-Key` | Workspace, name, prefix, effective permissions and expiry of the calling key; 403 for a user token; every bad key is one generic 401 (throttled with 429) |
| POST | `/auth/reset-password` | Public | Choose a new password with the emailed code (5 wrong guesses burn it, every session is signed out) — 401 `Auth.InvalidResetCode`; 403 `Feature.Disabled` while email is inactive |
| POST | `/auth/verify-email` | Public | Consume a pre-S9 email-verification link token (never a 6-digit code) — 403 `Feature.Disabled` while email is inactive |
| POST | `/auth/logout` | Cookie | Revoke refresh token, clear cookie |
| POST | `/auth/switch-workspace` | Cookie (rate-limited) | Switch the session to another workspace you are an active member of; returns a new JWT scoped to it |
| GET | `/auth/my-workspaces` | Authenticated | Your workspaces and your role in each (workspace switcher) |
| GET | `/invites/{token}` | Public | Preview a workspace invite |
| POST | `/invites/{token}/accept` | Public | Accept a workspace invite (joins, or creates the account) |

### Users

| Method | Route | Permission | Description |
|---|---|---|---|
| GET | `/users` | `users.read` | List users (scoped to workspace) |
| GET | `/users/{id}` | `users.read` | Get a user by id |
| POST | `/users` | `users.create` | Create a user |
| PUT | `/users/{id}` | `users.manage` | Update a user |
| DELETE | `/users/{id}` | `users.delete` | Delete a user (soft delete) |
| POST | `/users/{id}/restore` | `users.delete` | Restore a soft-deleted user |
| POST | `/users/bulk-delete` | `users.delete` | Delete 1-100 users (`{ userIds }`) with the single delete's rules; answers a per-id result list, activity-logged per user |
| POST | `/users/{id}/reset-password` | `users.manage` | Reset a user's password |
| POST | `/users/me/change-password` | Authenticated | Change own password |
| PUT | `/users/me/email` | Authenticated | Change own email |
| POST | `/users/me/avatar` | Authenticated | Upload own avatar |
| DELETE | `/users/me/avatar` | Authenticated | Delete own avatar |
| POST | `/users/{id}/avatar` | `users.manage` | Admin: upload avatar for user |
| DELETE | `/users/{id}/avatar` | `users.manage` | Admin: delete avatar for user |
| GET | `/users/{id}/workspaces` | platform-admin only (handler-gated) | A user's workspaces and role in each |

### Roles

| Method | Route | Permission | Description |
|---|---|---|---|
| GET | `/roles` | `roles.manage` | List all roles |
| POST | `/roles` | `roles.manage` | Create a role |
| PUT | `/roles/{id}` | `roles.manage` | Update a role |
| PUT | `/roles/{id}/permissions` | `roles.manage` | Assign permissions to a role |

### Permissions

| Method | Route | Permission | Description |
|---|---|---|---|
| GET | `/permissions` | `permissions.read` | List all permissions |
| GET | `/permissions/mine` | Authenticated | Get caller's own permissions |

### Workspaces

| Method | Route | Permission | Description |
|---|---|---|---|
| GET | `/workspaces` | `users.read` | List workspaces the caller can see |
| POST | `/workspaces` | Authenticated | Create a standalone workspace (caller becomes its Admin) |
| PUT | `/workspaces/{workspaceId}` | Workspace admin | Rename a workspace |
| DELETE | `/workspaces/{workspaceId}` | Workspace admin | Delete a workspace |
| POST | `/workspaces/{workspaceId}/leave` | Workspace member | Leave a workspace |
| GET | `/workspaces/{workspaceId}/members` | Workspace admin | List workspace members |
| POST | `/workspaces/{workspaceId}/members` | Workspace admin | Add an existing account to the workspace |
| PUT | `/workspaces/{workspaceId}/members/{userId}` | Workspace admin | Change a member's role |
| DELETE | `/workspaces/{workspaceId}/members/{userId}` | Workspace admin | Remove a member |
| GET | `/workspaces/{workspaceId}/assignable-roles` | Workspace admin | Roles assignable within this workspace |
| POST | `/workspaces/{workspaceId}/invites` | Workspace admin | Invite someone by email — 403 `Feature.Disabled` while email is inactive |
| GET | `/workspaces/mine/settings` | Workspace admin | Branding and settings of the session workspace: `{ workspaceId, name, displayName, logoUrl, timeZone, currency }` |
| PUT | `/workspaces/mine/settings` | Workspace admin | Replace `displayName` (max 200), `timeZone` (IANA id) and `currency` (ISO 4217); blank/null clears a value; 422 on a bad value |
| POST | `/workspaces/mine/logo` | Workspace admin | Multipart `file`; same image pipeline as avatars (WebP); returns the logo URL |
| DELETE | `/workspaces/mine/logo` | Workspace admin | Remove the logo (200 even when there is none) |
| POST | `/workspaces/{workspaceId}/suspend` | Platform admin | Suspend a workspace directly (`{ reason? }`): members are refused like in an inactive workspace, data stays intact; 409 for the caller's own session workspace |
| POST | `/workspaces/{workspaceId}/reactivate` | Platform admin | Lift a direct suspension; access returns on the next request |

### Activity

| Method | Route | Permission | Description |
|---|---|---|---|
| GET | `/activity` | `activity.read` | List activity log (paginated) |
| GET | `/activity/users/{userId}` | `activity.read` | Activity for a user |
| GET | `/activity/entities/{type}/{id}` | `activity.read` | Activity for an entity |

### Account

| Method | Route | Permission | Description |
|---|---|---|---|
| GET | `/account/external-logins` | Authenticated | Linked sign-in providers `{ hasPassword, canUnlink, logins[] }` |
| POST | `/account/external-logins/google` | Authenticated | Link a Google account `{ idToken, nonce, currentPassword? }` (password needed when the Google email differs) |
| DELETE | `/account/external-logins/{provider}` | Authenticated | Unlink; 409 `ExternalLogin.LastSignInMethod` when it is the only way to sign in |
| GET | `/account/profile` | Authenticated | Get caller's own profile |
| PUT | `/account/profile` | Authenticated | Update caller's own profile |
| GET | `/account/phone-numbers` | Authenticated | List caller's own phone numbers |
| POST | `/account/phone-numbers` | Authenticated | Add a phone number |
| PUT | `/account/phone-numbers/{phoneNumberId}` | Authenticated | Update a phone number |
| DELETE | `/account/phone-numbers/{phoneNumberId}` | Authenticated | Delete a phone number (409 `PhoneNumber.LockedByMfa` for the number SMS/WhatsApp MFA uses) |
| POST | `/account/phone-numbers/{phoneNumberId}/send-code` | Authenticated, SMS service active | Text a 6-digit code (10 min, hashed, cooldown and hourly cap); 403 `Feature.Disabled` while SMS is inactive |
| POST | `/account/phone-numbers/{phoneNumberId}/confirm` | Authenticated, SMS service active | Body `{ code }`; confirms the number (5 wrong guesses burn the code) |
| GET | `/account/addresses` | Authenticated | List caller's own addresses |
| POST | `/account/addresses` | Authenticated | Add an address |
| PUT | `/account/addresses/{addressId}` | Authenticated | Update an address |
| DELETE | `/account/addresses/{addressId}` | Authenticated | Delete an address |
| GET | `/account/social-links` | Authenticated | List caller's own social links |
| POST | `/account/social-links` | Authenticated | Add a social link |
| PUT | `/account/social-links/{socialLinkId}` | Authenticated | Update a social link |
| DELETE | `/account/social-links/{socialLinkId}` | Authenticated | Delete a social link |
| PUT | `/account/security` | Authenticated (email-verified) | Update caller's own security settings |
| POST | `/account/credentials/initial` | Authenticated (flagged callers only) | Forced rotation: change email + password in one call, clears `MustChangeCredentials` |
| GET | `/account/notifications` | Authenticated | Get caller's own notification preferences |
| PUT | `/account/notifications` | Authenticated | Update caller's own notification preferences |
| GET | `/account/billing` | Authenticated | Get caller's own billing summary |
| GET | `/account/logs` | Authenticated | Get caller's own activity log (paginated) |
| GET | `/account/sessions` | Authenticated | List caller's own active sessions/devices, each with the rotation anomaly signal (`isSuspicious`, `anomalyReasons`) |
| DELETE | `/account/sessions/others` | Authenticated (email-verified) | Revoke every session except the current one |
| DELETE | `/account/sessions/{sessionId}` | Authenticated (email-verified) | Revoke a specific session |
| GET | `/account/mfa` | Authenticated | The caller's own MFA state: enabled channels, recovery codes left, whether SMS/Push can be enabled |
| POST | `/account/mfa/enable` | Authenticated (email-verified) | Start enabling an MFA channel (Totp/Email/Sms/WhatsApp/Push); Email/Push also return the recovery codes when they are the first channel — 403 `Feature.Disabled` for a non-Totp channel whose service is inactive |
| POST | `/account/mfa/confirm` | Authenticated (email-verified) | Confirm a two-step MFA channel (Totp/Sms/WhatsApp) with a code — 403 `Feature.Disabled` for a non-Totp channel whose service is inactive |
| POST | `/account/mfa/disable` | Authenticated | Disable an MFA channel (re-auth gated, revokes all sessions) |
| POST | `/account/mfa/recovery-codes/regenerate` | Authenticated | Regenerate the 8 single-use recovery codes (re-auth gated); a code works on any MFA channel at sign-in |
| GET | `/account/push-devices` | Authenticated | The caller's own registered push devices (id, platform, name, `tokenHint`, last seen); the token itself is never returned; not capability-gated |
| POST | `/account/push-devices` | Authenticated | Register or refresh a device `{ token, platform: web/android/ios, name? }` (idempotent per token; a token held by another account that was active in the last 30 days is refused, 409 `PushDevice.TokenInUse`, until its owner removes it; max 10 per user, 409 `PushDevice.LimitReached`) — 403 `Feature.Disabled` while push is inactive |
| DELETE | `/account/push-devices/{deviceId}` | Authenticated | Remove one of the caller's own devices (404 `PushDevice.NotFound` for anyone else's) |
| POST | `/account/push-devices/test` | Authenticated (rate-limited) | Send a test push to the caller's own devices (`deviceId?`, `title?`, `body?`); returns `{ attempted, delivered, pruned, failed }`; "delivered" = accepted by Firebase; a token Firebase rejects is deleted — 403 `Feature.Disabled` while push is inactive |
| POST | `/account/email/resend-verification` | Authenticated | Send a new 6-digit verification code (60 s cooldown, 5 per hour) — 403 `Feature.Disabled` while email is inactive |
| POST | `/account/email/verify` | Authenticated | Confirm the email with the 6-digit code (5 wrong guesses burn it) — reachable while the sign-in gate is on |
| PUT | `/account/email/correct` | Authenticated | Replace a still-unverified email and send a new code there — reachable while gated |
| POST | `/account/deactivate` | Authenticated (email-verified) | Deactivate own account, revokes all sessions |
| GET | `/account/export` | Authenticated | Download own data (profile, activity log, tickets) as JSON |

### Me

| Method | Route | Permission | Description |
|---|---|---|---|
| GET | `/me/policy` | Authenticated (any user) | What is on right now: the 17 capability flags (including `mfaResetEmail`) and the MFA channels usable now. A UI hint — the API gate is the truth |

`payload` shape (camelCase; never exposes provider names or settings):

```json
{ "capabilities": { "emailVerification": false, "mfaTotp": true, "mfaEmail": false, "mfaSms": false,
    "mfaWhatsApp": false, "mfaPush": false, "notificationEmail": false, "notificationSms": false,
    "notificationWhatsApp": false, "notificationPush": false, "securityAlertEmails": false,
    "invites": false, "sendTestEmail": false },
  "mfaChannels": ["Totp"],
  "features": ["dashboard", "users", "..."],
  "setupRequired": false }
```

That is the default config (Logging providers). Each capability that needs Email/SMS/WhatsApp/Push becomes `true` only when that service is active (real provider configured with valid settings); `mfaTotp` follows `AppSettings.MfaFeatureEnabled`; `mfaChannels` is empty when MFA is off app-wide, otherwise `Totp` plus every channel whose service is active (`Totp`, `Email`, `Sms`, `WhatsApp`, `PushNotification`). `features` is the caller's effective feature-registry keys in the session organisation; `setupRequired` is true only for a platform admin who has not finished the first-run setup. A feature whose service is inactive answers **403 `Feature.Disabled`** (`CapabilityBehavior`, `[RequiresCapability]`); `Mfa.FeatureDisabled` stays the separate "MFA off app-wide" error. 401 without a token.

### Notifications

| Method | Route | Permission | Description |
|---|---|---|---|
| GET | `/notifications` | Authenticated | Get own notification inbox (paginated, filterable) |
| GET | `/notifications/unread-count` | Authenticated | Get own unread notification count |
| PUT | `/notifications/{id}/read` | Authenticated | Mark a notification read |
| PUT | `/notifications/read-all` | Authenticated | Mark all own notifications read |
| PUT | `/notifications/{id}/archive` | Authenticated | Archive a notification |
| DELETE | `/notifications/{id}` | Authenticated | Delete own notification |
| POST | `/notifications/send` | `notifications.manage` | Compose and send a notification. `channels` is a flags number: Internal 1, Email 2, SMS 4, WhatsApp 8. WhatsApp (8) queues one outbox message per recipient with a phone number; 403 `Feature.Disabled` while the WhatsApp service is inactive |
| GET | `/notifications/sent` | `notifications.manage` | List sent notifications (paginated) |
| GET | `/notifications/sent/{id}` | `notifications.manage` | Get a sent notification by id |
| DELETE | `/notifications/sent/{id}` | `notifications.manage` | Delete a sent notification |

### Tickets

| Method | Route | Permission | Description |
|---|---|---|---|
| POST | `/tickets` | Authenticated | Create a ticket |
| GET | `/tickets` | Authenticated | List caller's own tickets (paginated) |
| GET | `/tickets/{ticketId}` | Authenticated | Get a ticket by id |
| PUT | `/tickets/{ticketId}/status` | Authenticated | Update a ticket's status |
| POST | `/tickets/{ticketId}/comments` | Authenticated | Add a comment to a ticket |
| PUT | `/tickets/{ticketId}/assignee` | `tickets.manage` | Assign a ticket to a user |

### Changelog

| Method | Route | Permission | Description |
|---|---|---|---|
| GET | `/changelog` | `changelog.read` | List releases newest-first (paginated) |
| GET | `/changelog/{releaseId}` | `changelog.read` | Get a release with its entries |
| POST | `/changelog` | `changelog.write` | Publish a new release with entries |
| PUT | `/changelog/{releaseId}` | `changelog.write` | Update a release's version/date |
| DELETE | `/changelog/{releaseId}` | `changelog.write` | Delete a release (cascades its entries) |
| POST | `/changelog/{releaseId}/entries` | `changelog.write` | Add an entry to an existing release |
| DELETE | `/changelog/{releaseId}/entries/{entryId}` | `changelog.write` | Delete a specific entry |

### Settings

App-wide, platform-admin-editable behavior toggles. `GET` is public — a frontend needs to know
whether verification/MFA are required before a user is even logged in. The response also carries
`signUpOpen` (`true` while the platform `signUp` feature switch is on) so the
sign-up page can hide itself.

| Method | Route | Permission | Description |
|---|---|---|---|
| GET | `/settings` | Public | Get app-wide behavior settings + `signUpOpen`, `mfaResetByEmail`, `phoneLogin` |
| PUT | `/settings` | platform-admin only (handler-gated) | Update app-wide behavior settings — cannot touch the feature switches |

### Integrations

App-wide, platform-admin-only third-party provider registry — gated in-handler by
`!caller.IsPlatformAdmin`, not a `PermissionCatalog` policy, since these rows carry live
credentials for the whole app.

| Method | Route | Permission | Description |
|---|---|---|---|
| GET | `/integrations` | platform-admin only (handler-gated) | List all app-wide integrations |
| PUT | `/integrations/{id}` | platform-admin only (handler-gated) | Update an integration's config |
| POST | `/integrations/{id}/icon` | platform-admin only (handler-gated) | Upload an integration's icon |
| DELETE | `/integrations/{id}/icon` | platform-admin only (handler-gated) | Delete an integration's icon |
| POST | `/integrations/{id}/send-test-email` | platform-admin only (handler-gated) | Send a test email through an email integration — 403 `Feature.Disabled` while email is inactive |

### Platform

Platform-operator endpoints — every one is gated in-handler by `caller.IsPlatformAdmin`
(`User.IsPlatformAdmin`, never a role level or a `PermissionCatalog` policy).

| Method | Route | Permission | Description |
|---|---|---|---|
| POST | `/platform/sessions/revoke-all` | platform-admin only (handler-gated, rate-limited) | Emergency: revoke **every** session at once — see below |
| GET | `/platform/features` | platform-admin only (handler-gated) | Every feature with its platform switch |
| PUT | `/platform/features/{key}` | platform-admin only (handler-gated) | Switch a feature on or off for the whole platform (`{ "enabled": bool }`) |
| GET | `/platform/workspaces/{workspaceId}/features` | platform-admin only (handler-gated) | Every feature with the organisation switch |
| PUT | `/platform/workspaces/{workspaceId}/features/{key}` | platform-admin only (handler-gated) | Switch a feature on or off for one organisation |
| GET | `/platform/setup` | platform-admin only (handler-gated) | First-run setup status |
| POST | `/platform/setup/complete` | platform-admin only (handler-gated) | Finish the first-run setup (idempotent) |
| GET | `/workspaces/{workspaceId}/members/{userId}/features` | workspace admin or platform admin | A member's features; `available` is false where a higher level switched it off |
| PUT | `/workspaces/{workspaceId}/members/{userId}/features/{key}` | workspace admin or platform admin | Switch a feature on or off for one member (409 `Feature.NotAvailable` when a higher level has it off) |

**`POST /platform/sessions/revoke-all`** — the S0 kill-switch. Body `{ "password": "…", "code": null }`
(`code` is required only when the caller has MFA enabled — accepts a TOTP, one-time, or recovery
code). It re-authenticates the caller, then in order: stores `AppSettings.TokensValidAfter = now`,
revokes every refresh-token row in one set-based update, issues the caller a fresh access/refresh
pair (returned exactly like login — access token in the body, refresh token in the cookie), refreshes
the in-memory cutoff cache, broadcasts `session.revoked` to every open SignalR connection (and
aborts them), and writes an `AllSessionsRevoked` activity-log row with the revoked-token count.
Errors: 401 `Auth.InvalidCredentials` (bad/missing password or MFA code), 403 `Auth.Forbidden`
(non-platform caller).

**Organisation kinds and sign-up** — every organisation (`Workspace`) has a `Kind`: `Personal` (created by
public sign-up) or `Managed` (created by the platform admin for a client), fixed at creation with no
update path. There is no installation mode; what a deployment offers is decided by feature switches
(see the feature registry): `signUp` gates `POST /auth/register` (403 `Auth.SignUpClosed` while off),
`workspaceCreation` gates self-service `POST /workspaces` (403 `Feature.Disabled` while off; a platform
admin always may and creates Managed organisations). Switching a feature off never moves, hides or
deletes any data.

Branding and settings (Phase 11): `Workspace` carries `DisplayName`, `LogoUrl`, `TimeZone` (IANA id) and `Currency`
(ISO 4217), all null until set (migration `AddWorkspaceBranding`). `GET`/`PUT /workspaces/mine/settings` and
`POST`/`DELETE /workspaces/mine/logo` act on the caller's session workspace and need a workspace admin (platform
admin, an Admin-level member, or the acting Admin role of a support session; others get 403 `Workspace.NotAdmin`).
`PUT` replaces all three values (blank clears; the validator checks the time zone against the runtime's zone list and
the currency shape). The logo reuses `IImageProcessor` and `IFileStorageService`; a rejected image keeps the old logo,
and the old file is deleted only after the new one is stored. Changes are activity-logged (`SettingsChanged`,
`LogoChanged`, `LogoRemoved`; an identical save logs nothing). Every member sees the branding through
`GET /auth/my-workspaces` and `GET /workspaces` (`displayName`, `logoUrl`, `timeZone`, `currency`). `Name` is still
changed through `PUT /workspaces/{id}`. Timestamps stay UTC; the time zone is a display default for clients. Per-workspace
policy toggles stay out of scope (decision 18).

Direct suspension (Phase 17): `POST /workspaces/{id}/suspend` / `reactivate` (platform admin only) set
`Workspace.IsSuspended`, a flag separate from `IsActive` (which only the user-deactivation cascade writes), so
reactivating a user never lifts a suspension and suspending never touches a user row. A suspended workspace is
refused like an inactive one: members get 401 `Auth.WorkspaceAccessRevoked` on their next request, sign-in,
refresh and switch skip it (403 `Auth.WorkspaceDeactivated` / `Auth.NoUsableWorkspace` when nowhere is left),
and accepting an invite into it is 403 `Workspace.Suspended`. Data stays intact; reactivation restores access
immediately. A platform admin cannot suspend the workspace they are working in (409 `Workspace.CannotSuspendOwn`).

Two platform-admin safeguards ride along with it:

- **Last platform admin** — `PlatformAdminLastOneRule` refuses to deactivate, delete, or otherwise
  remove the last active, non-deleted `IsPlatformAdmin` user (`409 PlatformAdmin.LastOne`), applied
  in `UpdateUser`, `DeleteUser`, and `DeactivateAccount`. With two or more platform admins one can
  still be removed.
- **Platform-admin account protection** — `UserScopeAuthorizer` returns 403
  `Users.TargetIsPlatformAdmin` when a non-platform caller targets a platform-admin account on any
  identity write (update, delete, restore, reset password, avatar). A platform admin may manage
  another platform admin; the last-admin rule still applies.

### Platform

Platform-operator endpoints — every one is gated in-handler by `caller.IsPlatformAdmin`
(`User.IsPlatformAdmin`, never a role level or a `PermissionCatalog` policy).

| Method | Route | Permission | Description |
|---|---|---|---|
| POST | `/platform/sessions/revoke-all` | platform-admin only (handler-gated, rate-limited) | Emergency: revoke **every** session at once — see below |

**`POST /platform/sessions/revoke-all`** — the S0 kill-switch. Body `{ "password": "…", "code": null }`
(`code` is required only when the caller has MFA enabled — accepts a TOTP, one-time, or recovery
code). It re-authenticates the caller, then in order: stores `AppSettings.TokensValidAfter = now`,
revokes every refresh-token row in one set-based update, issues the caller a fresh access/refresh
pair (returned exactly like login — access token in the body, refresh token in the cookie), drops
the in-memory cutoff cache, broadcasts `session.revoked` to every open SignalR connection (and
aborts them), and writes an `AllSessionsRevoked` activity-log row with the revoked-token count.
Errors: 401 `Auth.InvalidCredentials` (bad/missing password or MFA code), 403 `Auth.Forbidden`
(non-platform caller).

Two platform-admin safeguards ride along with it:

- **Last platform admin** — `PlatformAdminLastOneRule` refuses to deactivate, delete, or otherwise
  remove the last active, non-deleted `IsPlatformAdmin` user (`409 PlatformAdmin.LastOne`), applied
  in `UpdateUser`, `DeleteUser`, and `DeactivateAccount`. With two or more platform admins one can
  still be removed.
- **Platform-admin account protection** — `UserScopeAuthorizer` returns 403
  `Users.TargetIsPlatformAdmin` when a non-platform caller targets a platform-admin account on any
  identity write (update, delete, restore, reset password, avatar). A platform admin may manage
  another platform admin; the last-admin rule still applies.

### Jobs

Background jobs engine API — every action is gated in-handler by `caller.IsPlatformAdmin` (403
`Jobs.SuperAdminOnly` otherwise; the error code is kept stable so the client page ports
unchanged). Schedules live in the `JobDefinitions` table, not in `appsettings.json`. Run events stream over the
`JobsHub` SignalR hub at `/api/v1/hubs/jobs` (see "Background jobs engine" below).

| Method | Route | Permission | Description |
|---|---|---|---|
| GET | `/jobs` | platform-admin only (handler-gated) | All jobs with schedule description, next run, latest run and counters; optional `from`/`to` window |
| GET | `/jobs/{key}` | platform-admin only (handler-gated) | One job: schedule, next 5 occurrences, retention, average duration, last success/failure |
| PUT | `/jobs/{key}/schedule` | platform-admin only (handler-gated) | Change cron (5 or 6 fields), time zone, enabled flag, log retention days (1–365) and per-run log cap (1,000–200,000); re-syncs Hangfire |
| POST | `/jobs/cron/describe` | platform-admin only (handler-gated) | Validate a cron expression + time zone; returns description and next occurrences (invalid input is data, not an error) |
| GET | `/jobs/{key}/runs` | platform-admin only (handler-gated) | Paged run history (`page`, `pageSize` ≤ 100, `status`, `from`, `to`) |
| GET | `/jobs/runs/{runId}` | platform-admin only (handler-gated) | One run with its job key and name |
| GET | `/jobs/runs/{runId}/logs` | platform-admin only (handler-gated) | Cursor-paged log lines (`afterSequence`, `take` ≤ 2000, `minLevel`) |
| GET | `/jobs/runs/{runId}/logs/export` | platform-admin only (handler-gated) | Run logs as a `text/plain` file download |
| POST | `/jobs/{key}/trigger` | platform-admin only (handler-gated) | Queue a manual run (works while the job is disabled); returns `{ runId }` |

#### Outbound webhooks (Phase 14)

- **What**: a workspace admin registers HTTPS endpoints that receive HMAC-signed events (`user.created`, `user.updated`,
  `user.deleted`, `user.restored`, `invite.accepted`, `member.removed`, `member.left`, `member.role_changed`,
  `workspace.renamed`, `workspace.suspended`, `workspace.reactivated`; catalog at `GET /workspaces/{id}/webhooks/event-types`).
  Events come from the same places that write the activity log; a failing webhook never fails the business action.
- **Delivery**: each event becomes a `WebhookDelivery` row (the outbox) plus a Hangfire job; the tracked `WebhookDeliveryDispatch`
  job (id `…1930`, every minute) re-sends what is due. Backoff 1 min, 5 min, 30 min, 2 h, 6 h, then dead-letter; 10 dead letters in a row
  auto-disable the endpoint. Every attempt is logged (status, duration, error, capped response snippet) and listed by
  `GET .../webhooks/{id}/deliveries`.
- **Signature**: headers `X-Webhook-Timestamp`, `X-Webhook-Signature: v1=<hex>` (HMAC-SHA256 over `"{timestamp}.{body}"`),
  `X-Webhook-Event`, `X-Webhook-Delivery`. Reject timestamps older than about 5 minutes.
- **Secret**: `whsec_…`, Data Protection encrypted, shown once by create and rotate-secret, never returned again (only a hint).
- **SSRF**: https required (http only with `Webhooks:AllowInsecureHttp`, on in Development); private, loopback, link-local,
  metadata, CGNAT and other reserved addresses refused at configure time AND at send time (the sender connects to the validated IP,
  so DNS rebinding cannot swap it); no redirects, no proxy, 10 s timeout.
- **Limits**: 10 endpoints per workspace, 1000 pending deliveries per endpoint, 64 KiB payload, 5 test events per minute.
  All keys are under `Webhooks:*` in `appsettings.json`.
- **Client**: "Webhooks" section of the manage-workspace drawer (create with one-time secret, edit, enable/disable, test, rotate,
  delete, delivery log).

#### Phone confirmation by SMS (Phase 6)

- **What**: a phone number can be confirmed with an SMS code. `POST /account/phone-numbers/{id}/send-code` texts a 6-digit code
  (stored hashed, valid 10 minutes, SMS cooldown and hourly cap from the `twilio` integration limits, a new code retires the
  open ones); `POST /account/phone-numbers/{id}/confirm { code }` checks it (constant-time, the code burns after 5 wrong guesses,
  every failure is 401 `Phone.InvalidCode`). Both are rate-limited and refused 403 `Feature.Disabled` while the SMS service is
  inactive (the Logging provider never sends).
- **MFA**: SMS and WhatsApp MFA use only the oldest confirmed number (409 `Mfa.PhoneNotConfirmed` otherwise). While one of them is
  on, that number cannot be changed or removed (409 `PhoneNumber.LockedByMfa`); editing a number's digits clears its confirmation.
  The migration `AddPhoneVerification` starts the oldest number of users who already had SMS or WhatsApp MFA on as confirmed.
- **Sender**: `TwilioSmsSender` is hardened like the WhatsApp one: E.164 addressing, 30 s timeout, `SmsSendException` with
  `IsTransient`, Twilio error classification, masked numbers and no secrets in logs.
- **Sign in by phone**: a CONFIRMED number is a login identifier (`POST /auth/login` `{ "identifier": "+961 3 123 456", "password": "..." }`).
  The number is stored in E.164 form (`NormalizedNumber`) and is unique among confirmed numbers across accounts (partial unique
  index); confirming a number another account already confirmed is 409 `Phone.AlreadyConfirmedByAnotherAccount`, checked only after
  the right code. Only the international form matches (leading `+`, or `00` when no such username exists). The password is still
  required, MFA, lockout and rate limits are the login ones, and every failure is the same generic 401. Switched by the platform
  feature `phoneLogin` (default on, echoed in `GET /settings`); not tied to the SMS service. Changing the number or deleting the
  account clears the confirmation. The migration `AddPhoneLogin` resolves existing duplicate confirmations (oldest wins, a number
  used by SMS/WhatsApp MFA wins first, losers unconfirmed and logged `PhoneUnconfirmed`). The MFA number lock is unchanged.
  Full write-up: `auth.md`.
- **Not built**: the `twilio` test-send endpoint, and a real Twilio round trip (no credentials; tests use fakes).
- **Client**: Confirm action and "Confirmed" tag on the phone numbers list in account settings; a coming-soon badge and no request
  while the SMS capability is off.

#### WhatsApp notification outbox (Phase 10)

- **What**: `POST /notifications/send` with the WhatsApp flag (`channels` + 8) also sends each recipient's notification on WhatsApp.
  The in-app inbox is unchanged. The channel is refused with 403 `Feature.Disabled` while the WhatsApp service is not active
  (`SendNotificationCommand` implements `ICapabilityRequest`: `Capability.NotificationWhatsApp`; the MFA-WhatsApp switch does not affect it).
- **Recipients and numbers**: each recipient's first (oldest) saved phone number, normalised to E.164 (`WhatsAppAddress`: spaces, dashes and
  brackets removed, `00` becomes `+`, a separate dial code is joined, the national trunk zero is dropped). A recipient without a number, or
  with one that cannot be made E.164 (no country information), is skipped and counted in the log; a country is never guessed.
- **Templates**: one per `NotificationType` with `{title}`, `{body}`, `{link}`, `{type}` placeholders (single-pass substitution, cut to 1500
  characters); override a type with `NotificationOutbox:WhatsAppTemplates:<Type>`.
- **Outbox**: one `NotificationOutboxMessage` row per recipient (table `NotificationOutboxMessages`, migration `AddNotificationOutbox`), saved in
  the same transaction as the notification. States: `Pending` to `Sent` or `DeadLetter`. An immediate Hangfire job (`NotificationOutboxJobs`)
  sends right away; the tracked `NotificationOutboxDispatch` job (id `…1940`, every minute) sends what is due, retries and purges. Each message
  is claimed with a short lease (`ClaimLeaseSeconds`) first, so two workers never send it twice.
- **Retry and dead-letter**: a failure that a later attempt may fix (rate limit, Twilio 5xx, network, timeout, rejected credentials, service switched
  off, unexpected error) stays `Pending` with backoff 1 min, 5 min, 30 min, 2 h, 6 h; a failure no retry can fix (invalid or unreachable
  recipient, recipient not in the sandbox, outside the 24-hour window, opted out), a message whose notification was deleted or expired, or the
  last allowed attempt (`MaxAttempts`, default 5) ends as `DeadLetter` with `LastErrorCode` and a sanitised `LastError`. Finished rows are kept
  `RetentionDays` (30) and then purged by the job. There is no admin view or API for the outbox yet: the job's run log shows the counts and the
  table holds the records.
- **Twilio sender** (`TwilioWhatsAppSender`, `WhatsApp:Provider="Twilio"`, the shared `twilio` row): `whatsapp:` + E.164 on both numbers, a 30 s
  timeout, failures thrown as `WhatsAppSendException` (`IsTransient`, `HttpStatus`, `ProviderCode`) classified by `TwilioErrorClassifier`. Logs carry
  the Twilio error code and a masked number only: never the credentials, the message text or Twilio's raw response.
- **Config** (`NotificationOutbox:*`): `MaxAttempts` 5, `DispatchBatchSize` 100, `ClaimLeaseSeconds` 120, `RetentionDays` 30, `WhatsAppTemplates` {}.
- **Not done**: real sends against the Twilio WhatsApp sandbox need real credentials and were not run (the sender is tested with a fake HTTP handler);
  WhatsApp template messages (needed outside the 24-hour window) are not supported; Email and SMS notification channels are still stored only.

#### Background jobs engine

- **Entities** (`Core.Domain/Jobs/`): `JobDefinition` (key, name, cron, `TimeZoneId`, `IsEnabled`, `LogRetentionDays`,
  `MaxLogLinesPerRun`), `JobRun` (status Scheduled/Running/Succeeded/Failed, progress, `TriggeredBy`), `JobRunLog`
  (sequenced lines with level, source, JSON data, exception). Definitions are seeded with stable ids by
  `JobDefinitionConfiguration` (`HasData`).
- **Execution**: Hangfire (`Hangfire.PostgreSql`, schema `hangfire` in CoreDb, server started in `Core.Api`) runs the
  methods of `StarterRecurringJobs`; each wraps a MediatR command in `IJobRunner` (`TrackedJobExecutor`), which creates or
  continues the `JobRun`, buffers log lines through `IJobExecutionContextAccessor.Current` (`Log`, `ReportProgress`) and
  flushes them with short-lived contexts from `IDbContextFactory<CoreDbContext>`. At startup `SyncJobSchedulesAsync`
  (`Core.Api/Jobs/JobsHosting.cs`) turns the enabled definitions into Hangfire recurring jobs; `PUT .../schedule` re-syncs.
- **Sample jobs**: `JobRunLogRetention` (id `…1903`, daily 02:00 UTC, deletes logs older than each definition's retention)
  and `SampleHeartbeat` (id `…1920`, hourly, writes a few log lines and progress steps). `MfaResetCompletion` (id `…1950`, every minute) applies self-service MFA resets whose delay has passed. `WebhookDeliveryDispatch` (id `…1930`,
  every minute) retries due webhook deliveries (Phase 14). `NotificationOutboxDispatch` (id `…1940`, every minute) sends due WhatsApp
  outbox messages (Phase 10).
- **Adding a job**: a command + handler that logs through `IJobExecutionContextAccessor`, a method on `StarterRecurringJobs`,
  a case in `HangfireJobScheduler` (manual + recurring + `IsKnownKey`), and a seeded `JobDefinition` row (migration).
- **Real time**: `JobsHub` (`/api/v1/hubs/jobs`, JWT via `access_token` query string, platform admin only) — clients call
  `JoinJobs()`, `JoinRun(runId)`, `LeaveRun(runId)` and receive `job.run.status`, `job.run.progress` and `job.run.logs`.
  `SignalRJobRunEventPublisher` overrides Infrastructure's `NullJobRunEventPublisher` and formats timestamps like the REST API.

### System

| Method | Route | Auth | Description |
|---|---|---|---|
| GET | `/health` | Public | Liveness probe — is the process running? |
| GET | `/health/ready` | Public | Readiness probe — can the API reach PostgreSQL? |
| GET | `/openapi/v1.json` | Development + Staging | OpenAPI spec, generated automatically from every controller |
| GET | `/swagger` | Development, or `Swagger:Enabled=true` | Swagger UI — browsable spec with a bearer-token "Authorize" button for trying out protected/feature endpoints |

### Response Shape

All endpoints use a consistent envelope:

```json
// Success
{
  "status": true,
  "message": "Operation completed successfully",
  "payload": { ... },
  "error": null,
  "errors": null
}

// Error
{
  "status": false,
  "message": "Email is already registered.",
  "payload": null,
  "error": { "code": "User.EmailTaken", "message": "...", "type": 3 },
  "errors": null
}

// Validation error (422)
{
  "status": false,
  "message": "Validation failed.",
  "errors": {
    "email": ["Must be a valid email address."],
    "password": ["Must be at least 12 characters.", "Must contain an uppercase letter."]
  }
}
```

---

## Middleware Pipeline

Request flows through the pipeline in this exact order (defined in `Program.cs`):

```
Incoming request
  │
  ▼
ExceptionHandler         — catches unhandled exceptions → 500 ProblemDetails
  ▼
SecurityHeadersMiddleware — adds X-Content-Type-Options, X-Frame-Options, Referrer-Policy
  ▼
CORS                     — sets Access-Control-Allow-* headers
  ▼
RateLimiter              — enforces fixed-window on "auth" policy
  ▼
CorrelationIdMiddleware  — reads/generates X-Correlation-Id, pushes to Serilog context
  ▼
SerilogRequestLogging    — structured HTTP log line (method, path, status, elapsed)
  ▼
StatusCodePages          — adds body for bare status codes (404 etc.)
  ▼
HttpsRedirection         — redirects HTTP → HTTPS
  ▼
Authentication           — validates JWT; populates ClaimsPrincipal
  ▼
UserContextEnrichmentMiddleware — pushes UserId + WorkspaceId from JWT into Serilog context
  ▼
Authorization            — checks permission policies on [Authorize] attributes
  ▼
MapControllers           — routes to controller action
  ▼
Response
```

`UseLocalUploads` (`Core.Api/Spa/LocalUploadsHosting.cs`, right after the client static files) serves the files the `Local` storage provider writes, at `FileStorage:Local:BaseUrl`, only while `FileStorage:Provider` is `Local`.

SignalR's `NotificationHub` is mapped separately at `/api/v1/hubs/notifications` (`NotificationHub.Path`, right after `MapControllers`). It authenticates the same JWT bearer token (read from the `access_token` query string for WebSocket upgrades) and resolves the connected user via a custom `IUserIdProvider` (`ClaimsUserIdProvider`) that reads the JWT `sub` claim, so `SignalRNotificationPusher` can push directly to the correct user's connection group. `JobsHub` is mapped the same way at `/api/v1/hubs/jobs` (`JobsHub.Path`; the `access_token` query-string hook covers both hub paths).

---

## Logging & Observability

### Serilog

Every log line carries:
- `{Timestamp}` — millisecond precision
- `{Level}` — 3-char abbreviation (INF, WRN, ERR)
- `{SourceContext}` — the class that logged
- `{CorrelationId}` — per-request ID threaded from `X-Correlation-Id` header
- `{Message}` — structured message (JSON-safe via `:lj`)
- `{Exception}` — full stack trace when present

Output goes to **console** (development) and a **daily rolling file** (`Logs/log-YYYYMMDD.txt`).

Log levels by namespace:

| Namespace | Level | Reason |
|---|---|---|
| Default | Information | App-level events |
| `Microsoft`, `System` | Warning | Suppress framework noise |
| `Microsoft.EntityFrameworkCore.Database.Command` | Warning | Suppress SQL noise in dev |

### Correlation IDs

`CorrelationIdMiddleware`:
1. Reads `X-Correlation-Id` from the incoming request (if present)
2. Generates a new UUID v4 if the header is missing
3. Stores in `HttpContext.Items["CorrelationId"]`
4. Pushes to `Serilog.Context.LogContext`
5. Writes back to the response header

Clients can pass their own correlation ID for distributed tracing across services.

### User Context Enrichment

`UserContextEnrichmentMiddleware` runs after JWT authentication:
- Pushes `UserId` and `WorkspaceId` from JWT claims into `Serilog.Context.LogContext`
- Every log line after authentication carries the actor's identity automatically

---

## File Storage

### Configuration

```json
"FileStorage": {
  "Provider": "Local",
  "Local": {
    "BasePath": "wwwroot/uploads/avatars",
    "BaseUrl": "/uploads/avatars"
  }
}
```

Set `Provider` to `"Local"` (default) or `"Cloudflare"`. DI wires the correct `IFileStorageService` implementation at startup — no code changes needed. Cloudflare credentials never go in `appsettings.json` — see below.

### Image Processing Pipeline

Handled by `ImageProcessor` (SkiaSharp, MIT):
1. Validate MIME type against `ImageProcessing:AllowedMimeTypes` (jpeg, png, webp, gif)
2. Validate file size ≤ `ImageProcessing:MaxFileSizeBytes` (default 5 MB)
3. Reject images over `ImageProcessing:MaxSourcePixels` (default 40 000 000 px) — the encoded
   dimensions are read from the codec header before any pixel decoding, so decompression
   bombs are refused without allocating pixel memory
4. Resize to fit within `MaxWidthPx` × `MaxHeightPx` (default 400×400) — aspect ratio preserved
5. Re-encode as **WebP** at `WebPQuality` (default 85) — drops all EXIF/ICC/XMP metadata;
   EXIF orientation is *not* applied (pixels are stored exactly as decoded)
6. Hand off to `IFileStorageService` for storage

### Local Storage

Files are saved under `FileStorage:Local:BasePath` (`wwwroot/uploads/avatars/` by default). They are served back at `FileStorage:Local:BaseUrl` (`/uploads/avatars/<name>.webp`) by a dedicated `PhysicalFileProvider` over exactly `BasePath` (it need not live under `wwwroot`): `.webp` only (`image/webp`), flat generated file names only, no directory browsing, `X-Content-Type-Options: nosniff`, `Cache-Control: public, max-age=86400`; anything else (other extensions, sub-folders, `..`) is 404. The client static files still hide `wwwroot/uploads`, so nothing else under it is reachable.

Deleting is ownership-checked in both providers: the URL must be under the provider's own base URL (`Local:BaseUrl` / R2 `publicBaseUrl`) and name a single `[A-Za-z0-9_-]+.webp` file (Local also verifies the path stays inside `BasePath`); otherwise a warning is logged and nothing is deleted. `CloudflareFileStorageService` disposes its S3 client after each call.

### Cloudflare R2

`CloudflareFileStorageService` stores files in a Cloudflare R2 bucket through R2's S3-compatible API (AWS S3 SDK). Its credentials are read at call time from the `cloudflare-storage` `AppIntegration` row (seeded by a migration, edited by a platform admin through `PUT /api/v1/integrations/{id}`), never from config:

- `SettingsJson`: `accountId`, `bucketName`, `accessKeyId`, `publicBaseUrl` (the bucket's r2.dev URL for testing, or a custom domain connected to the bucket).
- `SecretEncrypted`: the R2 secret access key, encrypted with ASP.NET Data Protection.

Switch `FileStorage:Provider` to `"Cloudflare"` once the integration row is filled in and enabled. Rolling it out on real infrastructure is Plan.md Phase 4.

---

## Activity Logging & Audit Trail

### AuditableEntity (automatic, EF interceptor)

Every entity that extends `AuditableEntity` gets four fields auto-populated:

```csharp
CreatedAt  // DateTimeOffset — set once on INSERT
CreatedBy  // string? — user ID from JWT, set once on INSERT
UpdatedAt  // DateTimeOffset? — updated on every UPDATE
UpdatedBy  // string? — user ID from JWT, updated on every UPDATE
```

You never set these manually. `AuditableEntityInterceptor` intercepts `SaveChangesAsync` and populates them.

### ActivityLog (explicit, per-operation)

For business events (user created, role changed, etc.) call `IActivityLogService` in your command handler:

```csharp
await _activityLog.LogAsync(
    action: "User.Created",
    entityType: "User",
    entityId: user.Id,
    performedBy: callerId,
    metadata: new { email = user.Email }
);
```

The `ActivityLog` entity records:
- `Action` — what happened
- `EntityType` / `EntityId` — what it happened to
- `PerformedBy` — who did it
- `IpAddress` — client IP
- `UserAgent` — client user agent
- `Metadata` — JSON blob of additional context
- `CreatedAt` — when it happened

Query via `/api/v1/activity`, `/api/v1/activity/users/{id}`, or `/api/v1/activity/entities/{type}/{id}`.

---

## Health Checks

| Endpoint | Tags | What it checks | Use for |
|---|---|---|---|
| `GET /health` | (none) | Process is alive | Kubernetes liveness probe |
| `GET /health/ready` | `ready` | Process alive + PostgreSQL reachable | Kubernetes readiness probe; load balancer health check |

Returns `200 OK` when healthy/degraded, `503 Service Unavailable` when unhealthy.

---

## Docker

### Dockerfile (multi-stage)

**Stage 1 — build** (`mcr.microsoft.com/dotnet/sdk:11.0`, ~800 MB, discarded after build):
1. Copy only `.csproj` files → `dotnet restore` (layer cached until a csproj changes)
2. Copy source → `dotnet publish -c Release`

**Stage 2 — runtime** (`mcr.microsoft.com/dotnet/aspnet:11.0`, ~250 MB):
1. Create non-root `appuser` — never run as root
2. Copy published output from Stage 1
3. Create `wwwroot/uploads/avatars` with correct ownership
4. Listen on port 8080 (no root needed; reverse proxy terminates TLS)
5. `ENTRYPOINT ["dotnet", "Core.Api.dll"]`

Build and run manually:

```bash
# Build the image
docker build -t backend-starter .

# Run with environment overrides
docker run -p 5000:8080 \
  -e ConnectionStrings__CoreDb="Host=host.docker.internal;..." \
  -e Jwt__Key="your-32-char-secret" \
  backend-starter
```

### docker-compose.yml (local development)

Starts the full stack with a single command:

```bash
docker compose up --build
```

| Service | Host port | Container port | Image |
|---|---|---|---|
| `api` | 5000 | 8080 | Built from `Dockerfile` |
| `db` | 5432 | 5432 | `postgres:17-alpine` |

The compose file sets all required environment variables (connection string, JWT key, CORS origins, file storage). The `pgdata` named volume persists database data across container restarts.

```bash
# Stop and remove containers (data preserved)
docker compose down

# Stop and wipe the database volume
docker compose down -v

# View logs
docker compose logs -f api
```

### Staging stack (`deploy/staging/`)

`deploy/staging/docker-compose.staging.yml` runs PostgreSQL, a one-shot **migrator** (the
Dockerfile's `migrator` target — an EF Core migration bundle; the API never migrates on startup),
the API (`ASPNETCORE_ENVIRONMENT=Staging`, `ForwardedHeaders__Enabled=true`) and Caddy for
automatic TLS. Only Caddy publishes ports. `.github/workflows/deploy-staging.yml` builds both
images to GHCR and deploys over SSH on every push to `stage` — **off until the repository
variable `STAGING_DEPLOY_ENABLED` is `true`**. Server setup, secrets and operations:
[`deploy/staging/README.md`](deploy/staging/README.md). For client developers:
[`docs/frontend-integration.md`](docs/frontend-integration.md).

```bash
docker build --target migrator -t backend-starter-migrator .        # migration bundle image
docker run --rm backend-starter-migrator --connection "Host=…;Database=…;Username=…;Password=…"
```

---

## Media uploads

`POST /api/v1/media/uploads` returns a presigned R2 `PUT`; after uploading, the client calls
`POST /api/v1/media/{id}/uploaded`. Images only, and only with `FileStorage:Provider=Cloudflare`. The content is not
processed or inspected. Full rules and limits: [`CLAUDE.md`](CLAUDE.md) → "Media uploads".

---

## Domain event outbox

A command handler adds an `OutboxEvent` in the same `SaveChanges` as its change; the per-minute job
`DomainOutboxDispatch` runs the `IOutboxEventHandler` registered for its type, with retries and a dead letter.
Delivery is at least once, so handlers must be idempotent. Full rules: [`CLAUDE.md`](CLAUDE.md) → "Domain outbox".

---

## CI/CD Pipelines

### ci.yml — Continuous Integration

**Triggers:** Push to `main` or `stage`, PRs targeting either branch.

**Steps:**
1. Checkout (`actions/checkout@v4`)
2. Setup .NET 10 SDK (`actions/setup-dotnet@v4`)
3. `dotnet restore`
4. `dotnet build -c Release --no-restore`
5. `dotnet test -c Release --no-build` (with `TESTCONTAINERS_RYUK_DISABLED=false`)

Runs on `ubuntu-latest` — Docker must be available for Testcontainers to spin up PostgreSQL. Do **not** add a `services: postgres:` block — Testcontainers manages its own container lifecycle.

### security.yml — Weekly CVE Scan

**Triggers:** Every Monday at 08:00 UTC; also manually via `workflow_dispatch`.

**Steps:**
1. Checkout + setup .NET 10
2. `dotnet restore`
3. `dotnet list package --vulnerable --include-transitive` ← **blocking** — fails the job if any CVEs found
4. `dotnet list package --outdated` ← **informational** (`continue-on-error: true`)

Review the scan output weekly in the GitHub Actions tab. Patch any flagged packages immediately.

---

## Prerequisites

| Requirement | Version | Notes |
|---|---|---|
| .NET SDK | 11.0+ | [dotnet.microsoft.com](https://dotnet.microsoft.com/download) |
| PostgreSQL | 14+ | Local install, or use docker-compose |
| Docker | 24+ | Required for docker-compose and integration tests |
| EF Core CLI | Latest | `dotnet tool install -g dotnet-ef` |

---

## Running Locally (Development)

### Option A — run-starter.bat (Windows, full demo stack)

With the sibling `react-admin-starter` repo checked out next to this one:

```bat
run-starter.bat
```

Starts the starter's own Postgres container (`starter-postgres-demo` on **localhost:5440** — deliberately not 5432), applies migrations, runs the API on `https://localhost:7025`, and the frontend on `http://localhost:5173`. Anything already running is reused. Stop the API/frontend by closing their windows; `docker stop starter-postgres-demo` stops the database.

### Option B — docker compose (API + PostgreSQL containers)

```bash
git clone https://github.com/yasserbraidy/dotnet-backend-starter.git
cd dotnet-backend-starter
docker compose up --build

# API is available at http://localhost:5000
# Swagger UI:    http://localhost:5000/swagger
# OpenAPI spec:  http://localhost:5000/openapi/v1.json
# Health check:  http://localhost:5000/health
```

### Option C — local PostgreSQL + dotnet run

**1. Create the database**
```sql
CREATE DATABASE "starter-db";
```

**2. Point `ConnectionStrings:CoreDb` at it** (`Core.Api/appsettings.json` ships with
`Host=localhost;Port=5432;Database=starter-db;Username=postgres;Password=123` — adjust to your install, or set `ConnectionStrings__CoreDb`).

**3. Apply migrations**
```bash
dotnet ef database update \
  --project Core.Infrastructure \
  --startup-project Core.Api
```

**4. Start the API**
```bash
dotnet run --project Core.Api
# https profile (default): https://localhost:7025 + http://localhost:5120
# OpenAPI: https://localhost:7025/openapi/v1.json
# Swagger: https://localhost:7025/swagger
```

### First request — sign in as the platform admin

In **Development** the API seeds a platform admin at startup (only while none exists):
`admin@example.com` / `Admin@1234`.

```bash
curl -k -X POST https://localhost:7025/api/v1/auth/login \
  -H "Content-Type: application/json" \
  -d '{"email":"admin@example.com","password":"Admin@1234"}'
# (port 5000 instead of 7025 when running through docker compose)
```

#### Usernames

Usernames are unique across the whole installation, case-insensitively, and can be used to sign in.

- Allowed: letters, digits, `.`, `_`, `-`; 3 to 50 characters; no `@`, no spaces. Stored as typed, compared lower-cased and trimmed (`Users.UsernameNormalized`, behind a unique partial index over non-deleted rows). The format applies on write; existing values are never rewritten.
- Reserved names (`admin`, `root`, `support`, `owner`, … — `UsernameRules.Reserved`) can only be created or set by a platform admin; others get 422 `Username.Reserved`. A bad format is 422 `Username.Invalid`.
- Writers: `register` (optional `username`), `CreateUser` (optional `username`), `UpdateUser` (`username`), `credentials/initial` (`newUsername`). Setting your own current value is never a conflict.
- Taken: 409 `Username.Taken` with up to three free alternatives, e.g. `{"message":"This username is taken. Try: maria.k2, maria.k7, maria.k3."}`. There is deliberately no availability endpoint. A deleted user frees their name; restoring a user whose name was taken meanwhile is refused with 409 `Username.Taken`.
- Sign-in: `POST /auth/login` `{ "identifier": "maria.k", "password": "…" }` (or the legacy `{ "email": … }`). An identifier containing `@` is looked up as an email, anything else as a username. Every failure is the same generic 401 `Auth.InvalidCredentials`.
- Email stays required everywhere (making it optional is a separate slice).

Outside Development these well-known credentials are never used: set `Seed__AdminEmail` and
`Seed__AdminPassword`, or seeding is skipped (with a warning in the log).

The seeded admin is flagged `MustChangeCredentials`, so this login only unlocks
`POST /api/v1/account/credentials/initial` (plus refresh/logout) — every other call answers
403 until a new email **and** a new password are submitted there in one request.

`POST /api/v1/auth/register` creates an ordinary user with their own "Personal" workspace
(`Workspace.Kind = Personal`; they are its Admin); platform-admin powers come only from
`User.IsPlatformAdmin`. Registration is refused with 403 `Auth.SignUpClosed` while the
`signUp` feature switch is off — see the Platform section above.

---

## Configuration Reference

All configuration lives in `Core.Api/appsettings.json`. Override any key with environment variables using `__` as the section separator (e.g., `ConnectionStrings__CoreDb`).

```jsonc
{
  // Serilog structured logging
  "Serilog": {
    "MinimumLevel": {
      "Default": "Information",
      "Override": { "Microsoft": "Warning", "System": "Warning" }
    },
    "WriteTo": [
      { "Name": "Console" },
      { "Name": "File", "Args": { "path": "Logs/log.txt", "rollingInterval": "Day" } }
    ]
  },

  // PostgreSQL connection string
  "ConnectionStrings": {
    "CoreDb": "Host=localhost;Port=5432;Database=starter-db;Username=postgres;Password=..."
  },

  // JWT — no key ships here; set Jwt__Key (≥ 32 bytes, e.g. 'openssl rand -base64 48')
  // outside Development, where the dev-only key in appsettings.Development.json applies.
  // The app refuses to start on a missing/short/placeholder key.
  "Jwt": {
    "Key": "",
    "Issuer": "Core.Api",
    "Audience": "Core.Api",
    "ExpiresInMinutes": 15
  },

  // CORS — add your frontend URLs
  "Cors": {
    "AllowedOrigins": ["http://localhost:3000", "http://localhost:5173"]
  },

  // Rate limiting — "auth" is a global bucket; the two mfa-* policies are partitioned
  // per client IP (Program.cs), since a shared bucket would let one attacker's brute-force
  // attempts lock out every other user too
  "RateLimiting": {
    "Auth": { "PermitLimit": 10, "WindowSeconds": 60 }
  },

  // Password complexity rules
  "PasswordPolicy": {
    "MinLength": 8,
    "RequireUppercase": true,
    "RequireLowercase": true,
    "RequireDigit": true,
    "RequireSpecialChar": true
  },

  // Avatar upload — "Cloudflare" for production (credentials live in the
  // cloudflare-storage AppIntegration row, not here)
  "FileStorage": {
    "Provider": "Local",                       // "Local" | "Cloudflare"
    "Local": {
      "BasePath": "wwwroot/uploads/avatars",
      "BaseUrl": "/uploads/avatars"
    }
  },

  // Image validation & processing
  "ImageProcessing": {
    "MaxFileSizeBytes": 5242880,               // 5 MB
    "MaxSourcePixels": 40000000,               // decompression-bomb guard (encoded W×H)
    "MaxWidthPx": 400,
    "MaxHeightPx": 400,
    "WebPQuality": 85,
    "AllowedMimeTypes": ["image/jpeg","image/png","image/webp","image/gif"]
  },

  // Base URL of the deployed frontend — builds the links sent in emails (invites today)
  "App": { "FrontendBaseUrl": "http://localhost:5173" },

  // First platform admin — required outside Development (seeding is skipped otherwise);
  // Development falls back to admin@example.com / Admin@1234
  // "Seed": { "AdminEmail": "you@yourapp.com", "AdminPassword": "…" },

  // Set true only when the API is reachable solely through a reverse proxy —
  // per-IP rate limits then see the real client IP via X-Forwarded-*
  // "ForwardedHeaders": { "Enabled": false }
}
```

Background jobs have no configuration keys of their own: Hangfire stores its data in the `hangfire` schema of `ConnectionStrings:CoreDb`
(created on first start) and every schedule, retention and log cap is a `JobDefinitions` row edited through `PUT /api/v1/jobs/{key}/schedule`.

The notification/storage provider switches are read as flat keys (no shipped appsettings
section — set them via environment or your own appsettings):

```jsonc
{
  "Email":    { "Provider": "Logging" },   // "Logging" | "Resend"    → resend-email integration row
  "Sms":      { "Provider": "Logging" },   // "Logging" | "Twilio"    → twilio integration row
  "WhatsApp": { "Provider": "Logging" },   // "Logging" | "Twilio"    → twilio integration row (notification delivery tuning: NotificationOutbox:* in appsettings.json)
  "Push":     { "Provider": "Logging" },   // "Logging" | "Firebase"  → firebase-push integration row
  "FileStorage": { "Provider": "Local" }   // "Local"   | "Cloudflare" → cloudflare-storage row
}
```

### Production Environment Variables

Never put production secrets in `appsettings.json`. Inject via environment:

```bash
ConnectionStrings__CoreDb="Host=prod-db;Database=starter-db;Username=app;Password=..."
Jwt__Key="a-random-string-of-at-least-32-characters"
Seed__AdminEmail="you@yourapp.com"
Seed__AdminPassword="a-strong-first-login-password"   # still forced to rotate at first sign-in
FileStorage__Provider="Cloudflare"   # R2 credentials: cloudflare-storage integration row, not env vars
Cors__AllowedOrigins__0="https://yourapp.com"
```

---

## Testing

Integration tests use **Testcontainers** to spin up a real PostgreSQL 17 container for every test run — no mocks, no SQLite, no in-memory provider.

```bash
# Run all tests
dotnet test

# Run a specific test class
dotnet test Core.Test --filter "FullyQualifiedName~RefreshTokenTests"

# Run with verbose output
dotnet test -v normal
```

### Test Infrastructure

`PgContainerFixture` (xunit `IAsyncLifetime`):
1. Starts `postgres:17-alpine` via Testcontainers
2. Builds `IServiceProvider` with real `CoreDbContext` pointing at the container
3. Runs all EF migrations
4. Exposes `Services` for test classes to resolve dependencies

`IntegrationTestBase`:
- Provides `Mediator` and `Db` to every test
- `As(userId, email)` swaps in a `TestCurrentUserService` so you can test as different actors

Test classes cover:
- `RefreshTokenTests` — issue, rotate, revoke, expired token rejection
- `WorkspaceScopingTests` — cross-workspace access denied
- `PermissionDelegationTests` — can't grant permission you don't hold
- `RoleLevelConstraintTests` — can't assign role of equal/lower level
- `ActivityLogScopingTests` — log entries visible only within scope
- `AvatarUploadTests` — upload, replace, delete
- `AccountMfaTests` — TOTP setup/login/disable, Email/SMS/WhatsApp/Push enable-confirm-verify, recovery codes, the challenge-token audience defense, and the live-DB re-check that stops a stale `available_channels` claim from bypassing a since-disabled channel
- `PushDeviceTests` — register/refresh/move, per-user cap, capability gate (list and remove stay open), own-devices-only test send, pruning of rejected tokens (transient failures keep the device), MFA push enable and send over registered devices (a fake sender; no real Firebase call)
- `FcmErrorClassifierTests` — FCM v1 error bodies: UNREGISTERED and malformed token = prune; payload, quota, auth and outage errors keep the token; no raw response in the message
- `PushDeviceHttpTests` — the four routes exist and require a session
- `MfaSelfServiceResetTests` and `MfaSelfServiceResetHttpTests` — delayed self-service MFA reset: request and ineligible accounts, one open request per user, daily cap, cancel and status, the completion job (idempotent, concurrent, lease recovery, ineligible drop, purge) and the public HTTP behaviour
- `NotificationOutboxTests` — WhatsApp queueing per usable phone number, send, transient retry with growing backoff, permanent and exhausted dead-letter, service-inactive refusal and waiting, deleted notification skipped, claim lease, purge, the dispatcher job
- `TwilioWhatsAppSenderTests` — the real Twilio sender against a fake HTTP handler: addressing, classification, no secrets in logs
- `NotificationTemplateAndAddressTests` — E.164 normalisation, per-type templates, Twilio error classification
- `AccountDeactivationTests` — deactivate own account, revokes all sessions
- `AccountDataExportTests` — export scoped to the caller only

Docker must be running for tests to execute.

---

## Adding a Vertical Slice

Adding a new feature (e.g., "Expenses") follows the same pattern throughout:

### 1. Domain entity (`Core.Domain`)
```csharp
public sealed class Expense : AuditableEntity
{
    public string Title { get; set; } = null!;
    public decimal Amount { get; set; }
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
}
```

### 2. EF configuration (`Core.Infrastructure/Persistence/Configurations/`)
```csharp
public class ExpenseConfiguration : IEntityTypeConfiguration<Expense>
{
    public void Configure(EntityTypeBuilder<Expense> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Amount).HasColumnType("numeric(18,2)");
    }
}
```

### 3. Repository interface (`Core.Application/Common/Interfaces/Repositories/`)
```csharp
public interface IExpenseRepository
{
    Task<List<Expense>> GetByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task AddAsync(Expense expense, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}
```

### 4. Repository implementation (`Core.Infrastructure/Persistence/Repositories/`)
```csharp
public class ExpenseRepository(CoreDbContext db) : IExpenseRepository { ... }
```
Register in `Core.Infrastructure/DependencyInjection.cs`:
```csharp
services.AddScoped<IExpenseRepository, ExpenseRepository>();
```

### 5. Command + Handler (`Core.Application/Features/Expenses/Commands/CreateExpense/`)
```csharp
public sealed record CreateExpenseCommand(string Title, decimal Amount) : ICommand<Guid>;

public class CreateExpenseCommandHandler(IExpenseRepository repo, ICallerContextService caller) 
    : IRequestHandler<CreateExpenseCommand, Result<Guid>>
{
    public async Task<Result<Guid>> Handle(CreateExpenseCommand cmd, CancellationToken ct)
    {
        var caller = await _caller.GetAsync(ct);
        var expense = new Expense { Title = cmd.Title, Amount = cmd.Amount, UserId = caller.UserId };
        await _repo.AddAsync(expense, ct);
        await _repo.SaveChangesAsync(ct);
        return Result<Guid>.Success(expense.Id);
    }
}
```

### 6. Controller (`Core.Api/Controllers/`)
```csharp
[ApiController]
[Route("api/v1/expenses")]
public class ExpensesController(IMediator mediator) : ControllerBase
{
    [HttpPost]
    [Authorize(Policy = PermissionCatalog.Policies.ExpensesCreate)]
    public async Task<IActionResult> Create(CreateExpenseRequest request)
    {
        var result = await _mediator.Send(new CreateExpenseCommand(request.Title, request.Amount));
        return this.ToActionResult(result);
    }
}
```

### 7. Migration
```bash
dotnet ef migrations add AddExpenses \
  --project Core.Infrastructure \
  --startup-project Core.Api
dotnet ef database update \
  --project Core.Infrastructure \
  --startup-project Core.Api
```

That's the complete slice: entity → config → interface → repo → command → handler → controller → migration.


## Redis cache and data retention

- **Cache** (`Redis:*`): role permission names and feature-switch rows are cached in Redis so authenticated requests do not
  re-read them from PostgreSQL. Every write path invalidates the affected keys before and after the commit
  (`RoleRepository`, `FeatureSwitchRepository`), so permission and feature changes apply on the next request; the TTL
  (default 120 s) is only a safety net. Memberships, users and workspaces are deliberately NOT cached. Redis is optional
  and fail-open: with no connection string, or when Redis is unreachable, requests read PostgreSQL.
  If a key invalidation itself fails, the cache bypasses itself for one TTL so nothing stale is served.
- **Retention** (`Retention:*`): a background worker purges expired tokens/codes/invites daily, audit log rows older than
  `ActivityLogDays` and notifications older than `NotificationDays`, in `BatchSize` batches (0 keeps forever).
- Deployment variables and the per-instance rollout steps: [`deploy/DEPLOYMENT_CHECKLIST.md`](deploy/DEPLOYMENT_CHECKLIST.md).
