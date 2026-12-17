# mono-reactnet-starter

A starter for multi-tenant admin apps: a .NET 11 API built with Clean Architecture and CQRS, and a React
admin client, in one repository that runs as one app. It covers the parts every business app needs before
its first domain feature: sign-in and MFA, workspaces and roles, admin tooling, background jobs,
notifications and integrations. It is a starter, not a finished product, and it has not been deployed to
production (see [Status](#status)).

| Part | Folder | Notes |
|---|---|---|
| API | `Core.Api`, `Core.Application`, `Core.Domain`, `Core.Infrastructure`, `Core.Test` | ASP.NET Core, EF Core, PostgreSQL |
| Client | `Core.Client` | React, Vite, TypeScript |

Runtime: React at `/`, the API at `/api/v1`. In development one `dotnet run` starts both (below). In
production one published app serves both: see "Publish and run as one app".

> **Licensing note.** The code and docs are MIT. `Core.Client/src/kit/` and `Core.Client/public/img/` are derived from a commercially licensed UI template and are **not** covered by the MIT grant; see [LICENSE](LICENSE) and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) before reusing them.

## Features

**Authentication and sessions**
- Short-lived JWT access tokens and a rotating refresh token in an HttpOnly, `SameSite=Strict` cookie; reuse of
  a rotated-out token revokes every session of that user.
- Sign-in by email, username or a confirmed phone number; Google sign-in (ID-token flow, off until configured).
- MFA by authenticator app (TOTP), email, SMS, WhatsApp or push, with recovery codes, a platform-admin reset and a
  delayed self-service reset by email.
- Email verification and password reset by one-time codes, account lockout, forced credential rotation for the
  seeded admin, session list with sign-out per device, new-device and session-anomaly alerts.

**Workspaces and access control**
- Workspaces (organisations) with memberships, invites (list, resend, revoke), suspension and branding.
- Permission-based roles, re-checked on every request; platform admin as a separate flag.
- Audited support sessions and support users instead of impersonation.
- Feature switches at platform, workspace and member level.

**Platform**
- Per-workspace API keys (read-only scopes) and signed outbound webhooks with retries and an SSRF guard.
- Background jobs on Hangfire with a jobs console, cron editing and live run logs over SignalR.
- Real-time in-app notifications (SignalR), a WhatsApp notification outbox, activity log.
- Pluggable providers for email (Resend), SMS and WhatsApp (Twilio), push (Firebase) and file storage (local
  disk or Cloudflare R2); the defaults log instead of sending.

**Engineering**
- CQRS with MediatR, a Result type instead of exceptions, a fixed pipeline of validation and policy behaviors.
- Integration tests against real PostgreSQL (Testcontainers).
- One published app: the API serves the built client with the right cache and security headers.
- Docker image, `docker compose` stack and CI workflows; Bruno and Postman collections in `bruno/` and `postman/`.

## Quick start

Needs the .NET 11 SDK, `dotnet-ef` 11, Node 20.19+ (or 22) and Docker.

```bash
git clone https://github.com/yasserbraidy/mono-reactnet-starter.git
cd mono-reactnet-starter
./run-starter.sh          # Windows: run-starter.bat
```

The script starts PostgreSQL in Docker, applies the migrations and runs the API with the client. Open
http://localhost:5273.

> **Development credentials only.** Development seeds a platform admin `admin@example.com` / `Admin@1234`,
> uses the local database password `123` and a development-only JWT signing key in
> `Core.Api/appsettings.Development.json`. These values are public. The first sign-in forces a new email and
> password, and the app refuses to start outside Development with the dev key. Never use any of them on a
> server: set `Jwt__Key`, `Seed__AdminEmail`, `Seed__AdminPassword` and a real database password there.

## Status

What works today and what does not. The full per-phase table is in [Plan.md](Plan.md).

| Area | State |
|---|---|
| Sign-in, sessions, username login, TOTP MFA, recovery codes, workspaces, roles, branding, suspension, API keys, webhooks, jobs, in-app notifications, local file storage | Built and covered by integration tests |
| Email (verification, reset, invite emails, email MFA), SMS and WhatsApp (phone confirmation, MFA, notifications), push, Google sign-in, Cloudflare R2 | Built and tested against fakes only. Never run against the real provider: no credentials were used, so they are not proven |
| Client: dashboard and changelog pages | Demo data, labeled "Demo data" in the UI |
| Client: features without a backend or provider yet (for example billing, role deletion, push devices) | Shown with a "Coming soon" badge and make no API call; the list is in [Core.Client/README.md](Core.Client/README.md) |
| Client UI as a whole | Type-checked, linted and built; not yet clicked through page by page in a browser |
| Security review | Focused review with fixes, recorded in [docs/security-checkup.md](docs/security-checkup.md). One OWASP ZAP scan as an admin session (0 High, 0 Medium) and one local load and concurrency test on a single machine, both run on 2026-12-04. Still open: the scan as a non-admin role and as an API-key caller, a capacity test on production-like hardware, and a decision on the remaining Low findings. Not signed off |
| Production deployment | Not done. The staging workflow exists but is disabled |

## Architecture

```
Core.Api             Controllers, middleware, auth policies, client hosting, DI root
Core.Application     CQRS handlers, validators, pipeline behaviors, interfaces
Core.Infrastructure  EF Core, PostgreSQL, JWT, hashing, repositories, providers, jobs
Core.Domain          Entities and value objects, no framework dependencies
Core.Test            Integration tests (Testcontainers PostgreSQL)
Core.Client          React client; talks to the API over HTTP only
```

Dependencies point inward: Api to Application, Infrastructure to Application, both to Domain. The data model
is drawn in [docs/er-diagram.md](docs/er-diagram.md); the backend guide is
[docs/backend/README.md](docs/backend/README.md).

## Run locally (development)

Requirements: .NET 11 SDK, `dotnet-ef` 11, Node 20.19+ (or 22), Docker.

```bash
./run-starter.sh          # Linux/macOS: Postgres in Docker, migrations, then the one dotnet run below
run-starter.bat           # Windows equivalent
```

Or by hand, once the database is up and migrated:

```bash
dotnet run --project Core.Api --launch-profile https
```

This starts the API and the Vite dev server (hot reload) together. The first run installs the npm packages
when `Core.Client/node_modules` is missing. Opening https://localhost:7125 redirects the browser to Vite.
Ctrl+C stops both. The `http` launch profile runs the API alone. `dotnet test`, `dotnet ef` and
`dotnet publish` never start npm.

- App: http://localhost:5273 (Vite proxies `/api` and `/uploads` to the API)
- API and Swagger: https://localhost:7125/swagger
- Database: Docker container `mono-reactnet-postgres`, port 5450, database `mono-reactnet-db`
- First sign-in: `admin@example.com` / `Admin@1234`. You are asked to set a new email and password.

## Publish and run as one app

```bash
dotnet publish Core.Api -c Release -o out
```

Publishing builds `Core.Client` with `VITE_API_BASE_URL=/api/v1` (running `npm ci` first if `node_modules` is
missing) and copies the result into `out/wwwroot`. Run it with `dotnet out/Core.Api.dll` (set
`ConnectionStrings__CoreDb`, `Jwt__Key`, `Jwt__Issuer`, `Jwt__Audience`, `Seed__AdminEmail` and
`Seed__AdminPassword`, as for any non-Development run).

| URL | Served by |
|---|---|
| `/`, `/users/42`, any client route | `index.html` (GET and HEAD only), `Cache-Control: no-cache` |
| `/assets/<name>-<hash>.js`, `.css` | the build output, `public, max-age=31536000, immutable` |
| `/api/...`, `/health`, `/openapi`, `/swagger` | the API; unknown paths are 404, never `index.html` |
| `/uploads/avatars/<name>.webp` | the `Local` storage provider's own folder (`FileStorage:Local:BasePath`), `.webp` only, no listing; the rest of `wwwroot/uploads` is hidden from the client static files |

- Client responses carry the headers of `Core.Client/nginx/security-headers.inc`. API responses keep
  `Content-Security-Policy: default-src 'none'`. A test keeps the two in step.
- SignalR (`/api/v1/hubs/notifications`) and the `SameSite=Strict` refresh cookie work because the client and the
  API share one origin.
- `-p:SkipClientBuild=true` publishes an already built `Core.Client/build` (used by the Docker SDK stage);
  `-p:SkipClientPublish=true` publishes the API alone. Without a client build the publish fails with a clear message.
- Without `wwwroot/index.html` (development) the API runs alone and nothing above applies.

## Docker

One root `Dockerfile` builds the whole app. Stages: `client-build` (Node: `npm ci` with a cache mount, then the
Vite build with `/api/v1`), `build` (.NET SDK: `.csproj` files, then restore, then publish with
`SkipClientBuild`, so npm never runs there), `ef-tool` (`dotnet-ef` on its own), `migrator` (EF migration
bundle) and `runtime` (non-root, no SDK and no Node). A plain `docker build .` produces `runtime`.

```bash
cp .env.example .env                      # fill in POSTGRES_PASSWORD, REDIS_PASSWORD, JWT_KEY, SEED_ADMIN_PASSWORD (.env is git-ignored)
docker compose up --build                 # db and redis, then the migrator (applies the migrations and exits), then the app
```

- App: http://localhost:5210 (`APP_PORT` changes it). The database is on `127.0.0.1:5451`, apart from the
  development database on 5450.
- Sign in with `SEED_ADMIN_EMAIL` and `SEED_ADMIN_PASSWORD`. You are asked to set a new email and password.
- Browsers send the `Secure` refresh cookie over plain `http://localhost` (Chrome, Firefox); anywhere else, put
  HTTPS in front of the app.
- `docker compose down -v` also wipes the database volume.
- **Changing `.dockerignore`:** Tailwind v4 scans the client folders for class names, so what reaches the build
  decides the CSS. `Core.Client/docs/` and `Core.Client/.claude/` must stay in the context: excluding them
  changed `index-BA6kUbBu.css` into `index-CHdf7aYE.css`. After any change, build the client from a clean
  checkout and from the image and compare the hash-named files (they must match).
- CI (`ci-docker.yml`) builds both targets with the GitHub Actions layer cache (`type=gha`) and validates the
  compose file. On a push to `stage` it publishes `ghcr.io/<repository>` and `ghcr.io/<repository>-migrator`, tagged
  `tree-<git tree hash>`; `main.yml` retags them `main`.

## CI

| Workflow | Runs on | What it does |
|---|---|---|
| `check-development-backend.yml`, `check-development-client.yml` | pull request into `development`, only when their own paths change | backend build, client lint. No tests |
| `ci.yml` | pull request into `stage`, push to `stage` | full CI: `ci-backend.yml`, `ci-client.yml`, `ci-quickstart.yml`, `ci-docker.yml` |
| `codeql.yml` | pull request into `stage`, every Tuesday, by hand | static analysis of C# and JavaScript/TypeScript |
| `main.yml` | push to `main` | retags the images `stage` published; runs the full CI only if they are missing |
| `pr-size.yml` | pull request into `development`, `stage` or `main` | warns over 400 changed lines, fails over 1000 (label `size-exception` allows it) |
| `promotion-guard.yml` | pull request into `stage` or `main` | fails unless the head is `development` (into `stage`) or `stage` (into `main`) |
| `security.yml` | every Monday and by hand | vulnerable NuGet packages, Trivy scan of the repository files |
| `deploy-staging.yml` | by hand only | disabled |

Nothing runs on a push to `development`, so run the commands below before opening a pull request.

### Security scanning

| Check | What fails |
|---|---|
| NuGet vulnerabilities (`security.yml`) | any vulnerable package |
| Trivy on the app and migrator images (`ci-docker.yml`) | HIGH or CRITICAL vulnerabilities that have a fix |
| Trivy on the repository files (`security.yml`: client lock file, secrets, Dockerfile) | fixable HIGH or CRITICAL vulnerabilities, HIGH or CRITICAL secrets |
| CodeQL (`codeql.yml`) | nothing blocks the merge; alerts appear under Security > Code scanning |
| Dependabot (`.github/dependabot.yml`) | nothing; it opens grouped pull requests into `development` monthly |

Trivy lists every finding in the run summary. To accept one, add its id to `.trivyignore` with the reason in the
comment above it and an expiry date (`exp:`). None of these checks is required for merging.

## Verify

```bash
dotnet build BackendStarter.slnx
dotnet test BackendStarter.slnx           # needs Docker
cd Core.Client && npm ci && npm run lint && npm run build
```

## More

- `CLAUDE.md`: project rules and where the guides are.
- `docs/backend/README.md`, `docs/backend/CLAUDE.md`: the backend starter guides.
- `Core.Client/README.md`, `Core.Client/CLAUDE.md`: the client starter guides.
- `STARTERS.md`: where the code came from and how to take starter updates.
- `docs/er-diagram.md`: the data model.

## License

The original code and documentation are under the [MIT License](LICENSE).

`Core.Client/src/kit/` and `Core.Client/public/img/` are third-party material. Derived from a commercially
licensed UI template and heavily modified; their original license terms apply and they are not covered by the MIT
grant. Some dependencies have
licenses that need attention, notably Hangfire (LGPL-3.0) and ApexCharts (free only below a revenue
threshold): see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
