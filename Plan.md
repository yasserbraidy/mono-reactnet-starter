# Backend Starter — Master Plan

Architecture: Clean Architecture · DDD · CQRS (MediatR) · PostgreSQL · .NET 11

The starter itself is **not deployed anywhere** — it is the reference template that tenant
projects copy, and each project owns its own deployment (and its own release cadence). A phase
here is **one feature**, shipped as **its own tagged release of the starter** — never "deployed
to production."

---

## Branch strategy

| Branch | Purpose |
|--------|---------|
| `main` | Production-ready releases only |
| `stage` | Release candidate; the full test suite runs once before merging here |
| `development` | Active development — branch from here |
| short-lived branches | Merged into `development` and deleted at once |

Phase numbers keep their original values. Phases 2, 3, 5, 15 and 16 are done or replaced, so the
sequence has gaps on purpose.

## Go-live plan (reorganised 2026-12-04)

How to take this repository from "code merged" to "running and tested live", in order. The code of every
phase below is on `development`; what is left per phase is configuration, real credentials and a live check.
**Nothing marked "Live-check" has ever run against the real provider**: each of those was tested with fakes
only, so each one gets a live check (last column of the per-phase table) before it is called done.
Credentials are pasted into the Integrations settings page (encrypted in the database) or into environment
variables, never into the repository.

### Step 0 - Run it locally first (no credentials)

1. `run-starter.bat` (or `./run-starter.sh`): Postgres container, migrations, API + client. Sign in as
   `admin@example.com` / `Admin@1234`; the first sign-in forces a new email and password.
2. Walk the **setup wizard** (`/setup`), then check the **Jobs** page (`/jobs`: `SampleHeartbeat`,
   `JobRunLogRetention`, `WebhookDeliveryDispatch`, `NotificationOutboxDispatch`; trigger one by hand).
3. Click through every page once in a browser. **This has never been done**: the UI was only type-checked,
   linted and built. Expect small visual bugs; note them in an issue.
4. Everything that needs a provider shows a "Coming soon" badge or a "not switched on" note and makes no
   request. That is correct until its credentials are in.

### Step 1 - Production-shaped run (still no provider credentials)

Use the root `Dockerfile` + `docker-compose.yml` (one app: API + client + Postgres + migrator).
`deploy/staging/` is a reference from the two split starters (separate API and client images) and does
**not** match this one-app layout; do not use it as is.

| Setting | Value | Notes |
|---|---|---|
| `POSTGRES_PASSWORD`, `JWT_KEY`, `SEED_ADMIN_EMAIL`, `SEED_ADMIN_PASSWORD` | in `.env` (copy `.env.example`) | `JWT_KEY` = `openssl rand -base64 48`; the app refuses to start without it outside Development |
| `App__FrontendBaseUrl` | the public https URL of the app | **`docker-compose.yml` hard-codes `http://localhost:${APP_PORT}`**: change it before go-live, or every emailed link (invite, verify, reset) points at localhost |
| `ForwardedHeaders__Enabled=true` | when behind Caddy/nginx/a load balancer | only if the API is reachable solely through the proxy; otherwise the per-IP rate limits see the proxy's IP |
| `DataProtection__CertificatePath` / `__CertificatePassword` | a `.pfx` | encrypts the key ring that protects TOTP seeds and integration secrets; without it the keys sit unencrypted in the database |
| HTTPS | in front of the app | the refresh cookie is `Secure`; only `localhost` works over plain http |
| `Swagger__Enabled` | `false` | keep off on anything internet-facing |
| `Redis__ConnectionString` | optional | empty = no cache, Postgres every time (the tested path) |

Then: `docker compose up --build`, `curl <url>/health/ready` returns 200, sign in, rotate the admin
credentials, and clear `SEED_ADMIN_PASSWORD` from `.env`. Back the database up (`db-ops` skill) before the
first real data.

### Step 2 - Credentials to collect (paste them when you have them)

| # | Provider | What to get | Where it goes | Switches on |
|---|---|---|---|---|
| C1 | **Resend** (email) | API key, a verified sending domain, `defaultFrom`, a published template with alias `code-email` | Integrations page, row `resend-email`; env `Email__Provider=Resend` | invites, verification and reset codes, security alert emails, email MFA, the delayed MFA reset |
| C2 | **Twilio** | Account SID, Auth Token, a from number (SMS) and a WhatsApp-enabled sender (the sandbox is fine for a first test) | Integrations page, row `twilio`; env `Sms__Provider=Twilio`, `WhatsApp__Provider=Twilio` | phone confirmation, SMS/WhatsApp MFA, WhatsApp notifications |
| C3 | **Firebase** | project id + service-account JSON; for the browser also the web app keys | Integrations page, row `firebase-push`; env `Push__Provider=Firebase` | push devices, push MFA |
| C4 | **Cloudflare R2** | account id, bucket, access key id + secret, public base URL | Integrations page, row `cloudflare-storage`; env `FileStorage__Provider=Cloudflare` | avatars, workspace logos, integration icons on R2 |
| C5 | **Google** | OAuth Web client id (authorised JavaScript origin = the public app URL) | env `GoogleSignIn__ClientId` (a public id, not a secret) | continue with Google, linked accounts |
| C6 | **Domain, TLS, server** | DNS name, certificate/proxy, host | your hosting | everything live |
| C7 | **GitHub** | repository secrets only if you later enable `deploy-staging.yml` (disabled). The three new workflows (`ci-quickstart`, the NuGet cache, the Prettier check) get their first real run on the next push | repository settings | CI |

### Step 3 - Per-phase steps

State: **Done** = built and tested, no credential needed; **Live-check** = built and tested with fakes, still
needs a real provider round trip (so it is not proven); **Open** = code still missing.

| Phase | State | Steps to bring it live | Live check (what proves it) |
|---|---|---|---|
| 1 File storage | Done | none; `FileStorage__Provider=Local` is the default, uploads are served at `/uploads/avatars` | upload an avatar, reload, see it; delete it, the file is gone |
| 2/3 Email verification, reset | Live-check | C1; turn on `RequireEmailVerification` (and, if wanted, the sign-in gate) on the Platform page | register, receive the code, verify; forgot-password end to end |
| 4 R2 storage | Live-check | C4, set `FileStorage__Provider=Cloudflare`, restart | upload an avatar and a logo, open the returned URL from another browser, delete, the object is gone from the bucket |
| 5 Username login | Done | none | sign in with a username |
| 6 Phone and SMS | Live-check (login by phone built, behind the `phoneLogin` feature; needs a confirmed number) | C2 (SMS) and the email service on | add a phone number, receive the SMS code, confirm; enable SMS MFA, sign in with it |
| 7 Push | Live-check (browser token registration built, never run against Firebase) | C3; flip `pushDevices` to `available` in `Core.Client/src/configs/features.config.ts` once a send arrives on a real device | register a token, test-send, a device shows it; a dead token is pruned |
| 8 Two-factor | Live-check for the delivered channels (delayed email reset built) | C1/C2/C3 per channel (the platform MFA channel switches default ON) | TOTP with a real authenticator app, recovery code, email/SMS code, platform MFA reset; the delayed email reset (request, wait, cancel, completion by the `MfaResetCompletion` job) |
| 9 Google | Live-check | C5, then flip the `socialLogin` flag to `available` | sign in with a real Google account, link and unlink |
| 10 WhatsApp | Live-check | C2 with a WhatsApp sender | send a notification with the WhatsApp flag, check the outbox row goes `Sent` |
| 11 Branding | Done | none | set name, logo, time zone, currency in the manage-workspace drawer |
| 12 Invite management | Live-check | C1 | invite, resend, revoke; accept the link |
| 13 API keys | Done | none | create a key, call `GET /api/v1/api-key/me` with `X-Api-Key`, revoke, call again: 401 |
| 14 Webhooks | Done (the SSRF guard blocks private targets) | none; use a public https receiver | create, send a test event, check the signature at the receiver, check the delivery log |
| 17 Suspend / reactivate | Done | none | suspend a workspace, its member gets 401 on the next request; reactivate |
| 18 Rotation anomaly | Done | none | covered by tests; only meaningful with real traffic |
| 19 Security checkup | Partly: findings 12-17 fixed (Google `nonce` required, single-use MFA challenge, atomic counters and code use, push token takeover rule); OWASP ZAP scan (admin session) and local load test run 2026-12-04; still open: non-admin and API-key scans, capacity test on real hardware, decision on the remaining Lows; not signed off | none | finish the open items below before calling the app production-ready |
| Jobs engine | Done | none | `/jobs` page, trigger a job, watch the live log |
| Domain outbox | Done: table, per-minute job, retry and dead letter, push handler base class. No concrete event yet, no admin view | none | covered by tests only |
| Media uploads | API done for images (presigned R2 upload, HEAD check). Not built: processing worker (`Ready` is never set, content is not inspected), cleanup of abandoned or orphaned objects, size cap before upload, rate limit, client UI | R2 credentials, bucket CORS rule for `PUT` | never run against real R2 |

### Step 4 - Before real users

1. Security: finish what is open in `docs/security-checkup.md` (the OWASP scanner pass, a real load test, the
   remaining lows). Phase 19 is not signed off until its exit criteria are met.
2. Live-check every row above that depends on C1 to C5. Record the date and result in this file.
3. Backups: schedule `pg_dump` (`db-ops` skill) and test one restore.
4. Run the full test suite once (`dotnet test BackendStarter.slnx`, Docker needed), then merge `development`
   into `stage`; tag a release with the `tag-release-logs` skill when you are ready (it does not deploy).
5. The old Bruno token (committed once, blanked since) was dev-signed and expired; it is still in git history.

### Still open in code (nothing here needs credentials)

| Item | Phase | State |
|---|---|---|
| Real pagination of the capped admin lists, a few remaining N+1 reads (`UpdateUser`, own-data lists) | 19 | open (lists are capped, not paged) |
| Login by phone | 6 | built and tested (1451 tests green on the merged tree); real SMS round trip needs C2 |
| Browser push token registration (Firebase web SDK + service worker) | 7 | built, lazy-loaded; never run against a real Firebase project (needs C3) |
| OWASP ZAP scan and load/concurrency test | 19 | run 2026-12-04 (0 High/Medium; found and fixed the invite-accept and API-key-limit races); still open: scan as a non-admin role and API-key caller, capacity test on real hardware |
| Bulk delete in the users list | client | done: `POST /users/bulk-delete` (up to 100 ids, per-id results); admin lists are paged server-side |
| Real round trips for C1 to C5 | 2-10 | blocked on credentials |

---

## Already built

One line per finished phase — see git history for the full record.

- **Old 1 — Fix Migrations & Validate Identity** — schema in sync with the domain, register + login end-to-end, seeded roles/permissions/default workspace.
- **Old 2 — Foundation** — multi-tenant identity, scoped administration, refresh-token auth (hashed, rotate-on-use).
- **Old 3 — Operations** — Serilog, correlation IDs, consistent error responses, health checks.
- **Old 4 — Security hardening** — env-driven CORS allowlist, auth rate limiting, security headers, configurable password policy, hardened `Secure` cookie.
- **Old 5 — Profile picture** — `IFileStorageService` (Local/dev or Cloudflare R2), magic-byte validation, re-encode to WebP before storage.
- **Old 6 — Activity log** — append-only audit trail with admin query endpoints.
- **Old 7 — Testing strategy** — Testcontainers-backed integration suite (the suite stands at ~480 tests today).
- **Old 8 — Packaging** — README, CI + weekly security-scan workflows, "how to fork this starter" guide.
- **Old 8.5 — Profile self-service** — change own password / email with password confirmation.
- **Old 8.7 — Account & profile expansion** — multi-channel MFA engine (Totp/Email/Sms/WhatsApp/Push), session/device management, email-verification tokens, self-service deactivation, data export, security alerts, `AppSettings` toggles. (The account-deletion sweeper built here was removed 2026-08-16.)
- **Old 8.8 — Notifications & integrations** — notification center + SignalR hub, `AppIntegration` encrypted credential store. (The Customers/CRM module built here was removed 2026-08-09.)
- **Old 19 — Identity / membership split** — workspaces + `WorkspaceMembership`, platform admin via `User.IsPlatformAdmin` (role level 0 retired), flat workspaces, session-scoped workspace switching, workspace invites, `Tenant`→`Workspace` rename end-to-end.
- **Old 2 / Email verification (S9)** — 6-digit emailed code (not a link), authenticated verify, optional sign-in gate (`ForceEmailVerificationAtSignIn`), correct-address, send-failure suspension, platform-admin override.
- **Old 3 / Forgot and reset password (S10)** — emailed-code reset, same answer for every identifier, revokes all sessions, security alert; the sign-in link follows `passwordResetByEmail`.
- **Old 5 / Username login** — `UsernameRules`, unique normalised index, username-only users, sign-in by email or username.
- **Old 15 + 16 / Support access (S6)** — support sessions (short token, acting role, every write logged as a support session) and support users with `AssistantGrant`. Replaces both impersonation and PlatformSupport (owner decision 2026-12-03).
- **Also built since the plan was written** — feature registry (platform / organisation / membership switches), setup wizard, MFA channel switches with retire-before-off, managed organisations (allowed domains, forced password change).
- **2026-11-02 template fixes** — JWT signing-key guard at startup (no unsafe keys outside Development), vulnerable packages bumped to patched versions, image processing moved from ImageSharp to SkiaSharp (MIT), the frontend's fake social sign-in buttons removed, and `AppSettings.RequireEmailVerification` seeded **off** by default.

Deployment is per tenant project — each project that copies the starter owns its own hosting,
migrations, and rollout. The `deploy/staging/` stack (compose: Postgres → migrator → API →
Caddy TLS, plus the disabled-by-default deploy workflow) and `docs/frontend-integration.md`
stay in the repo as a **reference example**.

---

## Resolved Decisions Log (2026-08-23)

All open questions from `notes.md`'s deep-dive Q&A are resolved below and folded into the
phases they affect. Phase numbers were remapped on 2026-11-02 — see the "old → new" map at
the end of this file.

**Go-live strategy**: ship incrementally, not big-bang. Every phase below ships its own
capability as its own tagged release of the starter once its own exit criteria pass, instead
of everything being held back for one release at the very end. The security checkup phase
remains a deeper, periodic/milestone audit — still required after the highest-risk features
(impersonation, webhooks, API keys) land — but it is not the *only* gate standing between
"built" and "releasable."

**Media storage**: Cloudflare R2 is the production file-storage backend, configured through
the already-built `AppIntegration` mechanism (Cloudinary dropped as a third option). It's
structurally independent of the auth/identity rollout — positioned early (Phase 4) because
every later phase that uploads media benefits from it.

| # | Question (`notes.md`) | Decision | Where |
|---|---|---|---|
| 1 | Phone-MFA channel silently outlives a changed number | Resolved by #12's lock, not a post-hoc reset | Phase 6 |
| 2 | Auto-send vs. explicit MFA code delivery | Auto-send if exactly one non-TOTP channel is enabled; require explicit channel choice if more than one | Phase 8 |
| 3 | Lost-phone / MFA recovery options | All three, stacked: recovery codes (fast path) → self-service email-reset w/ 24–72h delay + cancel alert (default) → platform-admin override w/ audit trail (last resort) | Phase 8 |
| 4 | Real sandbox providers for testing | Confirmed necessary — required by each rollout phase's live send/upload checks | Phases 2, 6, 7 |
| 5 | Revoked-token cascade doesn't distinguish why | Add `RevokedReason` enum; only a `RotatedOut` replay triggers the breach cascade | Phase 19 |
| 6 | Device/IP binding on refresh | Soft alert-only, not a hard block — false-positive risk on legitimate network switches outweighs the benefit | Phase 19 |
| 7 | No proactive new-device login alert | Add one, diffed against the user's last N `RefreshToken` rows | Phase 19 |
| 8 | Frontend must dedupe concurrent refreshes | Two-part fix: frontend shared in-flight-refresh-promise requirement (documented in `docs/frontend-integration.md`, done) + backend rotation grace window (~10s) | Phase 19 |
| 9 | Session rotation history not surfaced | No schema change needed — data already supports it; optional admin view | Phase 18 |
| 10 | `docs/auth.md` write-up | Write it once MFA is live for real, not before | Phase 8 |
| 11 | Phone number as second identifier + login-by-phone | Adopted as proposed | Phase 6 |
| 12 | Lock phone number while phone-based MFA is active | Adopted as proposed (resolves #1) | Phase 6 |
| 13 | Registration: verify-before-create vs. create-then-verify | Keep the current create-then-verify model — already built and tested; switching is a breaking contract change for a marginal benefit | Phase 2 |
| 14 | Admin-created accounts — forced reset + auto-verified email | Adopted — **done**: workspace-invite acceptance has the user set their own password and marks the email verified | — |
| 15 | Admin add-user via invite, not direct create | Adopted — **done**: `POST /workspaces/{id}/invites` + `/invites/{token}` preview/accept | — |
| 16 | Identity vs. Membership split ("the big one") | Adopted — **done** (old Phase 19) | — |
| 17 | Simple/internal deployments + username-only accounts | Mostly covered by the existing `AppSettings` toggles + the workspace model; true username-only (no-email) accounts parked as a deliberate backlog idea | Not scheduled |
| 18 | Dynamic per-tenant policy engine | Deferred until an actual need for per-workspace policy arises — natural next step now that `Workspace` is the real scoping unit | Not scheduled |
| — | Which media storage backend to configure | Cloudflare (R2), configured through `AppIntegration`, alongside Local for dev | Phase 4 |

---

## Standing rule — docs & collections stay in sync (every phase, no exceptions)

Every phase in this file (and in `pms-plan.md`) is only considered done once, in addition to
its own exit criteria:

1. **`docs-sync` skill run** — `README.md` and `CLAUDE.md` updated to reflect whatever changed
   (new endpoint, new entity, new config key, new permission, new package, completed phase).
2. **`api-collection-sync` skill run** — Bruno (`bruno/`) and Postman (`postman/collection.json`)
   regenerated so the frontend-facing collections never drift from the actual controllers.

Add this as a checklist item to every phase's exit criteria below, even where not spelled out
explicitly.

---

## Standing rule — apply pending migrations before running or testing against a local DB

**Incident that motivated this rule** (2026-08-08): a local dev database (`starter-db`) sat 11
migrations behind — everything from `AddNotifications` through the new `AddAppSettings` had never
been applied. `POST /auth/login` threw an unhandled exception (`column u.DevicePushToken does not
exist`) because `LoginQueryHandler` reads columns that simply didn't exist in that table yet. The
client-facing error was a generic "An unexpected error occurred" (by design — the
`UnhandledExceptionBehavior` safety net never leaks raw SQL/stack-trace details to a client), so
the real cause was invisible without reading the server log directly.

**Pulling code with new migration files does not apply them.** Whenever you pull, checkout a
different branch, or otherwise pick up commits since you last ran the app, run:
```bash
dotnet ef database update --project Core.Infrastructure --startup-project Core.Api
```
against every local/shared database you're about to run or test against — **before** starting
the API, not after hitting a confusing error. `dotnet ef migrations list` (same two flags) shows
which migrations are `(Pending)` if you want to check first without applying anything.

This is distinct from `Core.Test`'s Testcontainers databases, which are ephemeral and always
migrated fresh automatically (`PgContainerFixture` calls `Database.MigrateAsync()` on every test
run) — this rule is specifically about your own persistent local/dev/staging database, which
nothing applies migrations to automatically.

---

## Phase 1 — File storage fixes

**Goal**: the default `Local` provider never actually serves what it stores — avatar and
integration-icon URLs 404 today. And `DeleteAsync` trusts whatever stored URL it's handed, so a
crafted `ProfilePicUrl`/`Img` can delete files outside our storage. Fix both, plus an S3 client
leak, with zero contract changes.

**Scope — backend**
- Serve `FileStorage:Local:BasePath` (resolved to a full path, created if missing) at request
  path `FileStorage:Local:BaseUrl` via `PhysicalFileProvider`, only when
  `FileStorage:Provider` is `Local` — don't assume it lives under `wwwroot`; keep the existing
  security headers applying. Serve `.webp` only (a `ContentTypeProvider` with just that
  mapping; everything else 404s); no directory browsing.
- One shared "is this URL ours" check before any delete, used by both providers: the URL must
  start with the provider's own base (`Local.BaseUrl` / R2 `PublicBaseUrl`, case-insensitive,
  trailing slash normalized) and the remainder must be a single file name matching
  `^[A-Za-z0-9_\-]+\.webp$` (what the upload handlers generate); Local additionally verifies
  the combined path stays inside `BasePath`. Otherwise log a warning (no contents/secrets) and
  return without deleting — same "already gone" outcome the caller already tolerates.
- Dispose the per-call `AmazonS3Client` in `CloudflareFileStorageService` (`using`) — no
  behaviour change.

**Scope — frontend**: none.

**Out of scope**: the `CreateUser`/`UpdateUser` contract (`ProfilePicUrl` stays accepted
free-text — open question for the owner whether it should remain writable); a real R2
round-trip (Phase 4, needs credentials).

**Depends on**: nothing.

**Exit criteria**
- Upload an avatar through the real HTTP pipeline (or the closest the test infra allows), then
  `GET` the returned URL → `200 image/webp`; a non-existent file → 404.
- `/uploads/avatars/..\..\x.webp`, `/uploads/avatars/../x.webp`, `https://evil.example/<key>.webp`,
  empty string → nothing deleted, no exception; own URL → deleted.
- Tests green, `docs-sync` + `api-collection-sync` run, tagged release of the starter.

**Built (2026-12-04)** — deviations from the scope above: the flow is Google Identity Services ID token posted to `POST /auth/external/google` (no redirect, callback or `state`, so no redirect-URI allowlist); the client id is config (`GoogleSignIn:ClientId`), not an integration row; `ExternalLogin` stores `Subject` and `Email`; added `User.HasLocalPassword` for the unlink guard; linking a Google account with a different email from settings needs the current password; auto-link on sign-in is refused for unverified accounts, platform admins and support users. Not done: a set-password endpoint for Google-only users (they use forgot-password) and the real Google round-trip.

---

## Phase 4 — Cloudflare R2 storage rollout

**Goal**: prove the already-built `CloudflareFileStorageService` end-to-end against a real R2
bucket — the only part of the Cloudflare move still missing.

**Scope — backend**
- Save the real credentials (account id, bucket, access key id, public base URL → `SettingsJson`;
  secret access key → `SecretEncrypted`) into the seeded `cloudflare-storage` `AppIntegration`
  row via `PUT /api/v1/integrations/{id}`.
- Smoke-test with `FileStorage:Provider=Cloudflare`: avatar + integration-icon upload → URL
  returned → file fetches → delete removes it.
- A project's own deployment then flips `FileStorage:Provider` to `"Cloudflare"` — a config
  change only, the same swappability guarantee the profile-picture work originally promised.

**Scope — frontend**: none.

**Out of scope**: `CloudflareFileStorageService` itself (implemented),
`CloudinaryFileStorageService` (already removed), the `cloudflare-storage` seed row (exists —
the owner's bucket `react-admin-starter-media` and `media.*` custom domain are already live on
Cloudflare's side), the delete-hardening and S3-dispose fixes (Phase 1).

**Depends on**: Phase 1 (its delete-ownership check and `using` fix should land before real
deletes run against a real bucket).

**Exit criteria**
- Real upload round-trips against the real bucket, documented with the account used.
- Tests green, `docs-sync` + `api-collection-sync` run, tagged release of the starter.

---

## Phase 6 — Phone number & SMS rollout

**Goal**: make the phone number a confirmable, unique identifier usable as an alternate login
(decision #11), and get SMS sending real — `TwilioSmsSender` + the seeded `twilio`
`AppIntegration` row exist but have never sent anything.

**Scope — backend**
- Phone-confirmation flow analogous to `EmailVerificationToken`: add → SMS code → confirm.
  A number is either confirmed or not on the account — never pending/unconfirmed.
- Login-by-phone joins the `Identifier` login path from Phase 5 (email, username, or phone +
  password).
- **Lock the phone number while a phone-based MFA channel (SMS or WhatsApp) is enabled**
  (decision #12, resolves #1): the user must disable that channel first — prevents a changed
  number silently leaving MFA pointed at a dead number.
- Real Twilio credentials into the `twilio` integration row; a test-send capability
  (test-send endpoint following the `send-test-email` precedent).

**Scope — frontend**: add/confirm phone-number UI in account settings (the phone-numbers
CRUD pages already exist — this adds the confirm step); phone as a sign-in identifier.

**Out of scope**: WhatsApp sending (Phase 10 shares the `twilio` account/row).

**Built (code side)**: `PhoneNumber.IsVerified`/`VerifiedAt` and a `PhoneVerificationCodes` table (migration `AddPhoneVerification`, which
marks the number of users who already run SMS or WhatsApp MFA as confirmed); `POST /account/phone-numbers/{id}/send-code` and `/confirm`
behind the new `phoneVerification` capability (403 `Feature.Disabled` while the SMS service is inactive); SMS and WhatsApp MFA deliver to and
require a confirmed number (`Mfa.PhoneNotConfirmed`) and that number is locked while either channel is on (`PhoneNumber.LockedByMfa`); a
changed number is unconfirmed again; `TwilioSmsSender` hardened like the WhatsApp sender; the client confirm step with a coming-soon badge while
the capability is off. **Not built**: login by phone (the `Identifier` login path is untouched), the unique-number rule that login would need,
the `twilio` test-send endpoint, and a real Twilio SMS round trip (no credentials exist, so nothing here was sent for real).

**Depends on**: Phase 5 (extends the alternate-identifier login shape it introduces).

**Exit criteria**
- Real SMS round-trips against a real Twilio number; confirm flow end-to-end.
- The lock-during-MFA rule is test-covered.
- Tests green, `docs-sync` + `api-collection-sync` run, tagged release of the starter.

---

## Phase 7 — Real push notification rollout

**Goal**: get push delivery real — `FirebasePushSender` (FCM HTTP v1, service-account OAuth2)
+ the `firebase-push` `AppIntegration` row exist but have never sent anything, and there is no
way to register a device today.

**Scope — backend**
- `POST /api/v1/account/push-subscriptions` — register a device/service-worker push
  subscription (new endpoint + table).
- Test-send: `POST /api/v1/settings/push/test-send { deviceToken, title, body }` against a
  registered device.
- Real Firebase project + service-account JSON into the `firebase-push` integration row —
  same UI-configurable + encrypted-at-rest pattern as the other providers.

**Scope — frontend**: request push permission, obtain a device token, register it via the new
endpoint.

**Out of scope**: web-push VAPID as a second provider — FCM covers web + mobile with one
account.

**Built in code (not yet verified against Firebase)**: table `PushDevices` (migration `AddPushDevices`);
`GET/POST /account/push-devices`, `DELETE /account/push-devices/{id}`, `POST /account/push-devices/test` (own devices
only; register and test are capability-gated, list and remove are not). Routes differ from the sketch above on purpose:
the registry is per user, the test send never takes a raw token or another user's id, and no `/settings/push` route is
needed. `FirebasePushSender` throws a `PushSendException` classified by `FcmErrorClassifier`; `PushDeliveryService`
prunes devices whose token Firebase reports dead. MFA push enable and send use the registered devices (the old single
`DevicePushToken` is only a fallback). Client: settings tab "Push devices" (list, remove, test), flagged `comingSoon`
(`pushDevices`) so no request is made until the project flips it. **Still open**: a real Firebase project and a real send
(an in-code test only proves the provider call is made and failures are handled), requesting permission and obtaining
the device token in the browser, and a cleanup of devices that were not seen for a long time.

**Depends on**: nothing code-wise; needs a real Firebase project.

**Exit criteria**
- A real push arrives on a real registered device via the test-send path.
- Tests green, `docs-sync` + `api-collection-sync` run, tagged release of the starter.

---

## Phase 8 — Two-factor authentication rollout

**Goal**: with the dispatch channels real (Phases 2, 6, 7), turn the already-built MFA engine
into a shippable product feature — plus the delivery/behaviour decisions deferred here.

**Scope — backend**
- Auto-send vs. explicit choice (decision #2): if exactly one non-TOTP channel is enabled,
  auto-send its code the moment the challenge is issued; if several, require an explicit
  `POST /auth/mfa/send-code` choice — avoids burning SMS credit when the user prefers TOTP.
- Lost-device recovery, all three stacked (decision #3):
  1. Recovery codes — already built, fast path.
  2. Self-service email reset — link to the verified email held behind a 24–72h delay with a
     "wasn't you? cancel here" security alert during the window (default when codes are lost).
  3. Platform-admin override — last resort after out-of-band verification, own audit trail
     (`Action: "Mfa.AdminOverrideDisabled"`, evidence note in `metadata`).
- Write `docs/auth.md` (decision #10): token lifecycle, rotation, challenge flow, the three
  recovery paths.
- A project then flips `AppSettings.MfaFeatureEnabled` (and requires verified email via
  Phase 2's switch) when it's ready.

**Scope — frontend**: per-channel enable/confirm UI in account settings, recovery-code
display/download, the delayed-reset request + cancel screens.

**Out of scope**: new MFA channels; `MfaFeatureEnabled` stays a per-project switch, not
flipped in the starter.

**Depends on**: Phases 2, 6, 7 (email, SMS, push providers real). TOTP needs no provider —
explicitly re-verify it end-to-end here anyway (enable → scan → challenged login → disable).

**Exit criteria**
- A real user can enable any of Email, SMS, Push, or TOTP and complete a real login
  challenge end-to-end.
- All three recovery paths implemented and tested; `docs/auth.md` written.
- Tests green, `docs-sync` + `api-collection-sync` run, tagged release of the starter.

**Status: partly done** (the part that needs no provider credentials). Built: recovery codes are accepted
on every channel (a user whose only method is Email/SMS/Push can sign in with one through the Totp entry,
which needs no delivery service) and are issued when an immediately-active channel (Email/Push) is the first
one switched on; turning off TOTP no longer deletes the codes while another channel is on (they go with the
last channel); `GET /account/mfa` reports the caller's enabled channels, recovery codes left and what can be
enabled; confirm/disable/regenerate are rate-limited (`auth` policy); `MfaChannelEnabled` is logged for Email
and Push too. Client: the account Two-factor tab shows per-method status, TOTP QR code + manual key, recovery
code copy/download, re-auth disable and regenerate; the sign-in challenge screen has channel choice, send-code
with cooldown, a recovery-code entry and, per decision #2, **auto-sends** when the account's only method is one
delivered channel (done in the client, not in login, so `POST /auth/login` never calls a provider). Platform-admin
override is the existing `POST /platform/users/{id}/mfa/reset` (logged as `MfaReset`, not the
`Mfa.AdminOverrideDisabled` name above). `docs/backend/auth.md` written. **Still open**: path 2 (self-service
email reset with a 24-72h delay and cancel link; needs a pending-request table, so a migration) and real
SMS/WhatsApp/Push end-to-end checks (need provider credentials; the client lists these channels only while
`GET /me/policy` offers them).

---

## Phase 9 — Social login — Google

**Goal**: first external sign-in provider, on the design already sketched — Google first;
GitHub and Facebook each become their own follow-on phase **if a project wants them** (same
shape as this one).

**Scope — backend**
- New `ExternalLogin` entity (`UserId`, `Provider`, `ProviderUserId`, `Email`) — distinct from
  `AppIntegration`, which stores provider credentials, not user sign-in identity.
- `GET /api/v1/auth/external/{provider}` (redirect) + `GET /api/v1/auth/external/{provider}/callback`
  — validate `state` (CSRF), read the provider's `email_verified` claim, auto-link to an
  existing `User` only when the provider confirms the email is verified; otherwise create a
  new `User` (same shape as normal registration).
- Issue the same JWT + refresh-cookie pair as normal login via `ITokenIssuanceService`.
- Account linking: `GET /api/v1/account/external-logins` + `DELETE .../{provider}` — block
  unlinking the user's only login method (no password set).
- Security rules: redirect URIs allowlisted per provider app config (never accept an arbitrary
  `redirect_uri`); `state` generated per request and checked on callback; never auto-link on
  unverified email.

**Scope — frontend**: a real "continue with Google" button + callback handling, and a
linked-providers section in account settings. (The old placeholder social buttons were
removed 2026-11-02 — nothing to reuse.)

**Out of scope**: GitHub and Facebook — see the phase note above; provider credentials stay
per-project config/integration rows.

**Depends on**: nothing.

**Exit criteria**
- Real Google round-trip (new account + link to existing) verified; unlink guards hold.
- Tests green, `docs-sync` + `api-collection-sync` run, tagged release of the starter.

---

## Phase 10 — WhatsApp notification channel

**Goal**: wire `NotificationChannel.WhatsApp` to a real provider — `TwilioWhatsAppSender` +
the `WhatsApp:Provider` switch exist (sharing the `twilio` integration row); templates and
delivery resilience do not.

**Scope — backend**
- Notification templates per `NotificationType` with placeholder substitution.
- Retry / dead-letter handling for failed sends — a simple outbox table is enough at this
  scale; no queue broker.
- Real sends against Twilio's WhatsApp sandbox.

**Scope — frontend**: none beyond what notifications already have.

**Out of scope**: paid-channel metering/wallet — no billing plans exist (old Phase 8.8
decision); revisit only if monetization is decided. A second WhatsApp provider.

**Depends on**: Phase 6 (same Twilio account/credentials row).

**Exit criteria**
- Real WhatsApp sends succeed against the Twilio sandbox; failures land in the outbox and
  retry.
- Tests green, `docs-sync` + `api-collection-sync` run, tagged release of the starter.

**Status (code side done; sandbox send open)**: `POST /notifications/send` with the WhatsApp flag (`channels` + 8) queues a
`NotificationOutboxMessage` per recipient with a usable phone number (migration `AddNotificationOutbox`), rendered from per-type
templates; the tracked `NotificationOutboxDispatch` job (`…1940`, every minute) and an immediate Hangfire job send them through the
existing strategy dispatcher, retry transient failures with backoff (1 min, 5 min, 30 min, 2 h, 6 h) and dead-letter permanent ones or
the 5th failure. `TwilioWhatsAppSender` is hardened (E.164 `whatsapp:` addressing, classified `WhatsAppSendException`, no secrets in logs).
The frontend compose form gets a WhatsApp checkbox (shown only while the WhatsApp service is active). Deviations: no outbox admin
view or requeue endpoint (the plan does not ask for one); WhatsApp template messages for the 24-hour window are not built. The one
open exit criterion is a real send against the Twilio sandbox, which needs credentials.

---

## Phase 11 — Workspace branding / settings

**Goal**: per-workspace customization — display name, logo, timezone, currency — on top of
the flat-workspace model.

**Scope — backend**
- `GET /api/v1/workspaces/mine/settings` + `PUT` — logo URL, timezone, currency, display name
  (columns on `Workspace`, workspace-admin gated).
- Logo upload can reuse the existing image pipeline + `IFileStorageService` rather than a new
  mechanism.

**Scope — frontend**: a workspace settings section for workspace admins.

**Out of scope**: per-workspace policy/engine toggles (decision #18 — deferred).

**Depends on**: nothing (Phases 1/4 make the logo-upload path nicer but aren't required).

**Exit criteria**
- Settings round-trip end-to-end, scoped to admins of that workspace only.
- Tests green, `docs-sync` + `api-collection-sync` run, tagged release of the starter.

---

## Phase 12 — Invite management (list / resend / revoke)

**Goal**: workspace invites already create/preview/accept; this phase lets admins actually
*manage* them.

**Scope — backend**
- `GET /api/v1/workspaces/{id}/invites` — pending invites for that workspace (workspace-admin).
- Resend (new token, fresh 7-day expiry, re-email) and revoke (`DELETE`) actions.
- Leave the public preview/accept contract untouched.

**Scope — frontend**: pending-invites list with resend/revoke in the members UI.

**Out of scope**: the invite *send* flow itself and the accept flow — both already built.

**Depends on**: Phase 2 (resend is only useful once real email sending exists).

**Exit criteria**
- List shows pending invites, resend produces a working fresh link, revoke kills an
  outstanding token — all test-covered.
- Tests green, `docs-sync` + `api-collection-sync` run, tagged release of the starter.

---

## Phase 13 — Per-workspace API keys

**Goal**: server-to-server authentication separate from user JWTs — for a project's
backend-for-frontend or external system integrations.

**Scope — backend**
- `ApiKey` entity per workspace — hashed at rest like refresh tokens, shown once at creation,
  scoped/revocable, `CreatedBy`/`RevokedAt` tracked.
- `POST /api/v1/workspaces/mine/api-keys` + list/revoke (workspace-admin).
- An authentication handler accepting `X-Api-Key` that maps to the workspace + creating user
  with deliberately limited rights — never full user privileges.

**Scope — frontend**: create/list/revoke UI in workspace settings.

**Out of scope**: key rotation policies, per-endpoint ACLs on keys (start minimal).

**Status: done.** Built as specified with these decisions: scopes are a read-only allow-list (`activity.read`, `changelog.read`) and a key's effective permissions are its scopes intersected with its creator's live permissions; the `X-Api-Key` scheme is opt-in per action (`[AcceptsApiKey]`: `GET /activity`, `GET /changelog[/{id}]`, `GET /api-key/me`), never a default scheme; a `apiKeys` feature switch gates create/list and kills key use; key management is under `/workspaces/mine/api-keys` and UI is in the manage-workspace drawer. Details in `docs/backend/CLAUDE.md` ("Per-workspace API keys").

**Depends on**: nothing.

**Exit criteria**
- A minted key authenticates a server call and nothing more than its scope; revoked keys die
  immediately — test-covered.
- Tests green, `docs-sync` + `api-collection-sync` run, tagged release of the starter.

---

## Phase 14 — Outbound webhooks

**Goal**: let a workspace subscribe an HTTPS endpoint to platform events (`user.created`,
invite accepted, etc.).

**Scope — backend**
- `WebhookSubscription` per workspace: URL, event-type list, secret.
- A delivery worker that POSTs an HMAC-signed payload (signature header + timestamp for
  replay protection), retries with backoff, and records delivery attempts.
- Management endpoints under the workspace-admin surface; event catalog documented.

**Scope — frontend**: subscription management UI + recent-deliveries view.

**Out of scope**: inbound webhooks, a full event-bus refactor — hook the dispatcher where
`ActivityLogService` events are already emitted.

**Status: done.** Delivered as `WebhookSubscription` / `WebhookDelivery` (outbox) / `WebhookDeliveryAttempt`, an
immediate per-delivery Hangfire job plus the tracked per-minute `WebhookDeliveryDispatch` job for retries, HMAC-SHA256
signature (`X-Webhook-Signature: v1=<hex>` over `timestamp.body`), a send-time SSRF guard that pins the connection to the
validated IP, a one-time secret, a test-event action, delivery log endpoints and a Webhooks section in the manage-workspace
drawer. Deviations from the sketch: no new permission or feature key (workspace-admin handler gate like invites), event
types limited to the 11 listed in `docs/backend/CLAUDE.md` (mapped from existing activity-log entries). See
`docs/backend/CLAUDE.md` "Outbound webhooks".

**Depends on**: nothing.

**Exit criteria**
- A real subscription receives a signed delivery for a real event; bad endpoints retry then
  dead-letter — test-covered.
- Tests green, `docs-sync` + `api-collection-sync` run, tagged release of the starter.

---

## Phase 17 — Standalone workspace suspend / reactivate

**Goal**: an explicit platform-admin "suspend this workspace" action — `Workspace.IsActive`
and the login/switch refusal (`Auth.WorkspaceDeactivated`) already exist but today only flip
as a side effect of deactivating a user who admins the workspace.

**Scope — backend**
- `POST /api/v1/workspaces/{id}/suspend` + `/reactivate` — platform-admin only,
  activity-logged; reuses the existing `IsActive` enforcement points.
- Decide and document the interaction with the existing user-deactivation cascade (suspension
  state must not fight the cascade — e.g. a reactivated user doesn't silently un-suspend a
  workspace suspended directly).

**Scope — frontend**: suspend/reactivate action on the platform-admin workspaces console.

**Out of scope**: changing the existing cascade behaviour itself.

**Depends on**: nothing.

**Status: done** (owner decision: suspension is its own flag). `Workspace.IsSuspended` / `SuspendedAt` /
`SuspendedBy` / `SuspensionReason` (migration `WorkspaceSuspension`), separate from `IsActive`, which only the
user-deactivation cascade writes: reactivating a user never lifts a suspension, suspending never touches a
user row, reactivating a workspace never undoes the cascade. Access is refused through the one in-memory rule
`Workspace.IsUsable`. A platform admin cannot suspend the workspace they are working in. See
`docs/backend/CLAUDE.md` "Workspace suspension".

**Exit criteria**
- Direct suspend blocks login/switch for all members; reactivate restores; cascade interplay
  specified and test-covered.
- Tests green, `docs-sync` + `api-collection-sync` run, tagged release of the starter.

---

## Phase 18 — Session-rotation anomaly signal (optional)

**Goal**: surface per-session refresh-token rotation counts as an anomaly signal (decision #9)
— e.g. "340 rotations in 2 hours" — as a small admin/security view. **Optional** — schedule
only if there's appetite; no schema change needed (`RefreshToken.SessionId` already carries
the data).

**Scope — backend**: read-only query + endpoint (e.g. rotations per session over a window)
exposed to platform admins.

**Scope — frontend**: a small security dashboard view.

**Out of scope**: automated lockout on the signal — detection only; response stays manual.

**Built (as shipped)**: the signal is computed from the existing `RefreshToken` rows (no migration) by `SessionAnomalyRule` — client family change, rotation burst (30 in 2 h), network hopping (3 addresses in 24 h). It is logged (`SessionAnomalyDetected`), raises a security alert once per newly crossed reason and shows as a flag in the user's own session list (`GET /account/sessions`). The platform-admin rotations view above was not built; response stays manual.

**Depends on**: nothing.

**Exit criteria**
- If built: view shows real rotation data, test-covered, docs-sync + api-collection-sync run,
  tagged release.

---

## Phase 19 — Security checkup & hardening audit (last)

**Goal**: a deeper security pass re-auditing everything built since the starter's original
hardening (old Phase 4), plus closing the specific `notes.md` gaps. Deliberately last — it
re-checks the largest surface (media storage, MFA, social login, multi-tenant essentials).

### Checklist
1. **SQL injection** — zero raw/concatenated SQL; every query parameterized EF LINQ (`grep`
   `FromSqlRaw`/`ExecuteSqlRaw` and verify each is parameterized, not interpolated).
2. **Race conditions** — refresh-token rotation must be atomic; check-then-act gaps on
   toggles/double-submits get optimistic concurrency (`xmin`) or row-locking transactions.
3. **Authorization coverage** — every endpoint added since the original hardening has a
   policy attribute *and* a handler-level scope/level re-check — attributes alone don't
   suffice.
4. **`RevokedReason` on `RefreshToken`** (decision #5) — `RotatedOut` / `UserRevoked` /
   `BreachCascade` / `Deactivated`; only a `RotatedOut` replay triggers the full breach
   cascade + security alert; deliberate revokes fail cleanly with a normal 401.
5. **Rotation grace window** (decision #8, backend half) — a ~10s window where replaying the
   immediately-previous token idempotently re-serves the already-issued pair; a genuine
   stolen-token replay outside the window still trips the cascade.
6. **Device/IP binding on refresh** (decision #6) — soft alert only on substantial drift
   (security alert, not rejection — WiFi↔cellular false positives, and a same-network
   attacker is unaffected anyway).
7. **New-device login alert** (decision #7) — diff login IP+UserAgent against the user's last
   N `RefreshToken` rows; alert via `ISecurityAlertDispatcher` on no match.
8. **OAuth callback validation** — `state` CSRF check, redirect-URI allowlist, no auto-link
   on unverified email (Phase 9's rules re-verified).
9. **Rate limiting** — extend beyond `/auth/*` to notification-send, invite-send, and any
   enumeration-abusable endpoint.
10. **Dependency vulnerabilities** — the weekly `security.yml` scan green; any flagged package
    resolved.
11. **File upload security** — Phase-1 ownership checks and the magic-byte/re-encode pipeline
    hold against every upload surface (avatars, icons, workspace logos, WhatsApp media).
12. **OWASP API Top 10 pass** — BOLA, broken auth, excessive data exposure, missing
    rate-limiting, mass assignment, misconfiguration, injection, asset management, logging.
13. **Concurrency/load test** — hammer a hot endpoint (login, notification send, invite
    accept) and confirm no double-processing.
14. **High-risk features re-audit** — support sessions and support users (S6),
    API keys (Phase 13), webhooks (Phase 14) each get a named pass/fail.

**Status (focused pass done, not signed off)**: the report is `docs/security-checkup.md`. Item 1 (SQL injection) verified by grep: no raw SQL in production code. Done in code with tests:
items 2 (atomic one-time-code attempts; the refresh rotation itself was already atomic), 3 (live permission check in
the policy handler, changelog writes platform-admin only), 4 (`RevokedReason`), 5 (grace window, with a deviation: a
replay inside the window is a plain 401, not a re-served pair, because only hashes are stored), 6 (covered by the
Phase 18 alert-only signal), 7 (new-device alert, user-agent family only, not IP), 9 (rate limits on invite lookup and
accept, invite-send and notification-send), 11 (upload surfaces re-read, no finding) and 14 (named pass for support
sessions, API keys and webhooks, no finding). Item 8 (Google `nonce`) is done. Not done: 10 beyond the NuGet scan,
12 and 13 in part (OWASP ZAP scan as an admin session and a local load and concurrency test, run 2026-12-04; still open: the scan as a non-admin role and as an API-key caller, a capacity test on real hardware, a decision on the remaining Lows), and the exit criteria
(sign-off file name differs, no release tag, no Bruno/Postman sync needed because no endpoint changed). Open lows are
listed in the report.

**Depends on**: every phase above — it exists to audit them.

**Exit criteria**
- Every checklist item has a documented pass/fail with remediation for any fail; no open
  high-severity finding.
- Written sign-off committed (`docs/security-checkup-<date>.md`).
- Tests green, `docs-sync` + `api-collection-sync` run, tagged release of the starter.

---

## Old phase → new phase map

| Old phase | Status → new phase |
|---|---|
| 1–8, 8.5, 8.7, 8.8 | Done — see "Already built" |
| 9 Staging deployment | Removed — deployment is per tenant project; `deploy/staging/` kept as a reference example |
| 10 Initial production launch | Removed — same reason |
| 11 Cloudflare media storage | Phase 4 |
| 12 Username login | Phase 5 |
| 13 Email sender & verification | Phase 2 (Resend provider config already landed) |
| 14 Phone number & SMS | Phase 6 |
| 15 Push notifications | Phase 7 |
| 16 Two-factor rollout | Phase 8 |
| 17 Social login | Phase 9 (Google; GitHub/Facebook each their own later phase if wanted) |
| 18 WhatsApp channel | Phase 10 |
| 19 Identity/membership split | Done — see "Already built" |
| 20 Multi-tenant SaaS essentials | Split: item 1 → Phase 11; item 2 remainder → Phase 12 (send/preview/accept already done); item 3 → done via invites; items 4–8 → Phases 13–17; item 9 → Phase 18 |
| 21 Security checkup & audit | Phase 19 |
| 22 Full production rollout | Removed — deployment is per tenant project |

New phases introduced with no old counterpart: Phase 1 (file storage fixes — from the
2026-11-02 storage review) and Phase 3 (forgot/reset password — the frontend's calls 404
today).
