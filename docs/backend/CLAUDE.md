# CLAUDE.md

Guidance for Claude Code when working in this repository. These instructions override default behaviour — follow them exactly.

---

## Starter vs inheriting app

This repo is the **reference template** — projects copy it and then diverge. Keep that split in mind:

- **An inheriting app is expected to change:** project/namespace names, `Jwt:Issuer`/`Audience`, `ConnectionStrings:CoreDb`, `Seed:*`, CORS origins, provider switches (`*:Provider`) and `AppIntegration` credentials, the DB name and `run-starter.bat` values — then its own domain slices on top.
- **An inheriting app is expected to keep:** the architecture rules below (CQRS, Result, pipeline order, CallerContext, PermissionCatalog, stable seed GUIDs, both `dotnet ef` flags), the auth/session/credentials model, and the docs/collection sync skills.
- **Features in the Plan.md roadmap stay "Coming soon" until their phase ships.** Do not document them as working in README/CLAUDE.md, and do not add endpoints/collections for them ahead of the phase. When a phase lands, update both docs + collections in the same change (the repo's standing rule).

---

## Inheriting this starter into a new project

The two starters (`dotnet-backend-starter`, `react-admin-starter`) stay separate and are the source of truth. The owner chooses one or two repositories per project — ask if it was not stated. Inherit from `stage`. Full commands: README → "One repository or two". This section takes precedence over older notes about how to copy the starter or where to take updates from.

- **One repository:** `git subtree add --squash` the starters into `backend/` and `frontend/`. Move workflows to the root `.github/workflows/` (unique names, path filters, working directories), fix deployment paths and `run-starter.bat`, and add a root `CLAUDE.md`. Updates: `git subtree pull --squash` on a `chore/starter-update` branch, merged with a merge commit (never squash or rebase). The apps still run separately: serving React from .NET is not built into the starters yet.
- **Two repositories:** clone each starter (keep the history), rename its remote to `upstream`, disable pushing to it, and add the project's own `origin`. Updates: `git fetch upstream`, then `git merge upstream/stage` on a `chore/starter-update` branch.
- **After every update:** resolve conflicts keeping project behaviour, then build and test. Check EF Core migrations (`has-pending-model-changes`, both `dotnet ef` flags) and apply them to a fresh database.
- **Fixes back to the starter:** one isolated `fix(starter):` commit without project code. One-repository project: `git format-patch -1 <sha> --relative=backend`, then `git am -3` in the starter. Two repositories: fetch the project and `git cherry-pick`. Open a pull request into the starter's `development`; projects receive it once it reaches `stage`. Never use `git subtree push` or merge a project branch into a starter.

---

## Quick Commands

```bash
# Build everything
dotnet build

# Run the API (dev mode, hot reload)
dotnet run --project Core.Api

# Run all tests (requires Docker for Testcontainers)
dotnet test

# Run a single test class
dotnet test Core.Test --filter "FullyQualifiedName~RefreshTokenTests"

# EF Core migrations — always supply both flags
dotnet ef migrations add <Name>   --project Core.Infrastructure --startup-project Core.Api
dotnet ef database update         --project Core.Infrastructure --startup-project Core.Api
dotnet ef migrations list         --project Core.Infrastructure --startup-project Core.Api
dotnet ef migrations remove       --project Core.Infrastructure --startup-project Core.Api
```

OpenAPI spec (Development + Staging): `GET /openapi/v1.json`
Swagger UI (Development + Staging): `GET /swagger` — browsable page over the same spec, with a bearer-token
"Authorize" button (added via `BearerSecuritySchemeTransformer` in `Core.Api/OpenApi/`) so
permission-gated feature endpoints can be tried out directly. Generated automatically from
every controller — no per-endpoint registration needed, new controllers/actions just appear.
Health — liveness: `GET /health`
Health — readiness: `GET /health/ready`

---

## Architecture

Clean Architecture — 4 layers. Dependency rule: **Api → Application ← Infrastructure**, both depending on Domain. Nothing in Domain references any framework.

```
Core.Api             Controllers, middleware, auth policies, DI root
Core.Application     CQRS handlers, validators, pipeline behaviors, interfaces
Core.Infrastructure  EF Core, PostgreSQL, JWT, hashing, repos, file storage
Core.Domain          Entities, value objects — zero framework deps
Core.Test            Integration tests (Testcontainers PostgreSQL)
```

---

## CQRS — Adding a Feature

Every operation is a **Command** (write) or **Query** (read). Both return `Result` or `Result<T>`. Never throw across layer boundaries.

Feature folder layout:
```
Core.Application/Features/<Domain>/
  Commands/<ActionName>/
    <ActionName>Command.cs              # record : ICommand / ICommand<T>
    <ActionName>CommandHandler.cs
    <ActionName>CommandValidator.cs     # FluentValidation
  Queries/<QueryName>/
    <QueryName>Query.cs                 # record : IQuery<T>
    <QueryName>QueryHandler.cs
    <QueryName>QueryValidator.cs
```

MediatR pipeline (every request, ten behaviors):
1. `UnhandledExceptionBehavior` — catches unexpected exceptions
2. `LoggingBehavior` — logs request name and outcome
3. `ValidationBehavior` — runs FluentValidation; short-circuits with `Result.Failure` on errors
4. `CapabilityBehavior` — refuses with 403 `Feature.Disabled` when the capability named by `[RequiresCapability(...)]` (or returned by `ICapabilityRequest.GetRequiredCapability()` for channel-specific requests) is off, i.e. its delivery service isn't active
5. `FeatureBehavior` — refuses with 403 `Feature.Disabled` when the registry feature named by `[RequiresFeature(FeatureRegistry.Keys.X)]` is off for the caller (platform, organisation or membership switch, via `IFeatureGate`). Platform admins and support sessions are never refused
6. `EmailVerificationBehavior` — blocks `IRequireVerifiedEmail` commands until the caller's email is verified (stands down when the policy's `RequireEmailVerification` is off, which includes email being inactive)
7. `EmailVerificationEnforcementBehavior` — S9 sign-in gate: while the policy requires verification and the caller has an unverified email, blocks every request with 403 `Auth.EmailVerificationRequired` except `IAllowDuringEmailVerification` ones (verify code, resend, correct email, refresh, logout, profile and policy reads). Never gates a username-only user, a platform admin or a support session
8. `CredentialsChangeEnforcementBehavior` — blocks ALL requests while `User.MustChangeCredentials` is set, except `IAllowDuringCredentialsChange` ones (the initial-credentials rotation, refresh, logout)
9. `PasswordChangeEnforcementBehavior` — second, "password only" level: blocks every request with 403 `Auth.PasswordChangeRequired` while `CallerContext.MustChangePassword` is set, except `IAllowDuringPasswordChange` ones (change password via either endpoint, set/clear the organisation requirement, refresh, logout)
10. `SupportSessionRestrictionBehavior` — refuses `IForbiddenInSupportSession` requests (own password/email/MFA/deactivation, starting another support session) with 403 `Auth.SupportSessionRestricted` while the token is a support-session token

---

## Result Pattern

```csharp
// Producing
return Result<Guid>.Success(entity.Id);
return Result.Failure(Error.NotFound("User.NotFound", "User not found."));
return Result.Failure(Error.Conflict("User.EmailTaken", "Email already registered."));
return Result.Failure(Error.Forbidden("User.NotInScope", "Outside your workspace."));

// Error types → HTTP status codes
// ErrorType.Validation  → 422
// ErrorType.NotFound    → 404
// ErrorType.Conflict    → 409
// ErrorType.Unauthorized→ 401
// ErrorType.Forbidden   → 403
// ErrorType.Failure     → 500

// Consuming in controllers
var result = await _mediator.Send(command);
return this.ToActionResult(result);         // ResultToActionResultMapper extension
```

---

## Date/Time Conventions

- **Every timestamp is stored and transmitted in UTC.** Never `DateTime.Now`/`DateTime.Today` —
  always `DateTimeOffset.UtcNow`. The database never stores a timezone; the frontend converts
  UTC to the viewer's local timezone for display.
- **Every `DateTimeOffset` in an API response is serialized as `ddMMyyyy HH:mm:ss`, always UTC** —
  enforced globally by `DateTimeOffsetFormatConverter` (`Core.Api/Common/Serialization/`),
  registered once in `Program.cs`'s `AddJsonOptions`. No per-DTO formatting needed; it applies
  to every command/query response automatically, including `DateTimeOffset?`.
- **Date-only fields stored as free-text strings** (e.g. `User.DateOfBirth`) aren't real
  `DateTimeOffset`s, so the converter doesn't reach them — their format is enforced explicitly
  via `Core.Application/Common/Validation/DateFormats.DateOnlyPattern` (`ddMMyyyy`, no
  separators) in the relevant FluentValidation validator.

---

## Authentication & Authorization

### JWT + Refresh Token rotation
- Login → short-lived access token (body, `Jwt:ExpiresInMinutes` = 15) + long-lived refresh token (HttpOnly cookie, `Path=/api/v1/auth`)
- Cookie: `HttpOnly`, `SameSite=Strict`, `Secure` in production — JavaScript can never read it
- Refresh tokens stored as **SHA-256 hash** in `RefreshTokens` table, never plain text
- Every `/auth/refresh` revokes the old token and issues a new pair (rotate-on-use)
- **Reuse of a refresh token that was ROTATED OUT** (Phase 19) is treated as a stolen-token signal: every refresh-token row records why it was revoked (`RefreshToken.RevokedReason`: `RotatedOut`, `UserRevoked` for logout/sign-out-a-device/password or MFA reset, `BreachCascade`, `Deactivated`; null on rows from before the column reads as `RotatedOut`). Only a `RotatedOut` replay that arrives more than 10 seconds after the rotation (`RotationGraceWindow`) makes `RefreshCommandHandler` revoke every session for that user (`RevokeAllForUserAsync` with `BreachCascade`) and send the `SessionBreachDetected` alert; any other replay (deliberately revoked, or inside the grace window: a second tab or a retry) is a plain 401 with no cascade and no alert. The grace window does not re-serve the pair already issued (only hashes are stored); it just refuses without punishing the user
- Refresh tokens carry a stable `SessionId` (copied forward on every rotation, embedded as the `sid` claim) so `GET /account/sessions` can list devices and mark which one is current
- **Session-rotation anomaly signal (Phase 18)** — detection only, never a refusal and never a sign-out. One pure rule, `SessionAnomalyRule` (`Core.Application/Common/`), reads the rotation chain of ONE session (the `RefreshToken` rows sharing a `SessionId`, their `IpAddress`/`UserAgent`/`CreatedAt`, last 24 h; no schema change) and returns reasons: `UserAgentChanged` (two client families in the window; digits are stripped so a browser version bump is not a change), `RotationBurst` (30 or more rotations in 2 h; an access token lives 15 min), `NetworkHopping` (3 or more distinct addresses in the window; one address change is ordinary). `RefreshCommandHandler` reads the chain before minting the replacement row and acts only on reasons the rotation itself newly causes (`SessionAnomalyRule.NewReasons`, so each is reported once): activity row `SessionAnomalyDetected` (entity `Session`, metadata `{ reasons }`, no raw IP/agent) plus `SecurityAlertType.SessionAnomalyDetected` through `ISecurityAlertDispatcher` (same capability gating as every alert: in-app always, email/SMS only when those services are active). Any failure in this path is logged and swallowed. `GET /account/sessions` evaluates the same rule per active session and returns `isSuspicious` and `anomalyReasons` (own sessions only; `IRefreshTokenRepository.GetRotationSamplesAsync` is scoped to the caller's user id). The thresholds are constants in the rule. There is no platform-admin rotation view (the Plan's optional admin dashboard is not built).
- Refresh tokens also carry `CurrentWorkspaceId` (nullable, ON DELETE SET NULL) — the session's current workspace, set at login (`User.LastWorkspaceId` if usable, else oldest active membership), copied forward on every rotation, and rewritten by `POST /auth/switch-workspace`. Because it lives on the session token, two devices of the same user can sit in different workspaces at once — switching on one does not move the other. `User.LastWorkspaceId` records the fallback for the next login/refresh when the pointer is null or no longer usable.
- Logout revokes the token and clears the cookie
- **Native clients**: `X-Client: native` without an `Origin` header (`Core.Api/Common/NativeClientMode.cs`) puts the refresh token in the response body instead of the cookie and reads it from the request body. Every endpoint that issues a refresh token must honour it (`AuthController`, and `PlatformController` revoke-all)

### Forced credentials rotation
- `User.MustChangeCredentials` — seeded `true` on the first platform admin (the `admin@example.com`/`Admin@1234` pair is public knowledge) so the first login must rotate the credentials before doing anything else. Login/refresh responses and the JWT carry a `must_change_credentials` UX hint; enforcement is always server-side.
- While the flag is set, `CredentialsChangeEnforcementBehavior` rejects every request with 403 `Auth.CredentialsChangeRequired` and the notifications hub refuses the connection — the flag is re-read from the DB per request, so the next call succeeds the moment it clears. The `IAllowDuringCredentialsChange` allow-list is exactly `ChangeInitialCredentialsCommand`, `RefreshCommand`, `LogoutCommand`.
- `POST /api/v1/account/credentials/initial` `{ newEmail, newUsername, currentPassword, newPassword }` is the **only** flag-clearing call: it changes the email, the username and the password in one save. Errors: 401 `Auth.InvalidCredentials`, 409 `User.EmailTaken`, 409 `Username.Taken`, 422 `Username.Invalid`/`Username.Reserved`, 409 `Auth.CredentialsChangeNotRequired`, 422 `Validation.Failed` (password policy, email format, plus `Auth.EmailUnchanged`/`Auth.PasswordUnchanged` field errors when either value equals the current one).
- The seeded admin must change **both** its email and its password — re-submitting the seeded pair is a 422, and the ordinary `ChangePassword`/`UpdateMySecurity`/`ChangeEmail` paths are blocked while flagged and no longer clear the flag. `ChangePassword` and `UpdateMySecurity` also reject new == current (`Auth.PasswordUnchanged`) for every user.

### Forced password change (password only)
`User.MustChangePassword` is set when an admin creates (`CreateUser`) or resets (`ResetPassword`) a user who belongs to a **Managed** organisation; it is cleared by `ChangePassword`/`UpdateMySecurity`/`ChangeInitialCredentials`. `User.PasswordChangedAt` records every password set (registration, change, reset, first credentials; null = unknown for older accounts). `Workspace.PasswordChangeRequiredSince` (Managed only, set by `POST /api/v1/workspaces/{id}/password-change-required { required }`, platform admin or workspace admin, activity-logged) forces every member of the session workspace whose `PasswordChangedAt` is **before** it; null `PasswordChangedAt` is never "older", clearing the stamp frees everyone, Personal organisations are never forced by it. One rule, `PasswordChangeRule.IsRequired`, evaluated in `CallerContextService` per request from already-loaded data (no extra query); login/refresh responses carry a `mustChangePassword` UX hint and the access token a `must_change_password` claim (hint only, set at issuance), enforcement is server-side. Password complexity rules still come from `PasswordPolicy:*` options (a per-organisation override is not built).

### Usernames
All username rules live in `Core.Domain/Identity/UsernameRules.cs` (format 3–50 of letters/digits/`.`/`_`/`-`, reserved list, normalization, suggestions); every write path (`Register`, `CreateUser`, `UpdateUser`, `ChangeInitialCredentials`, `RestoreUser`) goes through it plus `UsernameChecks`. `User.Username` is the display form; `User.UsernameNormalized` is kept in sync by the setter (never write it directly) and backs a unique partial index over non-deleted rows. Sign-in treats an identifier containing `@` as an email, anything else as a username, with the same generic 401 on every failure. Saves that can touch a username use `IUserRepository.SaveChangesAsUsernameResultAsync` so a lost race becomes 409 `Username.Taken`.

### Optional email (username-only users)
`User.Email` is nullable (unique index unchanged: PostgreSQL ignores NULLs). Only a platform admin creates such a user: `CreateUser` accepts a missing email when a `username` is given (neither = 422). Self sign-up and invites still require an email. A user with no email signs in by username; the token has no `email` claim and `CallerContextService` needs only the user id (it used to reject a caller whose token carried no email, which would have locked every username-only user out). `CallerContext.Email` is `string?` with `HasEmail`; `EmailVerificationBehavior` exempts a caller with no email (nothing to verify, never locked out); Email MFA is refused 409 `Mfa.EmailRequired`, verification resend 409 `Email.NotSet`; the security-alert email leg is skipped; TOTP enrolment labels the account with the username; profile, export, user list, workspace members and the activity feed return a null email. Password reset by email is naturally unavailable until S10.

### Multi-channel MFA
- Channels: `MfaChannel` enum — `Totp`, `Email`, `Sms`, `WhatsApp`, `PushNotification`. Per-channel flags live on `User.Mfa` (`MfaSettings` — its own table, one row per user, `UserId` is both its PK and its FK to `Users.Id`; accessed in code as `user.Mfa.IsTotpMfaEnabled`/`IsEmailMfaEnabled`/`IsSmsMfaEnabled`/`IsWhatsAppMfaEnabled`/`IsPushMfaEnabled`) plus `user.Mfa.PreferredMfaChannel`. Every `IUserRepository` method that returns a full `User` includes `Mfa` — a repository method that forgets `.Include(u => u.Mfa)` surfaces as an immediate `NullReferenceException` on first access rather than silently masking real data.
- Login (`POST /auth/login`) short-circuits into an MFA challenge whenever any channel is enabled — no access/refresh tokens are issued yet, just a 5-minute, single-use (consumed on a successful verify, Phase 19) challenge JWT signed with a **distinct `aud=mfa-challenge`**, so the normal JwtBearer pipeline rejects it everywhere except the two endpoints that validate it manually. It carries `available_channels`/`preferred_channel` claims for the client's convenience only — **never trusted server-side**; `SendMfaCodeCommand`/`VerifyMfaCommand` always re-check the live `User` row, since a channel can be disabled in the window between challenge issuance and use.
- `POST /auth/mfa/send-code` generates a 6-digit code (hashed, 5-min expiry, stored in `MfaOneTimeCodes`) and dispatches it via `INotificationDispatcher` → the matching `INotificationStrategy` (Email/Sms/WhatsApp/Push, each wrapping an `I*Sender`). `Totp` is rejected here (`Mfa.TotpNotDispatchable`) — it's computed locally by the authenticator app, never sent.
- `POST /auth/mfa/verify` validates a TOTP code (via `ITotpService`/`ITotpSecretProtector`) or a recovery code, or a dispatched `MfaOneTimeCode` for the other channels, then issues the real token pair via `ITokenIssuanceService`.
- Sms/WhatsApp deliver only to a number confirmed by an SMS code, which is then locked while the channel is on (see "Phone confirmation by SMS and the MFA number lock").
- Setup: `POST /account/mfa/enable` (Totp/Sms/WhatsApp need a follow-up `POST /account/mfa/confirm`; Email activates immediately once `EmailVerified`; Push activates immediately once a push device is registered (`POST /account/push-devices`) or the older `DevicePushToken` is set). `POST /account/mfa/disable` is re-auth gated (password or a valid code) and cascades to revoking every refresh token. `POST /account/mfa/recovery-codes/regenerate` is likewise re-auth gated — deliberately a POST, not a GET, since it invalidates the previous set.
- **Recovery codes work on every channel** (Phase 8): 8 single-use codes (10 hex characters, hashed) belong to the account's MFA as a whole. `POST /auth/mfa/verify` accepts one on the `Totp` entry even when TOTP itself is not enabled (a user whose only method is Email/SMS/Push; no delivery service needed, so it works when that service is the broken part), and as a fallback after a wrong one-time code on any other channel. A user with no channel enabled is refused (`Auth.InvalidMfaChallenge`). Email and Push switch on without a confirm step, so `EnableMfaCommand` issues the set itself when none is unused and returns it once as `recoveryCodes` (null otherwise); Totp/SMS/WhatsApp still get it from confirm. Disabling TOTP keeps the codes while another channel is on; they are removed with the last channel.
- `GET /account/mfa` (authenticated, not email-gated) returns the caller's own state for the account page: `enabledChannels`, `preferredChannel`, `recoveryCodesRemaining`, `hasPhoneNumber`, `hasDevicePushToken`, `hasEmail`. Whether a channel is usable at sign-in is still the policy's business (`GET /me/policy`). `confirm`, `disable` and `regenerate` use the shared `auth` rate limit (per client IP).
- Auto-send (Plan decision #2) is a client rule: when the challenge offers exactly one channel and it is not Totp, the sign-in screen calls `send-code` itself; with several channels the user picks, so SMS credit is never spent for someone who prefers the authenticator. `POST /auth/login` never calls a provider.
- Lost-device paths: recovery codes (above); platform-admin override `POST /platform/users/{id}/mfa/reset` (logged `MfaReset`); the delayed self-service email reset (24-72h with a cancel link; see "Delayed self-service MFA reset by email" below). Full write-up: `docs/backend/auth.md`.
- `/auth/mfa/send-code` and `/auth/mfa/verify` are rate-limited **per client IP** (`mfa-send-code`, `mfa-verify` policies in `Program.cs`) — unlike the shared-bucket `auth` policy, a partitioned limiter is required here so one attacker's brute-force attempts can't lock out every other user.

### Permission-based RBAC
Roles carry `permission` JWT claims. Protect a controller action:
```csharp
[Authorize(Policy = PermissionCatalog.Policies.UsersRead)]
```
`PermissionPolicyProvider` creates policies dynamically from `"Permission:x.y"` strings.
`PermissionAuthorizationHandler` validates the `permission` claim in the JWT.

All 14 permissions are defined in `Core.Domain/Identity/PermissionCatalog.cs` with stable GUIDs and policy string constants. Add new permissions there — no other files need changing.

### CallerContext
Handlers that need the authenticated user's full context inject `ICallerContextService` and call `.GetAsync()`. It validates the user is still active, resolves the `WorkspaceMembership` for (user, `workspace_id` claim) — Role + Workspace in one query — and caches the result per request. `CallerContext.WorkspaceId` is that session workspace id, and `RoleId`/`RoleLevel`/`PermissionNames` come from the membership's role; `IsPlatformAdmin` comes from `User.IsPlatformAdmin` and is independent of the workspace role. A missing/inactive membership, an inactive workspace, or a missing `workspace_id` claim fails with 401 `Auth.WorkspaceAccessRevoked` — removal and role changes take effect on the very next request, no token expiry needed.

**Do not** read claims directly from `IHttpContextAccessor` in handlers. Use `CallerContextService`.

### Platform admin vs workspace roles
Since Stage A, platform administration is carried by `User.IsPlatformAdmin` — a boolean on the identity, independent of any workspace membership. Platform admins get every `PermissionCatalog` permission in both their token and their `CallerContext`, and bypass the role-level/scope checks ordinary members face. Role Level 0 is retired: no Level-0 role may be created or assigned (handlers reject it), and `role_level` claims are never 0.

### Workspace suspension

**Workspace branding and settings (Phase 11)** — `Workspace.DisplayName` (max 200), `LogoUrl` (max 500), `TimeZone` (IANA id, max 100), `Currency` (ISO 4217, 3 chars), all nullable (migration `AddWorkspaceBranding`). `GET`/`PUT /workspaces/mine/settings` (`GetWorkspaceSettingsQuery`, `UpdateWorkspaceSettingsCommand`) and `POST`/`DELETE /workspaces/mine/logo` (`UploadWorkspaceLogoCommand`, `DeleteWorkspaceLogoCommand`) act on `CallerContext.WorkspaceId` (the session workspace, never an id from the URL) and are gated by `WorkspaceAdminGuard` (403 `Workspace.NotAdmin`). All values go through `WorkspaceSettingsRules` (trim, blank = null, currency upper-cased; the validator checks the time zone with `TimeZoneInfo` and the currency shape). The logo reuses `IImageProcessor.ProcessAvatarAsync` and `IFileStorageService` (upload new, save, then delete the old file; a rejected image changes nothing). Activity log: `SettingsChanged` (only when a value changed), `LogoChanged`, `LogoRemoved`. Read paths for members: `GetMyWorkspaces` and `GetWorkspaces` carry the four fields. No feature key: it is an admin function, not a switchable feature.

**Workspace suspension (Phase 17)** — `POST /workspaces/{id}/suspend` `{ reason? }` and `POST /workspaces/{id}/reactivate` (platform admin only, a support session is refused; `SuspendWorkspaceCommand`/`ReactivateWorkspaceCommand`, both activity-logged as `WorkspaceSuspended`/`WorkspaceReactivated`). Suspension is its OWN flag on the workspace (`Workspace.IsSuspended` plus `SuspendedAt`, `SuspendedBy`, `SuspensionReason`), deliberately separate from `IsActive`, which only the user-deactivation cascade writes (`UpdateUserCommandHandler`, unchanged). So reactivating a user never lifts a suspension, suspending never touches a user row, and reactivating a workspace never undoes the cascade (a workspace that is both suspended and cascade-deactivated needs both lifted). For access a suspended workspace behaves exactly like an inactive one through the single in-memory rule `Workspace.IsUsable` (`IsActive && !IsSuspended`; queries spell out both columns): `CallerContextService` answers 401 `Auth.WorkspaceAccessRevoked` on the member's very next request (also for a support session into it, and `StartSupportSession` refuses it), sign-in/MFA verify/refresh skip it through `SessionWorkspaceResolver` (landing in another usable workspace, else 403 `Auth.WorkspaceDeactivated` at login / `Auth.NoUsableWorkspace` at refresh), `POST /auth/switch-workspace` answers 403 `Auth.WorkspaceDeactivated`, and `POST /invites/{token}/accept` answers 403 `Workspace.Suspended` without creating anything. Tokens are not revoked; data stays intact and reactivation restores access on the next request. Refusals: 409 `Workspace.AlreadySuspended`/`Workspace.NotSuspended`, 409 `Workspace.CannotSuspendOwn` (the caller's own session workspace, which also guarantees the acting platform admin keeps a usable workspace, so the last-platform-admin lock-out cannot happen), 403 `Workspace.SuspendNotAllowed`. `GET /workspaces` returns `isSuspended`, `suspendedAt`, `suspensionReason` next to `isActive`; the member-facing switcher lists (`GET /auth/my-workspaces`, `GET /users/{id}/workspaces`) report `isWorkspaceActive` as the effective `IsUsable`. Platform-admin `AddWorkspaceMember`/`InviteWorkspaceMember` into a suspended workspace are not blocked (the member simply has no access until reactivation).

### Platform-admin safeguards
- **Revoke all sessions** — `POST /api/v1/platform/sessions/revoke-all` (`RevokeAllSessionsCommand`, platform-admin only, `auth` rate-limit policy). Re-authenticates with the caller's password plus a valid MFA code whenever any MFA channel is enabled (same primitives as `DisableMfaCommandHandler`; the app-wide MFA switch is read through `IOrganisationPolicy`, never `AppSettings` directly). Order matters: it persists the cutoff via `IAccessTokenCutoff.SetValidAfterAsync` (which commits `AppSettings.TokensValidAfter` through a fresh scope and refreshes the in-process cache atomically), then revokes every refresh token in one `ExecuteUpdate`, then issues the caller's fresh pair via `ITokenIssuanceService` — so the new refresh row postdates the UPDATE and the new access token's `iat` is at-or-after the cutoff second. JWT validation (`Program.cs` `OnTokenValidated` → `IAccessTokenCutoff`, ~5s in-memory cache, no per-request DB read) rejects tokens whose `iat` second predates the cutoff second (`AccessTokenCutoffRule`); a null cutoff revokes nothing, and a token with no `iat` sorts as oldest. `JwtTokenProvider` writes `iat` explicitly — the `JwtSecurityToken` convenience ctor does not. Broadcasts `session.revoked` over SignalR and aborts live hub connections via `ISessionRevocationSignal`/`HubConnectionRegistry`; writes an `AllSessionsRevoked` activity-log row with the revoked count.
- **Last platform admin** — `PlatformAdminLastOneRule` (`PlatformAdmin.LastOne`, 409) refuses to unflag/deactivate/delete the last active, non-deleted `IsPlatformAdmin` user; applied in `UpdateUserCommandHandler`, `DeleteUserCommandHandler`, `DeactivateAccountCommandHandler`. No endpoint sets or clears `IsPlatformAdmin` — it is only ever assigned by `DatabaseSeeder` and tests.
- **Platform-admin account protection** — `UserScopeAuthorizer` returns 403 `Users.TargetIsPlatformAdmin` when a non-platform caller targets a platform-admin account on any identity write it guards (update, delete, restore, reset password, cross-user avatar). A platform admin may manage another platform admin (the last-admin rule still applies). Handlers that mutate `WorkspaceMembership` rather than the account (`AddWorkspaceMember`, `RemoveWorkspaceMember`, `UpdateWorkspaceMemberRole`, `LeaveWorkspace`, `InviteWorkspaceMember`, `AcceptWorkspaceInvite`) deliberately do NOT go through it.
- **Sign-up and organisation kinds** — `Workspace.Kind` (`Personal`/`Managed`) is fixed at creation: registration and non-platform `CreateWorkspace` produce `Personal`; platform-admin `CreateWorkspace` produces `Managed`. There is **no installation mode** (Single/Multi was removed): public sign-up is the platform feature switch `signUp` (`RegisterCommand` answers 403 `Auth.SignUpClosed` while it is off, and the public `GET /settings` `signUpOpen` follows it), self-service `CreateWorkspace` is the `workspaceCreation` feature (403 `Feature.Disabled` while off; a platform admin is never refused). Switching either off never moves, hides or deletes data.

### MFA channel switches, retire-before-off and MFA reset
`AppSettings.Mfa{Totp,Email,Sms,WhatsApp,Push}Enabled` (all default ON, so behaviour is unchanged) are the platform switches; a channel is usable only when its delivery service is active AND its switch is on, read only through `IOrganisationPolicy` (`PolicySnapshot.MfaChannels`, `MfaChannelSwitches`); an off channel also drops its `Capability` so `[RequiresCapability]` refuses it. Writes go only through `IMfaChannelSettingsWriter`. `GET /platform/mfa/channels` (switch, serviceActive, usable, canEnable, reason `Mfa.ServiceInactive`/`Mfa.FeatureOff`), `GET /platform/mfa/channels/{channel}/impact` (`affected`, `stranded` = users with no other usable channel and no unused recovery code), `POST /platform/mfa/channels/{channel}` `{ enabled, password, retireFirst, retireDays }` (platform admin, password re-checked, logged). Switching OFF is refused 409 `Mfa.LastChannel` when users would be stranded, unless `retireFirst` starts retire-before-off: `AppSettings.MfaRetiringChannel`/`MfaRetireDeadline` (one channel at a time, 409 `Mfa.RetireInProgress`) keep the channel usable until the deadline, `GET /me/policy` exposes `mfaChannelRetiring { channel, deadline }` for the banner, and after the deadline the policy reads the channel as off (computed, nothing rewritten). `POST /platform/users/{id}/mfa/reset` resets every method and recovery code and revokes the target's sessions: platform admin always; an Admin-level member only when the platform admin set `Workspace.MfaResetDelegated` (`POST /platform/workspaces/{id}/mfa-reset-delegation`, Managed only) and only for an ordinary member of that organisation, never another admin; the platform admin's own MFA is never reset through the API (403 `Mfa.PlatformAdminResetNotAllowed`). Known trade-off kept from the existing login: a user whose every channel became unusable signs in without a challenge (never locked out) and sees the retire banner beforehand; the assistant (support user) tier that may also reset MFA arrives with S6.

### Email verification code, sign-in gate and override (S9)
Needs the email service (S8) active; with it off every one of these is hidden and refused (`Feature.Disabled`) and nobody is gated. **Code**: `IVerificationCodeIssuer` is the one place that issues the verification email: a 6-digit code (`RandomNumberGenerator`), stored hashed with the user id (`VerificationCodeIssuer.CodeKey`, so equal codes of two users never collide on the unique hash index), 15 minutes, sent through the shared one-time-code template (`CodeEmail`, kind `VerifyEmail`); a new code retires every open one, "resend" has a 60 s cooldown (409 `Email.ResendTooSoon`) and at most 5 codes per hour (409 `Email.TooManyCodes`). `POST /account/email/verify { code }` (authenticated) checks only the caller's own latest code with a constant-time compare and burns it after 5 wrong guesses (401 `Auth.InvalidVerificationCode`); the public `POST /auth/verify-email` still accepts a pre-S9 link token once and never a code. Register issues the first code and never fails because the send failed. **Gate**: separately switched by `AppSettings.ForceEmailVerificationAtSignIn` (default OFF, set with `PUT /settings { forceEmailVerificationAtSignIn }`, `null`/omitted = unchanged, effective only while `RequireEmailVerification` is on and email is active), so turning the email service on never locks existing unverified users out by itself; `EmailVerificationRule.IsRequired` is the one rule (the gate is effective AND caller has an email AND is unverified AND is not a platform admin AND not in a support session), used by `EmailVerificationEnforcementBehavior` (403 `Auth.EmailVerificationRequired`) and by `GET /me/policy` as the `mustVerifyEmail` hint. `PUT /account/email/correct { newEmail }` replaces a still-unverified address (no password: ownership is proven by the code sent there) and issues a new code; it is refused once verified (409 `Email.AlreadyVerified`). **Suspension**: `IEmailServiceHealth` (singleton, process-local) counts consecutive send failures from code sends and the test send; 3 in a row mean "failing", the policy then reads `RequireEmailVerification` as off (nobody is locked out by a mail that cannot arrive), one `ALERT` error is logged when it tips, and the next successful send (including the integration test send) lifts it. **Override**: `POST /platform/users/{id}/email { email?, markVerified }` (platform admin; a support user only for members of granted organisations, never the platform admin) marks the email verified and/or replaces it (unverified plus a new code unless marked verified), logged as `EmailVerificationOverride`. Email MFA stays an optional per-user channel that needs a verified email (`Mfa.EmailRequired`/not verified). Not built yet: the per-organisation override of the verification requirement (waits for the per-organisation policy keys, D19) and a `mustVerifyEmail` hint on the login/refresh response (the client reads `/me/policy` or reacts to the 403).

### Password reset by email and email-change re-verification (S10)
Needs the email service (S8) active (capability `PasswordResetEmail`); with it off both endpoints answer 403 `Feature.Disabled` and the public `GET /settings` returns `passwordResetByEmail: false` so the login page hides the forgot-password link. `POST /auth/forgot-password { identifier }` (public, `auth` rate limit; identifier = email or username) ALWAYS answers success, whether the account exists, is inactive, or has no email, so it cannot be used to find accounts; for a real active account `IPasswordResetCodeIssuer` emails a 6-digit code through the shared template (kind `ResetPassword`, stored in `PasswordResetCodes` hashed with the user id, 15 minutes, 60 s cooldown and 5 per hour that are enforced silently). `POST /auth/reset-password { identifier, code, newPassword }` (public, `auth` rate limit) checks only that user's newest code (constant-time, burned after 5 wrong guesses), applies the `PasswordPolicy:*` rules BEFORE touching the code, then sets the password (`PasswordChangedAt`, `MustChangePassword` cleared, email counted as verified because the code proved the mailbox), consumes the codes, revokes every refresh token, logs `PasswordResetByEmail` and sends a `PasswordResetByEmail` security alert. Every failure is the same 401 `Auth.InvalidResetCode`. It never skips MFA (sign-in still asks for the second factor) and never clears `MustChangeCredentials`. `ChangeEmail` now marks the new address unverified, retires old codes, and (email active) sends a verification code to it. Invites, notification emails and security-alert emails were already gated by their own capabilities.

### Delayed self-service MFA reset by email (Phase 8, lost-device path 2)
For a user who lost every MFA method and every recovery code. Needs the email service active (capability `MfaResetEmail`, service Email); with it off the request answers 403 `Feature.Disabled` and the public `GET /settings` returns `mfaResetByEmail: false`, so the challenge screen hides the option. **Entity** `MfaResetRequest` (`Core.Domain/Identity`, table `MfaResetRequests`, migration `AddMfaResetRequests`, id `20261206120000`): `UserId` (cascade), `CancelTokenHash` (SHA-256 of the emailed token, unique), `Status` (`Pending`, `Processing`, `Completed`, `Cancelled`), `CompletesAt`, `LockedUntil` (claim lease), `ResolvedAt`, `ResolvedReason` (`completed`, `cancelled-by-owner`, `email-failed`, `not-eligible`). A partial unique index (`IX_MfaResetRequests_UserId_Open`, `Status IN (1, 2)`) allows one open request per user. **Routes** (`AuthController`, all public, `auth` rate limit): `POST /auth/mfa/reset/request { identifier }`, `POST /auth/mfa/reset/status { token }`, `POST /auth/mfa/reset/cancel { token }` (token in the body, never a URL). **Request** (`RequestMfaResetCommand`, `[RequiresCapability(MfaResetEmail)]`): ALWAYS answers success, so it cannot be used to find accounts. Eligible means an active, non-deleted account with a verified email, at least one MFA method on, and NOT a platform admin (a platform admin's own MFA is never reset through the API, same rule as `POST /platform/users/{id}/mfa/reset`); every other case (unknown, inactive, unverified, no MFA, no email, platform admin, a request already open, more than `MfaReset:MaxRequestsPerDay` in 24 h) is silently ignored and only logged. An eligible request stores the row, emails the cancel link at once (`MfaResetEmail`, built on `BrandedEmail`, link `{App:FrontendBaseUrl}/mfa-reset/cancel?token=...`), logs `MfaResetRequested` and sends the `MfaResetRequested` security alert. If the notice cannot be sent the request is dropped (`email-failed`): a reset never runs without the owner having been told. Nothing is removed at request time. **Cancel** (`CancelMfaResetCommand`) and **status** (`GetMfaResetStatusQuery`) are deliberately not capability-gated (like revoking an invite): any unknown token is the same 401 `MfaReset.InvalidToken`; cancel is one conditional UPDATE from `Pending` only, twice is a success, after completion or once the job claimed it 409 `MfaReset.AlreadyCompleted`; it logs `MfaResetCancelled` and sends the `MfaResetCancelled` alert. **Completion** is the tracked job `MfaResetCompletion` (`JobDefinition.MfaResetCompletionId`, `…1950`, every minute, `RunMfaResetCompletionCommand` on `StarterRecurringJobs`, seeded in the migration, run log retention 30 days). For every request whose `CompletesAt` has passed it claims the row (`Pending` to `Processing` with a `ClaimLeaseSeconds` lease, one conditional UPDATE, so two workers or a cancel racing it cannot both win), re-checks the account (deleted, deactivated or turned platform admin while waiting: dropped as `not-eligible`, never applied), then `MfaSettings.ClearAllMethods()` (shared with the platform-admin reset), removes every recovery code, revokes every refresh token (`UserRevoked`), marks `Completed`, logs `MfaResetCompleted` and sends the `MfaResetCompleted` alert. Idempotent: a finished request is never touched again, a crashed worker's expired lease is retried, and the purge of finished requests older than `MfaReset:RetentionDays` runs in the same job. The password is still required to sign in afterwards. **Config** (`MfaReset:*`): `DelayHours` 24 (clamped to 24-72 so a typo can never shorten the owner's window), `MaxRequestsPerDay` 3, `ClaimLeaseSeconds` 120, `RetentionDays` 90. **Not built**: cancelling automatically on a successful sign-in, an admin view of pending requests, SMS or other channels for the notice.

### Managed organisations, support sessions and support users (S6)
**Domains** — `Workspace.AllowedDomains` (Managed only; `GET` (returns `{ isManaged, domains }`) and `PUT /workspaces/{id}/allowed-domains { domains }`, platform admin or workspace admin, logged): exact, case-insensitive, no wildcard, no sub-domain matching (`EmailDomainRules`), max 20; empty = no restriction. `WorkspaceDomainGuard` refuses a NEW member's email outside the list (`403 Workspace.EmailDomainNotAllowed`) in `CreateUser`, `AddWorkspaceMember` and `InviteWorkspaceMember`; a username-only user is exempt; Personal organisations ignore domains. With exactly one domain an admin may give just `emailName` (the part before the @) in `CreateUser` instead of `email` and the email is built (`422 Users.EmailDomainRequired` with none or several; `Email` itself must always be a full address). Existing members outside the list are FLAGGED, never removed: `GET /workspaces/{id}/flagged-members`.
**Support sessions** — `POST /platform/support-sessions { workspaceId, roleId, password }` (platform admin: any organisation and role; support user: only a granted pair, 403 `SupportSession.NotGranted`) returns a SHORT access token (`Jwt:SupportSessionMinutes`, default 30, clamped 1-120), never a refresh token, with claims `support_session=true`, `acting_role`, `workspace_id`, the role's permissions, NO `platform_admin`. `CallerContextService` re-checks on EVERY request from the live DB that the real user may still act (platform admin, or an assistant holding exactly that grant) and that the organisation is active and the role exists, else 401 `Auth.SupportSessionRevoked`; the context is `IsSupportSession`, never platform admin, `UserId` stays the real person. Workspace-admin handlers use `WorkspaceAdminGuard` (platform admin, or Admin-level member, or inside a support session the acting role being Admin-level in that very organisation; a session never inherits the real user's own memberships). `IForbiddenInSupportSession` (change password/email, MFA enable/confirm/disable/recovery codes, deactivate, starting another session) is refused by `SupportSessionRestrictionBehavior`; identity writes and platform-only commands refuse a session because it is not a platform admin. `ActivityLogService` wraps every row written inside a session as `{ supportSession: true, actingRole, detail }`; `SupportSessionStarted`/`Ended` rows are logged; `POST /platform/support-sessions/end`.
**Support users (assistants)** — `User.IsAssistant` (never a platform admin) plus `AssistantGrant` (user, organisation, role) rows; created and edited only by the platform admin: `POST /platform/assistants` (own Personal "Support" organisation to sign in with, `MustChangePassword` set), `GET /platform/assistants`, `PUT /platform/assistants/{id}/grants { grants: [{ workspaceId, roleId }] }` (replaces the set, validated, logged). A support user may also reset MFA (`POST /platform/users/{id}/mfa/reset`) for members of granted organisations. Nobody but the platform admin can act on the platform admin or on identity records; a support session cannot either.

### Feature registry (feature switches at three levels)
`FeatureRegistry` (`Core.Application/Common/Features/`) is the single code list of switchable features (key, title, group). Every feature has an on/off switch at three levels: **platform** (platform admin), **organisation** (platform admin, per organisation) and **membership** (an organisation admin, per member; a user who belongs to several organisations has separate switches in each). Rows live in `FeatureSwitches` (`Key`, `Level`, `ScopeId`, `Enabled`); no row means "inherit" (on), a lower level can only turn a feature off, and `FeatureResolver` combines the three. `IFeatureGate` is the one place that answers it (`IsEnabledAsync`, `GetEnabledKeysAsync`, and `IsPlatformEnabledAsync` for anonymous requests); it fails closed for unknown keys and for inactive or missing memberships. **Admin API** (`FeatureSwitchesController`): `GET/PUT /platform/features[/{key}]`, `GET/PUT /platform/workspaces/{id}/features[/{key}]` (platform admin) and `GET/PUT /workspaces/{id}/members/{userId}/features[/{key}]` (organisation admin or platform admin; 409 `Feature.NotAvailable` while a higher level has the feature off). `platformPage` can never be switched off (409 `Feature.Protected`), and `GET /me/policy` always lists it for a platform admin. Every change is activity-logged (`FeatureSwitchedPlatform`/`Organisation`/`Membership`). **Enforcement**: put `[RequiresFeature(FeatureRegistry.Keys.X)]` on a command/query; `FeatureBehavior` answers 403 `Feature.Disabled`. The platform `signUp` switch also closes `RegisterCommand` and the public `GET /settings` `signUpOpen`. **Policy**: `GET /me/policy` returns `features` (the caller's effective keys in the session organisation) and `setupRequired`. **Setup wizard**: `AppSettings.SetupCompleted`, `GET /platform/setup`, `POST /platform/setup/complete` (platform admin). Inventory features are registered by the inventory project through its own seam, not in the starter list.

### Invite or force add
`POST /users` creates an account directly with a password ("force add"). A platform admin may always do it. Anyone else needs the `usersForceAdd` feature to be on for them AND the explicit permission `users.force-add` (`PermissionCatalog`, id `…0505`; platform admins hold every catalog permission, the seeded Admin role does NOT get it, a role gets it only when the platform admin grants it): a caller without both is refused 403 `Users.ForceAddNotAllowed` ("Invite the person by email instead."), and a holder who is not a platform admin may only add to a workspace they administer (403 `Workspace.NotAdmin`). Everybody else invites by email through `POST /workspaces/{id}/invites` (the `inviteByEmail` feature), which also adds an existing account directly.

### Invite management (Phase 12)
An open invite is a `WorkspaceInvite` with `AcceptedAt` null; no schema change. `GET /workspaces/{id}/invites` lists open invites (`status` `Pending` or `Expired`, `lastSentAt` = `UpdatedAt ?? CreatedAt`; the token is never returned). `POST .../{inviteId}/resend` replaces the token hash and sets a fresh 7-day expiry (old link dies), then sends the same `InviteEmail`; it works for expired invites and is held back by the same per-recipient `Invites.TooSoon` cooldown measured from the last send. `DELETE .../{inviteId}` hard-deletes the row (the accept link then answers `Invite.InvalidOrExpired`); accepted invites answer 409 `Invite.AlreadyAccepted`, an id from another workspace 404 `Invite.NotFound`. All three use `WorkspaceAdminGuard`; list and resend carry `[RequiresFeature(InviteByEmail)]`, resend also `[RequiresCapability(Capability.Invites)]`; revoke is deliberately ungated so an admin can always kill an outstanding link. Resend and revoke write `WorkspaceInvite` activity-log rows (`Resent`, `Revoked`).

### Outbound webhooks (Phase 14)
A workspace admin (or platform admin) registers HTTPS endpoints that receive signed events from `ActivityLogService`. **No new permission and no feature key**: every handler goes through `WebhookAccess.RequireAdminAsync` (`WorkspaceAdminGuard`, 403 `Workspace.NotAdmin`; a support session needs the acting role to be Admin-level there). Entities in `Core.Domain/Webhooks/`: `WebhookSubscription` (workspace, name, url, `SecretEncrypted`, `SecretHint`, `EventTypes` text[], `IsEnabled`, `ConsecutiveFailures`, `DisabledReason`), `WebhookDelivery` (the durable outbox row: event id, type, payload, `Pending`/`Succeeded`/`DeadLetter`, attempt count, `NextAttemptAt`, `LockedUntil` lease, `IsTest`) and `WebhookDeliveryAttempt` (status code, duration, error, capped response snippet). Migration `AddWebhooks` (three tables, cascade from workspace/subscription/delivery, indexes on `(Status, NextAttemptAt)` and `(WebhookSubscriptionId, CreatedAt)`, plus the seeded `WebhookDeliveryDispatch` job definition).
**Events** (`WebhookEventCatalog`, `GET .../webhooks/event-types`): `user.created`, `user.updated`, `user.deleted`, `user.restored`, `invite.accepted`, `member.removed`, `member.left`, `member.role_changed`, `workspace.renamed`, `workspace.suspended`, `workspace.reactivated` (mapped from the (entityType, action) pairs `ActivityLogService` already logs; `webhook.test` is sent only by the test action and cannot be subscribed). `ActivityLogService.LogAsync` calls `IWebhookEventPublisher` after its own save; publishing is best effort (a failure is logged and never fails the business action) and the `Webhook` entity's own log entries never emit events. Body: `{ id, type, createdAt, workspaceId, data: { entityType, entityId, action, performedBy, details, truncated } }`.
**Delivery** runs on the jobs engine: creating a delivery row enqueues a Hangfire job (`WebhookJobs.DeliverAsync`, no automatic Hangfire retry, never throws); the tracked per-minute job `WebhookDeliveryDispatch` (`…1930`, `* * * * *`) re-sends what is due or was lost and purges deliveries past `Webhooks:DeliveryRetentionDays`. A delivery is claimed by an atomic `LockedUntil` update so two workers never send it twice. Backoff after a failed attempt: 1 min, 5 min, 30 min, 2 h, 6 h; the 6th failure dead-letters (a target blocked by the SSRF guard dead-letters at once). A test event gets one attempt and never counts toward endpoint health. 10 consecutive dead letters auto-disable the endpoint (`DisabledReason`, activity-log `AutoDisabled`).
**Security.** *Secret*: `whsec_` plus 32 random bytes (base64url), encrypted with Data Protection (`IWebhookSecretProtector`, same idea as `IAppIntegrationSecretProtector`), returned only by create and rotate-secret (`{ webhook, secret }`), never by a read; only `SecretHint` (last characters) is stored in clear. *Signature*: every request carries `X-Webhook-Timestamp` (unix seconds), `X-Webhook-Signature: v1=<hex>` = HMAC-SHA256(secret, `"{timestamp}.{rawBody}"`), `X-Webhook-Event` and `X-Webhook-Delivery`; a receiver recomputes it over the raw body, compares in constant time and rejects timestamps older than about 5 minutes (`WebhookSignature.Verify` is the reference). *SSRF*: at configure time (`WebhookUrlGuard`) https is required (http only with `Webhooks:AllowInsecureHttp`, on in Development), no userinfo, no local names (`localhost`, `*.local`, `*.internal`, single-label hosts), the host is resolved and EVERY address must be public; at send time `WebhookSender` resolves again and connects to the validated IP itself (a `ConnectCallback`, so DNS rebinding between check and connect is impossible). Blocked ranges (`WebhookAddressRules`): IPv4 private, loopback, CGNAT, link-local and the cloud metadata address, documentation, benchmarking, multicast, reserved; IPv6 loopback, ULA, link-local, multicast, documentation, and IPv4-mapped, NAT64 and 6to4 forms of a blocked IPv4. Redirects are never followed, no proxy, 10 s timeout, the response snippet is capped. `Webhooks:AllowPrivateNetworks` (default false) exists only for tests/dev.
**Limits** (`WebhookOptions`, section `Webhooks`): 10 endpoints per workspace (409 `Webhook.LimitReached`), 1000 pending deliveries per endpoint (further events are dropped with a log line), payload 64 KiB (an oversized event drops `details` and sets `truncated: true`), 5 test events per minute per endpoint (409 `Webhook.TestTooFrequent`). Errors: 422 `Webhook.UrlInvalid`/`Webhook.UrlBlocked`, 404 `Webhook.NotFound`/`Webhook.DeliveryNotFound`. Admin actions are activity-logged as entity `Webhook` (`Created`, `Updated`, `Deleted`, `SecretRotated`, `TestEventSent`, `AutoDisabled`; the URL is logged as host only). Receiver sample (Node): `const mac = crypto.createHmac('sha256', secret).update(ts + '.' + rawBody).digest('hex'); ok = crypto.timingSafeEqual(Buffer.from(sig.slice(3)), Buffer.from(mac))`.
### Per-workspace API keys (Phase 13)
A server-to-server credential for a workspace, separate from user JWTs. **Entity** `ApiKey` (`Core.Domain/Identity`, table `ApiKeys`, migration `AddApiKeys`): `WorkspaceId` (cascade), `Name`, `Prefix` (public `wsk_` + 8 hex, for display and logs), `KeyHash` (SHA-256 hex via `ITokenHasher`, unique), `Scopes` (comma-separated permission names), `CreatedByUserId`, `ExpiresAt?`, `LastUsedAt?`/`LastUsedIp?`, `RevokedAt?`/`RevokedByUserId?`. The key is `wsk_<8 hex>_<43 base64url>` (32 random bytes, `ApiKeyFormat`); the plaintext is returned ONCE by `POST /workspaces/mine/api-keys` and never stored, listed, logged or put in the activity log. **Management** (`ApiKeysController`, always the SESSION workspace, "mine"): `GET` list (Active/Expired/Revoked, never key material), `GET .../scopes`, `POST` `{ name, scopes[], expiresInDays? (1-730) }`, `DELETE .../{id}` (soft revoke, row kept). All use `WorkspaceAdminGuard` (platform admin or Admin-level member) and refuse an API-key caller (403 `ApiKey.NotAllowedForApiKey`; the guard itself returns false for a key); create is `IForbiddenInSupportSession`; list/scopes/create carry `[RequiresFeature(apiKeys)]`, revoke is deliberately ungated. Limits: scopes must be in `ApiKeyScopes.Allowed` (read-only: `activity.read`, `changelog.read`; 422 otherwise) AND held by the creator (403 `ApiKey.ScopeNotHeld`), at most 25 active keys per workspace (409 `ApiKey.LimitReached`). Create and revoke are activity-logged (`ApiKey` / `Created`, `Revoked`). **Authentication**: the `ApiKey` scheme (`Core.Api/Authentication/ApiKeyAuthentication.cs`) reads `X-Api-Key`. It is NOT a default scheme: an action accepts a key only if it carries `[AcceptsApiKey]` (an `Authorize` attribute naming the `BearerOrApiKey` policy scheme, which picks the key when the header is present and the JWT otherwise, never merging the two) plus `[EnableRateLimiting("api-key")]`. Everywhere else a key is not a credential (401). Opted in today, all GET: `GET /activity`, `GET /changelog`, `GET /changelog/{id}`, `GET /api-key/me`; `ApiKeyHttpTests` pins this list with a reflection test. **What a key is**: `IApiKeyService` reads the key row from the database on EVERY request (no cache), so revoke, expiry, the creator leaving or being deactivated, a suspended/inactive workspace and the `apiKeys` feature switch (platform/organisation/creator's membership) all take effect on the next call. Effective permissions = key scopes ∩ `ApiKeyScopes.Allowed` ∩ the creator's CURRENT permissions in that workspace (a demoted creator shrinks the key, none left = refused). The principal carries only `sub` (the creator, attribution), `workspace_id`, `api_key_id` and those `permission` claims; `CallerContextService` rebuilds `CallerContext` from the live key (`IsApiKey`, `ApiKeyId`; never platform admin, `RoleId` empty, `RoleLevel` 10000, no email, no session) and refuses a workspace/creator claim that does not match the key. So a key can never reach auth, account, MFA, credential, user, role, notification or key-management endpoints, nor escalate. **Failures**: every refusal is the same generic 401 (no "unknown vs revoked" oracle); the reason, the public prefix and the client IP are logged, never the key. A per-IP failure throttle (`ApiKeys:MaxFailuresPerMinute`, default 20) answers 429, and a per-prefix+IP rate limit (`RateLimiting:ApiKey:PermitLimit` 300 / `WindowSeconds` 60) covers key traffic only (user tokens are not limited by it). Last-used is stamped at most once a minute per key.

### Google sign-in and linked external logins (Phase 9)

Needs `GoogleSignIn:ClientId` (env `GoogleSignIn__ClientId`; the OAuth Web client id is public, so it is plain config, not an `AppIntegration` row). Empty = off: `ServiceKind.GoogleSignIn` is inactive, `Capability.GoogleSignIn` is off (`[RequiresCapability]` answers 403 `Feature.Disabled`, `/me/policy` capability `googleSignIn` false) and the public `GET /settings` returns `googleSignIn: false`, `googleClientId: null`. It is also off while the platform `socialLogin` feature switch is off. **Flow (ID token, no redirect)**: the browser gets a Google ID token through Google Identity Services and posts it to `POST /auth/external/google { idToken }`; no redirect URI or `state` exists, so nothing to allowlist. `IGoogleTokenValidator` (real: `GoogleTokenValidator` over `GoogleJsonWebSignature.ValidateAsync`, which checks the RS256 signature against Google's JWKS, issuer, expiry, and audience = the configured client id; tests use a fake) returns an `ExternalIdentity` (provider, `sub`, email, `email_verified`, names); every failure is the same 401 `Auth.InvalidExternalToken`. **Sign-in rules** (`SignInWithGoogleCommandHandler`): (1) a known (`google`, `sub`) signs in its user, whatever the email now is; (2) otherwise Google must say `email_verified` (403 `Auth.ExternalEmailUnverified`); (3) an existing account with that email is linked ONLY if its own email is verified and it is neither a platform admin nor a support user, else 409 `Auth.ExternalAccountExists` (the person signs in normally and links from settings); an account already linked to a different Google identity is 409; (4) no account: a new one is created only while the platform `signUp` switch is on (else 403 `Auth.SignUpClosed`), with a Personal workspace and Admin membership, email verified, `HasLocalPassword = false` and a random password hash nobody knows; a soft-deleted owner of the email is 409. Then the NORMAL login rules run: locked account 401 `Auth.InvalidExternalLogin`, deactivated 403 `Auth.AccountDeactivated`, workspace errors, and **MFA is never bypassed**: an account with any MFA channel gets the same challenge response as password login (no tokens) and finishes through `/auth/mfa/send-code` + `/auth/mfa/verify`. Tokens come from `ITokenIssuanceService`, so `MustChangeCredentials` is carried (the seeded admin is never auto-linked, so this only applies to an account linked earlier) and the refresh cookie is set as for login. Activity log: `Auth/LoggedIn` (via Google), `ExternalLogin/Linked`, `ExternalLogin/Unlinked`, `User/Created`. Route is rate-limited (`auth`). **Link / unlink** (`AccountExternalLoginsController`): `GET /account/external-logins` (`{ hasPassword, canUnlink, logins[] }`), `POST /account/external-logins/google { idToken, currentPassword? }` (Google email must be verified; same email as the account = token alone; a different email needs the current password, 403 `ExternalLogin.PasswordRequired` / 401 `Auth.InvalidCredentials`; a passwordless account may only link its own email, 403 `ExternalLogin.EmailMismatch`; 409 `ExternalLogin.AlreadyLinked` for an identity linked to anyone or `ExternalLogin.ProviderAlreadyLinked` for a second Google on one account), `DELETE /account/external-logins/{provider}` (404 `ExternalLogin.NotFound`; 409 `ExternalLogin.LastSignInMethod` when `HasLocalPassword` is false and it is the only link; works while Google is off). Link and unlink are `IForbiddenInSupportSession` and refuse API-key callers. `User.HasLocalPassword` (default true; false only for accounts created by Google sign-in) becomes true when a password is set by reset-by-email or the admin password reset. A Google-only user sets a password through "forgot password" (needs the email service); a dedicated set-password endpoint is not built.

### Email layout (code-built, no provider template)
Every non-code email goes through ONE layout, `BrandedEmail` (`Core.Application/Common/Email/BrandedEmail.cs`): `BrandedEmail.Build(BrandedEmailMessage, EmailOptions)` returns `BrandedEmailContent(Subject, Html, Text)`. The message is plain data (`Subject`, optional `Heading`, `Paragraphs` of `EmailRun`s with optional bold, optional single `EmailButton(label, url)` printed again as a plain link, optional `Footnote`, optional `Preheader`); the builder HTML-encodes every value, adds the brand header from `Email:BrandName` (default `App`), the support line from `Email:SupportEmail`, a dark-mode style block and a plain-text twin. No images and no tracking pixels (that, plus sending HTML + text together, is what keeps it out of Gmail's Promotions tab). It is sent through the multipart `IEmailSender.SendAsync(to, subject, html, plainText, ct)`. Users of it: `InviteEmail` (workspace invitation) and `EmailNotificationStrategy` (dispatched notifications such as the MFA email code: subject = heading, body paragraphs split on blank lines, single line breaks kept). It does NOT replace the provider template used for one-time-code emails (`CodeEmail`: verification and password reset codes). Render previews live in `docs/email-previews/` (`invite.*`, `notification.*`). A new email type builds a `BrandedEmailMessage`; never hand-write email HTML in a handler.

### Push devices (Phase 7)

Needs the push service active (`Push:Provider="Firebase"` plus a valid `firebase-push` row; capability `notificationPush`). **Registry**: `PushDevice` (`Core.Domain/Identity`, table `PushDevices`, migration `AddPushDevices`): `UserId` (cascade), `Token` (the FCM registration token, unique across all users, max 512), `Platform` (`web`/`android`/`ios`), `Name?`, `LastSeenAt`. A token belongs to one account at a time: registering a token another account holds is refused (409 `PushDevice.TokenInUse`) unless that registration has been silent for 30 days, then it MOVES to the caller (Phase 19 hardening). At most 10 devices per user (409 `PushDevice.LimitReached`). **API** (`AccountPushDevicesController`, own devices only, `[Authorize]` user token; the token is never returned, only `tokenHint`, its last six characters): `GET /account/push-devices`; `POST /account/push-devices { token, platform, name? }` (idempotent per token: a heartbeat updates `LastSeenAt`); `DELETE /account/push-devices/{id}` (404 `PushDevice.NotFound` also for someone else's id); `POST /account/push-devices/test { deviceId?, title?, body? }` (`auth` rate limit; sends to ALL of the caller's devices or just `deviceId`, never another user or a raw token) returns `{ attempted, delivered, pruned, failed }` (404 `PushDevice.NoDevices`). Register and test are `[RequiresCapability(NotificationPush)]` (403 `Feature.Disabled` while push is inactive, which is the shipped default with the Logging sender); list and remove are deliberately ungated so a user can always clean up. Register, test and remove are `IForbiddenInSupportSession`. Activity log: `PushDevice` `Registered`/`Moved`/`Removed` (platform only in the metadata). **Delivery**: `IPushDeliveryService` (`PushDeliveryService`) sends one message to every device of a user through `IPushNotificationSender` and counts the outcome; provider failures are never thrown. `FirebasePushSender` classifies a failed FCM v1 response with the pure `FcmErrorClassifier` into a `PushSendException` (`IsTokenInvalid`, `IsTransient`, `ProviderCode`): `UNREGISTERED` (404) and an `INVALID_ARGUMENT` field violation on the token mean the token is dead, so the device is **pruned** (deleted); 401/403/429/5xx and payload errors keep the device and count as failed. The raw FCM body (which can echo the token) and the full token are never logged or put in a message (`PushRecipient.Hint`). **MFA by push**: `EnableMfa` (Push) now accepts a registered device (the older single `MfaSettings.DevicePushToken` still works as a fallback), `GET /account/mfa` `hasDevicePushToken` is true for either, and `SendMfaCode` for Push sends the code to every registered device through the existing dispatcher (the strategy recipient `user:{id}`, see `PushRecipient`), failing with 500 `Push.DeliveryFailed` when no device could be reached; one dead token never blocks the others. **Not built / not verified**: no real Firebase send was ever run (no credentials), so "delivered" means the provider accepted the message, not that a device displayed it; obtaining a token in the browser (Firebase web SDK, service worker, permission prompt) and registering it from the client is not built (the client has a list/remove/test tab, flagged coming soon, `pushDevices`); there is no automatic cleanup of devices not seen for a long time, and `DevicePushToken` has no writer left in the API.

### Phone confirmation by SMS and the MFA number lock (Phase 6)
A phone number is either confirmed or not. `PhoneNumber.IsVerified`/`VerifiedAt` (migration `AddPhoneVerification`, which also starts the oldest number of every user who already has SMS or WhatsApp MFA on as confirmed, because they proved it when they enabled the channel) and the `PhoneVerificationCodes` table (`PhoneNumberId` FK cascade, `UserId` plain, `CodeHash`, `ExpiresAt`, `ConsumedAt`, `FailedAttempts`). **Endpoints** (`AccountPhoneNumbersController`, `auth` rate limit, `IForbiddenInSupportSession`): `POST /account/phone-numbers/{id}/send-code` and `POST /account/phone-numbers/{id}/confirm { code }`, both `[RequiresCapability(Capability.PhoneVerification)]` (service kind Sms), so with the SMS service inactive (the Logging default) they answer 403 `Feature.Disabled` and nothing is sent. **Code** (`IPhoneVerificationCodeIssuer`): 6 digits (`RandomNumberGenerator`), stored only as a hash scoped to the number (`PhoneVerificationCodeIssuer.CodeKey`), 10 minutes, a new code retires every open one of that number, the SMS cooldown (409 `Phone.ResendTooSoon`) and the hourly cap counted over all the user's numbers (409 `Phone.TooManyCodes`) come from `IChannelLimitsProvider.GetMessagingAsync` (the Twilio integration's `smsCooldownSeconds`/`maxMessagesPerHour`, defaults 60 s / 10); the number must be made E.164 by `WhatsAppAddress.TryNormalize(dialCode, number)` (never guesses a country; 422 `Phone.InvalidNumber`); a refused number is 422 `Phone.NotReachable`, any other send failure 500 `Phone.SendFailed` (provider detail only in the log, masked). **Confirm**: checks only that number's newest code (constant-time), burns it after 5 wrong guesses, every failure is 401 `Phone.InvalidCode`; success stamps the number and logs `User/PhoneVerified`; an already confirmed number confirms quietly and gets no new code (409 `Phone.AlreadyVerified`); another user's number is 404 `PhoneNumber.NotFound`. **Rules that follow** (`PhoneNumberRules`, `User.GetMfaPhoneNumber`): SMS and WhatsApp MFA deliver to, and can only be enabled with, the oldest CONFIRMED number in E.164 (409 `Mfa.PhoneNotConfirmed`; `Mfa.PhoneNumberRequired` when there is no number at all); changing `DialCode`/`Number` (phone-numbers endpoint or the profile phone field) clears the confirmation and burns open codes; **decision #12**: while SMS or WhatsApp MFA is on, the number it delivers to cannot be changed or removed (409 `PhoneNumber.LockedByMfa`, also for a platform admin's `UpdateUser` phone list, which keeps unchanged numbers' rows and so their confirmed state), the name can, other numbers are free, and turning the channel off frees it. `GET /account/phone-numbers` returns `isVerified`; `GET /account/mfa` adds `hasConfirmedPhoneNumber`. `TwilioSmsSender` is hardened like the WhatsApp sender (E.164, 30 s timeout, `SmsSendException` with `IsTransient`/`HttpStatus`/`ProviderCode`, `TwilioErrorClassifier` with the SMS codes, masked numbers and no secrets, message text or raw Twilio body in logs). **Sign-in by phone (Phase 6, migration `AddPhoneLogin`, `20261207110000`)**: `PhoneNumber.NormalizedNumber` holds the E.164 value while the number is confirmed (set by `ConfirmPhoneNumberCommandHandler`, cleared by `PhoneNumberRules.ClearVerification`, by `IUserRepository.ClearPhoneConfirmationsAsync` when `DeleteUser` soft-deletes the account), with the partial unique index `IX_PhoneNumbers_NormalizedNumber` (`IsVerified AND NormalizedNumber IS NOT NULL`). Confirming a number another account holds is 409 `Phone.AlreadyConfirmedByAnotherAccount`, checked only AFTER the right code (no oracle from asking for a code) and again through the index for races (`IPhoneVerificationCodeRepository.TrySaveConfirmationAsync`). `LoginQueryHandler.FindUserAsync`: `@` = email; a leading `+` = phone only; otherwise username first, then (only when no such username) a `00...` phone reading, via `PhoneNumberRules.TryParseLoginIdentifier` and `IUserRepository.GetByConfirmedPhoneWithRoleAsync`. Only the international form matches, the password is still required, MFA/lockout/rate limit are the login ones, and every failure (unknown, unconfirmed, malformed, feature off) is the same generic 401 with one dummy hash check; logs carry the number masked. Gate: platform feature key `phoneLogin` (`FeatureRegistry`, group Access, default on; platform level only because sign-in is anonymous; `IFeatureGate.IsPlatformEnabledAsync`), echoed as `phoneLogin` in public `GET /settings`; deliberately NOT tied to the SMS service being active (signing in sends nothing). The migration resolves pre-existing duplicate confirmations before building the index (SQL in `PhoneLoginMigrationSql`: deleted accounts give theirs up, the number an account's SMS/WhatsApp MFA uses wins, then the oldest confirmation; losers are unconfirmed and logged `User/PhoneUnconfirmed`, not reversed by `Down`). Decision #12 is unchanged. Password reset and the MFA reset still take email or username only. Details: `docs/backend/auth.md`. **Not built**: the `twilio` test-send endpoint, security-alert SMS still goes to the first number even if unconfirmed, and a real Twilio round trip (no credentials; the sender and flow are tested against fakes only, nothing was sent for real).

### WhatsApp notification outbox (Phase 10)
`POST /notifications/send` with the WhatsApp flag (`Channels` bit 8) delivers the notification on WhatsApp as well as in the inbox. **No new endpoint, permission or feature key.** `SendNotificationCommand` implements `ICapabilityRequest` (`Capability.NotificationWhatsApp` when the flag is set), so `CapabilityBehavior` answers 403 `Feature.Disabled` while the WhatsApp service is inactive (`IServiceRegistry`: the sender really delivers and the `twilio` row is valid); the MFA-WhatsApp switch is deliberately separate. The handler then queues one `NotificationOutboxMessage` per recipient inside the same `SaveChanges` as the notification: the recipient's first (oldest) phone number (`IUserRepository.GetFirstPhoneNumbersAsync`) normalised to E.164 by `WhatsAppAddress.TryNormalize(dialCode, number)` (a number without a country is skipped, never guessed), the body rendered by `NotificationTemplates.RenderWhatsApp` (one default template per `NotificationType`; placeholders `{title}`, `{body}`, `{link}`, `{type}`; single pass; 1500 chars; overrides in `NotificationOutbox:WhatsAppTemplates:<Type>`). Entity in `Core.Domain/Notifications/`: `NotificationOutboxMessage` (`NotificationId` FK cascade, `UserId` no FK, `Channel`, `Recipient`, `Body`, `Status` Pending/Sent/DeadLetter, `AttemptCount`, `NextAttemptAt`, `LockedUntil`, `LastErrorCode`, `LastError`, `CreatedAt`, `CompletedAt`; indexes `(Status, NextAttemptAt)` and `NotificationId`). Migration `AddNotificationOutbox` (id `20261204210000`, hand-written in the existing snapshot style) also seeds the `NotificationOutboxDispatch` job definition.
**Delivery** runs on the jobs engine like webhooks: after the save the handler calls `INotificationOutboxScheduler.EnqueueDispatch()` (Hangfire `NotificationOutboxJobs.DispatchAsync`, no automatic Hangfire retry, never throws); the tracked per-minute job `NotificationOutboxDispatch` (`JobDefinition.NotificationOutboxDispatchId`, `…1940`, `* * * * *`, command `RunNotificationOutboxDispatchCommand`) sends what is due or lost and purges finished rows past `NotificationOutbox:RetentionDays`. `NotificationOutboxProcessor` claims each row with an atomic `LockedUntil` update (two workers never send one message twice), skips (dead-letters with a reason) a message whose notification was deleted or expired, and sends through `INotificationDispatcher.DispatchNotificationAsync(MfaChannel.WhatsApp, …)` (the existing strategy pattern; it gates on `CapabilityMap.ForNotificationChannel`, not on the MFA switch). Outcomes: success is `Sent`; a transient failure (`WhatsAppSendException.IsTransient`, a service switched off right now, an unexpected exception: only its type is recorded) stays `Pending` with backoff 1 min, 5 min, 30 min, 2 h, 6 h; a permanent failure, or the `MaxAttempts`-th (5) attempt, is `DeadLetter` with `LastErrorCode` and a sanitised `LastError`. There is no admin view or endpoint for the outbox (Plan.md does not ask for one); the job's run log reports sent/retrying/dead-lettered counts.
**Twilio sender hardening** (`TwilioWhatsAppSender`): both numbers are normalised to `whatsapp:` + E.164 (an invalid recipient is refused before any request as a permanent failure), 30 s timeout, every failure is a `WhatsAppSendException` (derives from `InvalidOperationException`) with `IsTransient`, `HttpStatus`, `ProviderCode`, classified by `TwilioErrorClassifier` (permanent Twilio codes such as 21211, 63003, 63015, 63016, 21610 win over the HTTP status; 429, 408, 5xx, 401/403 and the volume codes 20429, 63018, 63038 are transient). Logs and messages carry the Twilio code and a masked number (`WhatsAppAddress.Mask`) only, never the credentials, the message text or Twilio's raw response (which can echo the number). Not built: real Twilio sandbox sends need credentials and were not run; WhatsApp template messages (outside the 24-hour window, code 63016) are not supported; Email and SMS notification channels are still stored but not delivered. Tests replace `INotificationOutboxScheduler` with `TestNotificationOutboxScheduler` and drive the processor explicitly; `CapturingWhatsAppSender.FailWith` simulates provider failures.

### Domain outbox (`OutboxEvents`)
A command handler adds an `OutboxEvent` (`Core.Domain/Events`, `OutboxEvent.Create(type, aggregateType, aggregateId, payloadJson, workspaceId, now)`) to the context before the SAME `SaveChanges` as its own change, so the event exists if and only if the change was saved. Columns: `WorkspaceId` (nullable, no FK, so the row outlives the workspace; null = global), `Type`, `AggregateType`, `AggregateId`, `Payload` (JSON, ids only, no secrets), `OccurredAt`, `ProcessedAt`, `Attempts`, `NextAttemptAt`, `LastError`. There is no status column: `ProcessedAt` set = done, `Attempts` below the maximum and `NextAttemptAt` passed = due, attempts used up = dead letter (kept with `LastError`). Handlers implement `IOutboxEventHandler` (`EventType`, `HandleAsync`) and are found by `Type`; delivery is at least once, so a handler must be idempotent on the event id, and throwing means "try again later". `PushOutboxEventHandler` (`Core.Application/Common/Events`) is the base class for "this event becomes a push": it sends each `PushMessage` through `IPushDeliveryService` and skips users with no device. The tracked per-minute job `DomainOutboxDispatch` (`JobDefinition.DomainOutboxDispatchId`, `…1960`, `* * * * *`, `RunDomainOutboxDispatchCommand` on `StarterRecurringJobs`) runs `DomainOutboxProcessor`: it claims each event by pushing `NextAttemptAt` forward by the lease (two workers never run one event), backs off 1 min, 5 min, 30 min, 2 h, 6 h, dead-letters the event whose attempts are used up, and an event with no registered handler fails the same way so it stays visible. Config `DomainOutbox:*`: `Enabled` (true), `MaxAttempts` (5), `BatchSize` (100), `ClaimLeaseSeconds` (120), `RetentionDays` (30; processed events are deleted, dead letters never). Migration `AddOutboxEvents`. This is separate from the WhatsApp `NotificationOutboxMessage` outbox. Nothing writes or handles a concrete event yet: it is the seam for your own features.

### Media uploads (`MediaAssets`)
Direct-to-storage image upload: the client never sends the bytes to the API. `POST /media/uploads` validates the declared type (`Media:AllowedImageTypes`: JPEG, PNG, WebP), size (`Media:MaxImageBytes`, 5 MB) and dimensions (`Media:MaxImageWidth` / `MaxImageHeight`, 4096), creates a `Pending` `MediaAsset` (server-generated key `media/{workspace}/{id}.{ext}`) and returns a presigned PUT (`Media:UploadUrlMinutes`, 15). The client PUTs the file to R2, then `POST /media/{id}/uploaded` checks the stored object with a HEAD request: missing = 409 `Media.NotUploaded`; size or content type not as declared = `Failed`, object deleted, 422 `Media.Rejected`; otherwise `Uploaded`. `GET /media/{id}` returns the status. Every read names the workspace AND the owner (there is no global tenancy filter), so anything else is 404 `Media.NotFound`. Only `CloudflareFileStorageService` implements `IMediaStorage`; with the Local provider every upload answers 409 `Media.StorageNotConfigured`. Limits: no processing worker (nothing sets `Processing` or `Ready`, the file content is never inspected or re-encoded, so do not show an `Uploaded` object to other users as trusted), abandoned uploads are not cleaned up, deleting a user or workspace leaves the stored object behind, images only, no upload rate limit, never run against a real R2 bucket. Migration `AddMediaAssets`.

### Background jobs engine (Hangfire)
Generic engine, shared with the apps built on this starter (same behaviour and API). **Entities** in `Core.Domain/Jobs/`: `JobDefinition` (unique `Key`, cron, `TimeZoneId`, `IsEnabled`, `LogRetentionDays`, `MaxLogLinesPerRun`; seeded with stable ids through `HasData`, so a new job is a migration), `JobRun`, `JobRunLog`. **Execution**: Hangfire with `Hangfire.PostgreSql` (schema `hangfire` inside CoreDb, no separate connection string) is wired by `AddJobsEngine` (`Core.Api/Jobs/JobsHosting.cs`, called from `Program.cs` after `AddInfrastructure` because it overrides `IJobRunEventPublisher`); `app.SyncJobSchedulesAsync()` runs after seeding and turns enabled definitions into recurring jobs. A job is a method on `StarterRecurringJobs` that wraps a MediatR command in `IJobRunner` (`TrackedJobExecutor`): it creates or continues the `JobRun`, buffers log lines and progress from `IJobExecutionContextAccessor.Current` (ambient, so handlers just inject the accessor) and flushes them in batches through `IDbContextFactory<CoreDbContext>` (`JobLogDbContextFactory`, no interceptors) so a failing run still keeps its logs. `HangfireJobScheduler` maps a key to its method (manual and recurring) and `IsKnownKey`; a definition with an unknown key is never scheduled. **Sample jobs**: `JobRunLogRetention` (`…1903`, `0 2 * * *`) deletes logs past each definition's retention in 5,000-row batches, `SampleHeartbeat` (`…1920`, `0 * * * *`) writes a few log lines and progress steps, `MfaResetCompletion` (`…1950`, `* * * * *`) applies due self-service MFA resets, `DomainOutboxDispatch` (`…1960`, `* * * * *`) runs due domain events. **API**: `JobsController` (`/api/v1/jobs`, nine endpoints, see the table) is handler-gated on `IsPlatformAdmin` (403 `Jobs.SuperAdminOnly`), no `PermissionCatalog` entry and no feature key. `PUT /jobs/{key}/schedule` validates cron (5 or 6 fields, at least 60 s apart, IANA zone), saves and re-syncs Hangfire; a manual trigger works while a job is disabled and creates a `Scheduled` run with `TriggeredBy`. Cron description and next occurrences come from `IJobCronService` (Cronos + CronExpressionDescriptor + TimeZoneConverter). **SignalR**: `JobsHub` at `/api/v1/hubs/jobs` (platform admin; `JoinJobs`, `JoinRun(runId)`, `LeaveRun(runId)`; events `job.run.status`, `job.run.progress`, `job.run.logs`; JWT from the `access_token` query string like the notification hub); `SignalRJobRunEventPublisher` formats every timestamp as `ddMMyyyy HH:mm:ss` UTC itself because the starter's SignalR protocol has no `DateTimeOffsetFormatConverter`. Tests replace `IJobScheduler` and `IJobScheduleSynchronizer` with `TestJobScheduler`/`TestJobScheduleSynchronizer` (Hangfire is not started by `IntegrationTestBase`). Run retention of the logs themselves is each definition's `LogRetentionDays`, enforced by the retention job (not by `DataRetentionService`).

### Phase 19 hardening (security checkup, report in `docs/security-checkup.md`)
- **Live permissions.** `PermissionAuthorizationHandler` checks the token's `permission` claim AND the caller's live permission set from `ICallerContextService` (loaded once per request, so no extra query). A role that loses a permission is refused on the next request, not when the 15-minute token expires. A caller whose context cannot be resolved is left to the handler, which answers its own 401.
- **New-device login alert.** `INewDeviceLoginAlerter` runs in password login, MFA verify and Google sign-in just before the session's refresh token is issued. `NewDeviceLoginRule` compares the user-agent family (digits stripped) with the user's last 50 refresh-token rows from the last 90 days; an unseen family writes a `NewDeviceLogin` activity row (no raw IP or agent) and sends the `NewDeviceLogin` security alert. Alert only, never a refusal, never throws. It deliberately ignores the IP (network changes are noise; hopping inside a session is the Phase 18 signal).
- **Atomic code attempts and consumption.** Email verification, phone confirmation and password-reset codes spend an attempt with `TryReserveAttemptAsync` (one conditional `ExecuteUpdate`) BEFORE comparing, so parallel guesses cannot share one counted attempt; a wrong guess that used the last attempt burns the code (`BurnIfExhaustedAsync`), and a RIGHT guess spends it with `TryConsumeAsync` (`ConsumedAt` set only while still null, true for exactly one caller), so two parallel submissions of the correct code cannot both succeed. The MFA one-time code (`IMfaOneTimeCodeRepository.TryConsumeAsync`) and recovery codes (`IRecoveryCodeRepository.TryConsumeAsync`) are spent the same way.
- **Atomic wrong-attempt counter.** A wrong password (`LoginQueryHandler`) or wrong MFA code (`VerifyMfaCommandHandler`) goes through `IUserRepository.RegisterFailedLoginAsync`: one `ExecuteUpdate` adds 1 to `User.FailedLoginCount`, a second sets `LockedUntil` and resets the counter when it reached `User.MaxFailedLogins`. No tracked read-modify-write, so a burst of parallel guesses is counted in full. The success path still resets the counter through the tracked entity (unchanged).
- **MFA challenge is single-use.** The 5-minute challenge JWT carries a `jti`; `VerifyMfaCommandHandler` consumes it (`IConsumedMfaChallengeRepository.TryConsumeAsync`, insert into `ConsumedMfaChallenges` whose primary key is the `jti`, a duplicate is the "already used" signal) only AFTER the code verified and BEFORE any token is issued. A wrong code never consumes it (the person may retry, bounded by the lockout); a replay or a parallel twin is 401 `Auth.InvalidMfaChallenge`. `IMfaChallengeTokenService.ValidateChallenge` returns `MfaChallengeInfo(UserId, TokenId, ExpiresAt)`; `DataRetentionService` deletes markers past their expiry. Migration `AddConsumedMfaChallenges` (`20261206110000`).
- **Google `nonce` is required.** `SignInWithGoogleCommand` and `LinkGoogleAccountCommand` carry `Nonce` (16-128 URL-safe characters, 422 otherwise). The client generates it (`createGoogleNonce`, 16 random bytes), passes it to `google.accounts.id.initialize({ nonce })` and posts it with the ID token; `IGoogleTokenValidator.ValidateAsync(idToken, expectedNonce)` requires the token's `nonce` claim to equal it (constant-time compare, 401 `Auth.InvalidExternalToken` otherwise, never an exception). It binds a token to the browser that asked Google for it; it is not server-issued, so it does not stop an attacker who controls the browser itself. There is no "absent" mode: a client that does not send a nonce is refused.
- **Push token takeover.** `RegisterPushDeviceCommandHandler` no longer lets the last writer win. A token held by ANOTHER account is moved only when that registration has been silent for `RegisterPushDeviceCommandHandler.MoveAfterIdle` (30 days of `LastSeenAt`); otherwise 409 `PushDevice.TokenInUse` and nothing changes. The holder frees a token at once by removing the device. A shared browser therefore needs the previous user to remove the device (or 30 days of silence); the price of that is accepted because a push token can receive MFA codes.
- **Paging and N+1s.** The admin lists are paged on the server (the old `ListLimits` ceilings are gone). Convention (`Core.Application/Common/Paging`): `GET` takes `page` (1-based) and `pageSize` (default 50, max 100; out-of-range values are clamped, never an error) and answers `PagedResponse<T>` = `{ items, page, pageSize, totalCount, totalPages }` in the usual `data` wrapper, ordered by a stable key with an id tie-break. Paged: `GET /workspaces` (+ `search` on name or display name), `GET /roles` (+ `search`), `GET /workspaces/{id}/members` (+ `search` on email, username or first/last name), `GET /workspaces/{id}/invites`, `GET /workspaces/{id}/assignable-roles`, `GET /workspaces/mine/api-keys`. `search` is a case-insensitive contains (`SearchPattern.Contains` escapes `%`, `_` and `\`, so a wildcard typed by a user is a literal). The member mutations still use the tracked, complete `GetByWorkspaceIdAsync`. `GET /users` was already paged and is unchanged. N+1s removed: `UpdateUser` loads the workspaces of a (de)activated user's admin memberships in one tracked query (`GetTrackedByIdsAsync`), `GetMySessions` reads the active sessions and their rotation samples as no-tracking projections (`ListActiveSessionsAsync`), `GetMyWorkspaces` reads memberships with their workspaces as one projection (`ListMyWorkspacesAsync`), `GetWorkspaces` looks up admins for the returned page only, `GetRoles`/`DeleteWorkspace`/`SetAssistantGrants` as in 19b. Not measured: no query-count assertion exists (the test base has no command interceptor), so these are covered by behaviour tests, not by counted queries.
- **Bulk delete of users.** `POST /users/bulk-delete { userIds }` (`BulkDeleteUsersCommand`, `users.delete`, `[RequiresFeature(users)]`): 1 to 100 distinct non-empty ids (422 otherwise). Each id is judged on its own through the same `UserDeletionGuard` the single delete uses (not yourself, `UserScopeAuthorizer`, last platform admin) and saved on its own, so one refusal never blocks or rolls back the others. The answer is `{ requested, deleted, failed, results: [{ userId, success, errorCode, message }] }` (200 even when some ids failed; an unknown or already deleted id is `User.NotFound`). Each deletion is activity-logged as `User/Deleted` with metadata `{ bulk: true }`, so the webhook `user.deleted` event fires per user.
- **Changelog writes** are platform-admin only (`ChangelogGuard`, 403 `Changelog.PlatformAdminOnly`) on top of `changelog.write`: the changelog is app-wide.
- **Rate limits.** `InvitesController` (public lookup and accept) uses the per-IP `auth` policy; `POST /notifications/send` and `POST /workspaces/{id}/invites` use the per-IP `outbound-send` policy (`RateLimiting:OutboundSend:PermitLimit` 30 / `WindowSeconds` 60).
- **Links.** `Notification.Link` accepts only http(s) or an app-relative path (`SafeLink.IsSafe`); social links keep free-form handles but refuse a named non-http scheme such as `javascript:` (`SafeLink.IsNotScriptable`).
- **Headers.** Every `/api` response carries `Cache-Control: no-store`; `UseHsts()` runs outside Development.

### Workspace scoping rules (enforced in handlers)
- `CallerContext.WorkspaceId` is the **session workspace** (the `workspace_id` claim); every scoped check goes through the caller's `WorkspaceMembership` there
- `User.IsPlatformAdmin` — never a role level — is the only platform-operations flag; identity writes on other users are platform-admin only (`UserScopeAuthorizer`)
- Non-platform callers see only users they share an active membership with ("connections"), and only co-members whose role Level in the shared workspace is numerically above the caller's own — `GET /users` and `GET /users/{id}` apply the same rule
- Admins can only assign permissions they themselves hold, and roles with a higher Level number than their own
- Workspaces are flat — `Workspace` has no parent/children; the tree was removed in Stage B and workspace creation is `POST /api/v1/workspaces`

---

## Domain Model

```
Workspace (aggregate root)
  ├── Kind: WorkspaceKind (Personal | Managed) — fixed at creation, no update path
  ├── PasswordChangeRequiredSince?: DateTimeOffset — Managed only; members whose password predates it must change it
  ├── IsSuspended / SuspendedAt / SuspendedBy / SuspensionReason — direct platform-admin suspension (Phase 17); separate from IsActive (cascade); IsUsable = IsActive && !IsSuspended
  ├── DisplayName? / LogoUrl? / TimeZone? / Currency? — branding and settings (Phase 11), all null until a workspace admin sets them
  ├── MfaResetDelegated: bool — platform admin delegated MFA reset to this organisation's admins (off by default)
  ├── AllowedDomains: List<string> — Managed only; exact email domains accepted for NEW members
  └── (members via WorkspaceMembership) — flat, no parent/child tree (removed in Stage B)

User → Email? (nullable: username-only users), IsPlatformAdmin, IsAssistant (support user, S6), LastWorkspaceId?, MustChangePassword, PasswordChangedAt?, MustChangeCredentials — role/workspace mirrors removed in A5; membership is authoritative. MustChangeCredentials is seeded true on the well-known dev admin (admin@example.com) so the first login forces a credential rotation; cleared only by POST /api/v1/account/credentials/initial, which must change both the email and the password.
  ├── HasLocalPassword: bool — false only for accounts created by Google sign-in (guards unlinking the last sign-in method)
  ├── PushDevices: List<PushDevice> (own table, no navigation on User) — Token (unique), Platform (web/android/ios), Name?, LastSeenAt; at most 10 per user, deleted with the user (Phase 7)
  ├── ExternalLogins: List<ExternalLogin> — Provider ("google"), Subject (the provider `sub`), Email?, unique (Provider, Subject) and (UserId, Provider)
  ├── WorkspaceMemberships: List<WorkspaceMembership> — per-workspace role, the source of truth for access
  ├── FirstName?, LastName?           — no DisplayName column; compose client-side if needed
  ├── ProfilePicUrl?                  — renamed from AvatarUrl
  ├── soft delete: IsDeleted, IsActive
  ├── EmailVerified, Gender (Male/Female only — enum, no third option)
  ├── Addresses: List<Address>        — Label, Street, Floor, City, PostalCode, Country
  ├── SocialLinks: List<SocialLink>   — Name, Link (replaces the old Facebook/Twitter/LinkedIn/Pinterest columns)
  ├── PhoneNumbers: List<PhoneNumber> — Name?, DialCode?, Number, IsVerified, VerifiedAt?, NormalizedNumber? (E.164 while confirmed, unique among confirmed numbers; confirmed by an SMS code, Phase 6; codes in PhoneVerificationCodes)
  ├── Mfa: MfaSettings   — separate table, one-to-one, UserId is both PK and FK:
  │   IsTotpMfaEnabled, TotpSecretEncrypted, TotpEnabledAt, PreferredMfaChannel,
  │   IsEmailMfaEnabled, IsSmsMfaEnabled, IsWhatsAppMfaEnabled, IsPushMfaEnabled, DevicePushToken
  └── Notifications: NotificationSettings — separate table, one-to-one, UserId is both PK and FK:
      Desktop, UnreadMessageBadge, Email (jsonb array of opted-in categories), NotifyMeAbout

Role → WorkspaceId? (null = global), Level (1=Admin, 2+=custom — 0 retired with the SuperAdmin role)
  └── RolePermissions → Permission

ApiKey → WorkspaceId, Name, Prefix, KeyHash (SHA-256), Scopes, CreatedByUserId, ExpiresAt?, LastUsedAt?, RevokedAt? — per-workspace API key (Phase 13); the plaintext is never stored
AssistantGrant → UserId, WorkspaceId, RoleId — the (organisation, role) pairs a support user may enter in a support session (unique per triple)
RefreshToken → UserId, SessionId (stable across rotation), CurrentWorkspaceId?, TokenHash (SHA256), IpAddress, UserAgent, ExpiresAt, RevokedAt?  (the rows of one SessionId are the rotation chain read by the Phase 18 anomaly signal)
RecoveryCode → UserId, CodeHash, UsedAt?                          — single-use MFA backup codes
EmailVerificationToken → UserId, TokenHash, ExpiresAt, ConsumedAt?, IsCode (6-digit one-time code vs legacy link token), FailedAttempts
MfaOneTimeCode → UserId, Channel (MfaChannel), CodeHash, ExpiresAt, UsedAt?  — dispatch-channel codes only, never Totp
ActivityLog  → Action, EntityType, EntityId, PerformedBy, IpAddress, Metadata

Notification → Title, Body, Type, Channels ([Flags] Internal 1, Email 2, SMS 4, WhatsApp 8; only Internal and WhatsApp are delivered), TargetScope
  └── UserNotifications: List<UserNotification>  → per-recipient read/archive state
NotificationOutboxMessage → NotificationId (cascade), UserId, Channel, Recipient (E.164), Body, Status (Pending/Sent/DeadLetter), AttemptCount, NextAttemptAt?, LockedUntil? (claim lease), LastErrorCode?, LastError?, CreatedAt, CompletedAt?   — Phase 10 WhatsApp outbox

Ticket → WorkspaceId, CreatedByUserId, AssigneeUserId?, Status
  └── Comments: List<TicketComment>  → owned by user, assignee, workspace-scoped

ChangelogRelease → Version (unique), ReleasedAt   — app-wide, not workspace-scoped
  └── Entries: List<ChangelogEntry>  → Type (Added/Changed/Deprecated/Removed/Fixed/Security), Description, SortOrder

AppSettings → singleton row, always looked up by AppSettings.SingletonId — never create a second one
  ├── (PasswordResetCode → UserId, CodeHash, ExpiresAt, ConsumedAt?, FailedAttempts; S10 self-service reset)
  ├── (MfaResetRequest → UserId, CancelTokenHash, Status Pending/Processing/Completed/Cancelled, CompletesAt, LockedUntil?, ResolvedAt?, ResolvedReason?; Phase 8 delayed self-service MFA reset, one open per user)
  ├── RequireEmailVerification: bool  — gates EmailVerificationBehavior app-wide; seeded false
  │                                    (no real email sender or verify screens ship) — a project
  │                                    turns it on once its email provider is configured
  ├── MfaFeatureEnabled: bool         — when false, MFA stands down app-wide; seeded true
  ├── TokensValidAfter: DateTimeOffset?  — access-token cutoff written by
                                        POST /platform/sessions/revoke-all; null = never used
  ├── SetupCompleted: bool            — first-run setup wizard finished (platform admin); default false
  ├── Mfa{Totp,Email,Sms,WhatsApp,Push}Enabled: bool — per-channel platform switches; seeded true
  └── MfaRetiringChannel?/MfaRetireDeadline? — retire-before-off state (one channel at a time)

JobDefinition → Key (unique), Name, Description, CronExpression, TimeZoneId (IANA), IsEnabled, LogRetentionDays, MaxLogLinesPerRun — app-wide, seeded with stable ids (`Core.Domain/Jobs/`)
  └── JobRun → Status (Scheduled/Running/Succeeded/Failed), ScheduledAt, StartedAt?, CompletedAt?, TriggeredBy?, Error?, Progress*, LogCount
        └── JobRunLog → Sequence (unique per run), Timestamp, ElapsedMs, Level, Message, Source?, Data? (jsonb), Exception?

AppIntegration → Code (stable, seeded via migration HasData only), Name, Description, Img?, Category
  ├── SecretEncrypted?  — via IAppIntegrationSecretProtector, never plaintext
  └── IsEnabled: bool

UserActivityGroup → UserId, Date (epoch day bucket)   — backs GET /account/logs
  └── Events: List<UserActivityEvent>  → Type, DateTime (epoch ms), Ticket?, Status, UserName?, UserImg?, Comment?, Tags?, Files?, Assignee?

WebhookSubscription → WorkspaceId, Name, Url, SecretEncrypted (Data Protection), SecretHint, EventTypes (text[]), IsEnabled, ConsecutiveFailures, DisabledReason?, LastDeliveryAt?, LastSuccessAt?   — Phase 14
  └── Deliveries: List<WebhookDelivery> → EventId, EventType, Payload, Status (Pending/Succeeded/DeadLetter), IsTest, AttemptCount, NextAttemptAt?, LockedUntil? (claim lease), LastStatusCode?, LastError?
        └── Attempts: List<WebhookDeliveryAttempt> → AttemptNumber (unique per delivery), AttemptedAt, DurationMs, StatusCode?, Error?, ResponseSnippet?
```

Most entities extend `AuditableEntity` (`CreatedAt`, `CreatedBy`, `UpdatedAt`, `UpdatedBy`); `ActivityLog`, `FeatureSwitch`, `TicketComment`, `UserNotification`, `NotificationRecipient`, `ChangelogEntry` and the activity-timeline entities extend plain `Entity`. Full ER diagram: `docs/er-diagram.md`.
Populated automatically by `AuditableEntityInterceptor` — never set manually.

---

## API Endpoints

| Controller | Method | Route | Permission |
|---|---|---|---|
| Auth | POST | `/api/v1/auth/register` | public |
| Auth | POST | `/api/v1/auth/login` | public (rate-limited; `identifier` = email, username or confirmed phone number in international form, legacy `email` accepted) |
| Auth | POST | `/api/v1/auth/mfa/send-code` | public (rate-limited, IP-partitioned) |
| Auth | POST | `/api/v1/auth/mfa/verify` | public (rate-limited, IP-partitioned) |
| Auth | POST | `/api/v1/auth/mfa/reset/request` | public (rate-limited; always 200; 403 while email inactive; delayed self-service MFA reset) |
| Auth | POST | `/api/v1/auth/mfa/reset/status` | public (rate-limited; cancel token in the body; 401 `MfaReset.InvalidToken`) |
| Auth | POST | `/api/v1/auth/mfa/reset/cancel` | public (rate-limited; cancel token in the body; 409 once the reset took effect) |
| Auth | POST | `/api/v1/auth/external/google` | public (rate-limited; `googleSignIn` capability; returns tokens or an MFA challenge like login) |
| Auth | POST | `/api/v1/auth/refresh` | cookie |
| Auth | POST | `/api/v1/auth/forgot-password` | public (rate-limited; always 200; 403 while email inactive) |
| Auth | POST | `/api/v1/auth/reset-password` | public (rate-limited; emailed code) |
| Auth | POST | `/api/v1/auth/verify-email` | public |
| Auth | POST | `/api/v1/auth/logout` | cookie |
| Auth | POST | `/api/v1/auth/switch-workspace` | cookie (rate-limited); target must be an active membership |
| Auth | GET | `/api/v1/auth/my-workspaces` | authenticated |
| Invites | GET | `/api/v1/invites/{token}` | public |
| Invites | POST | `/api/v1/invites/{token}/accept` | public |
| Users | GET | `/api/v1/users` | `users.read` |
| Users | GET | `/api/v1/users/{userId}` | `users.read` |
| Users | POST | `/api/v1/users` | `users.create`; a non-platform caller also needs the `usersForceAdd` feature and `users.force-add` (403 `Users.ForceAddNotAllowed`, invite instead) |
| Users | PUT | `/api/v1/users/{userId}` | `users.manage` |
| Users | DELETE | `/api/v1/users/{userId}` | `users.delete` |
| Users | POST | `/api/v1/users/{userId}/restore` | `users.delete` |
| Users | POST | `/api/v1/users/bulk-delete` | `users.delete`; body `{ userIds }` (1-100), per-id results |
| Users | POST | `/api/v1/users/{userId}/reset-password` | `users.manage` |
| Users | GET | `/api/v1/users/{userId}/workspaces` | platform-admin only (handler-gated) |
| UserCredentials | POST | `/api/v1/users/me/change-password` | authenticated |
| UserCredentials | PUT | `/api/v1/users/me/email` | authenticated |
| UserAvatars | POST | `/api/v1/users/me/avatar` | authenticated |
| UserAvatars | DELETE | `/api/v1/users/me/avatar` | authenticated |
| UserAvatars | POST | `/api/v1/users/{userId}/avatar` | `users.manage` |
| UserAvatars | DELETE | `/api/v1/users/{userId}/avatar` | `users.manage` |
| Roles | GET | `/api/v1/roles` | `roles.manage` |
| Roles | POST | `/api/v1/roles` | `roles.manage` |
| Roles | PUT | `/api/v1/roles/{roleId}` | `roles.manage` |
| Roles | PUT | `/api/v1/roles/{roleId}/permissions` | `roles.manage` |
| Permissions | GET | `/api/v1/permissions` | `permissions.read` |
| Permissions | GET | `/api/v1/permissions/mine` | authenticated |
| Workspaces | GET | `/api/v1/workspaces` | `users.read` |
| Workspaces | POST | `/api/v1/workspaces` | authenticated |
| Workspaces | PUT | `/api/v1/workspaces/{workspaceId}` | workspace admin |
| Workspaces | DELETE | `/api/v1/workspaces/{workspaceId}` | workspace admin |
| Workspaces | POST | `/api/v1/workspaces/{workspaceId}/leave` | workspace member |
| Workspaces | GET | `/api/v1/workspaces/{workspaceId}/members` | workspace admin |
| Workspaces | POST | `/api/v1/workspaces/{workspaceId}/members` | workspace admin |
| Workspaces | PUT | `/api/v1/workspaces/{workspaceId}/members/{userId}` | workspace admin |
| Workspaces | DELETE | `/api/v1/workspaces/{workspaceId}/members/{userId}` | workspace admin |
| Workspaces | GET | `/api/v1/workspaces/{workspaceId}/assignable-roles` | workspace admin |
| Workspaces | POST | `/api/v1/workspaces/{workspaceId}/invites` | workspace admin |
| Workspaces | GET | `/api/v1/workspaces/{workspaceId}/invites` | workspace admin (handler-gated, `inviteByEmail` feature) |
| Workspaces | POST | `/api/v1/workspaces/{workspaceId}/invites/{inviteId}/resend` | workspace admin (handler-gated, `inviteByEmail` feature + invites capability) |
| Workspaces | DELETE | `/api/v1/workspaces/{workspaceId}/invites/{inviteId}` | workspace admin (handler-gated) |
| Webhooks | GET | `/api/v1/workspaces/{workspaceId}/webhooks/event-types` | workspace admin (handler-gated) |
| Webhooks | GET | `/api/v1/workspaces/{workspaceId}/webhooks` | workspace admin (handler-gated) |
| Webhooks | POST | `/api/v1/workspaces/{workspaceId}/webhooks` | workspace admin (handler-gated) |
| Webhooks | GET | `/api/v1/workspaces/{workspaceId}/webhooks/{webhookId}` | workspace admin (handler-gated) |
| Webhooks | PUT | `/api/v1/workspaces/{workspaceId}/webhooks/{webhookId}` | workspace admin (handler-gated) |
| Webhooks | DELETE | `/api/v1/workspaces/{workspaceId}/webhooks/{webhookId}` | workspace admin (handler-gated) |
| Webhooks | POST | `/api/v1/workspaces/{workspaceId}/webhooks/{webhookId}/rotate-secret` | workspace admin (handler-gated) |
| Webhooks | POST | `/api/v1/workspaces/{workspaceId}/webhooks/{webhookId}/test` | workspace admin (handler-gated) |
| Webhooks | GET | `/api/v1/workspaces/{workspaceId}/webhooks/{webhookId}/deliveries` | workspace admin (handler-gated) |
| Webhooks | GET | `/api/v1/workspaces/{workspaceId}/webhooks/{webhookId}/deliveries/{deliveryId}` | workspace admin (handler-gated) |
| ApiKeys | GET | `/api/v1/workspaces/mine/api-keys` | workspace admin (handler-gated, `apiKeys` feature); user session only |
| ApiKeys | GET | `/api/v1/workspaces/mine/api-keys/scopes` | workspace admin (handler-gated, `apiKeys` feature) |
| ApiKeys | POST | `/api/v1/workspaces/mine/api-keys` | workspace admin (handler-gated, `apiKeys` feature, not in a support session); returns the key once |
| ApiKeys | DELETE | `/api/v1/workspaces/mine/api-keys/{apiKeyId}` | workspace admin (handler-gated, not feature-gated) |
| ApiKeys | GET | `/api/v1/api-key/me` | `X-Api-Key` (the calling key; a user token gets 403) |
| Workspaces | POST | `/api/v1/workspaces/{workspaceId}/password-change-required` | platform admin or workspace admin (Managed only) |
| Workspaces | GET | `/api/v1/workspaces/{workspaceId}/allowed-domains` | platform admin or workspace admin; returns `{ isManaged, domains }` |
| Workspaces | PUT | `/api/v1/workspaces/{workspaceId}/allowed-domains` | platform admin or workspace admin (Managed only) |
| Workspaces | GET | `/api/v1/workspaces/{workspaceId}/flagged-members` | platform admin or workspace admin |
| Workspaces | GET | `/api/v1/workspaces/mine/settings` | workspace admin of the session workspace (handler-gated); `{ workspaceId, name, displayName, logoUrl, timeZone, currency }` |
| Workspaces | PUT | `/api/v1/workspaces/mine/settings` | workspace admin (handler-gated); body `{ displayName?, timeZone?, currency? }`, blank clears |
| Workspaces | POST | `/api/v1/workspaces/mine/logo` | workspace admin (handler-gated); multipart `file`, returns the URL |
| Workspaces | DELETE | `/api/v1/workspaces/mine/logo` | workspace admin (handler-gated) |
| Workspaces | POST | `/api/v1/workspaces/{workspaceId}/suspend` | platform-admin only (handler-gated); body `{ reason? }` |
| Workspaces | POST | `/api/v1/workspaces/{workspaceId}/reactivate` | platform-admin only (handler-gated) |
| Activity | GET | `/api/v1/activity` | `activity.read` |
| Activity | GET | `/api/v1/activity/users/{userId}` | `activity.read` |
| Activity | GET | `/api/v1/activity/entities/{type}/{id}` | `activity.read` |
| Account | GET | `/api/v1/account/profile` | authenticated |
| Account | PUT | `/api/v1/account/profile` | authenticated |
| AccountSecurity | PUT | `/api/v1/account/security` | authenticated (email-verified) |
| AccountSecurity | POST | `/api/v1/account/credentials/initial` | authenticated (flagged callers only) |
| AccountMfa | GET | `/api/v1/account/mfa` | authenticated |
| AccountMfa | POST | `/api/v1/account/mfa/enable` | authenticated (email-verified) |
| AccountMfa | POST | `/api/v1/account/mfa/confirm` | authenticated (email-verified) |
| AccountMfa | POST | `/api/v1/account/mfa/disable` | authenticated |
| AccountMfa | POST | `/api/v1/account/mfa/recovery-codes/regenerate` | authenticated |
| AccountSessions | GET | `/api/v1/account/sessions` | authenticated |
| AccountSessions | DELETE | `/api/v1/account/sessions/others` | authenticated (email-verified) |
| AccountSessions | DELETE | `/api/v1/account/sessions/{sessionId}` | authenticated (email-verified) |
| AccountPushDevices | GET | `/api/v1/account/push-devices` | authenticated (own devices; ungated) |
| AccountPushDevices | POST | `/api/v1/account/push-devices` | authenticated (`notificationPush` capability; not in a support session) |
| AccountPushDevices | DELETE | `/api/v1/account/push-devices/{deviceId}` | authenticated (own device; ungated; not in a support session) |
| AccountPushDevices | POST | `/api/v1/account/push-devices/test` | authenticated (rate-limited; `notificationPush` capability; not in a support session) |
| AccountExternalLogins | GET | `/api/v1/account/external-logins` | authenticated |
| AccountExternalLogins | POST | `/api/v1/account/external-logins/google` | authenticated (rate-limited; `googleSignIn` capability + `socialLogin` feature; not in a support session) |
| AccountExternalLogins | DELETE | `/api/v1/account/external-logins/{provider}` | authenticated (not in a support session) |
| AccountPhoneNumbers | GET | `/api/v1/account/phone-numbers` | authenticated |
| AccountPhoneNumbers | POST | `/api/v1/account/phone-numbers` | authenticated |
| AccountPhoneNumbers | PUT | `/api/v1/account/phone-numbers/{phoneNumberId}` | authenticated |
| AccountPhoneNumbers | DELETE | `/api/v1/account/phone-numbers/{phoneNumberId}` | authenticated (409 `PhoneNumber.LockedByMfa` for the number SMS/WhatsApp MFA uses) |
| AccountPhoneNumbers | POST | `/api/v1/account/phone-numbers/{phoneNumberId}/send-code` | authenticated (rate-limited; `phoneVerification` capability: 403 `Feature.Disabled` while SMS is inactive) |
| AccountPhoneNumbers | POST | `/api/v1/account/phone-numbers/{phoneNumberId}/confirm` | authenticated (rate-limited; `phoneVerification` capability); body `{ code }` |
| AccountAddresses | GET | `/api/v1/account/addresses` | authenticated |
| AccountAddresses | POST | `/api/v1/account/addresses` | authenticated |
| AccountAddresses | PUT | `/api/v1/account/addresses/{addressId}` | authenticated |
| AccountAddresses | DELETE | `/api/v1/account/addresses/{addressId}` | authenticated |
| AccountSocialLinks | GET | `/api/v1/account/social-links` | authenticated |
| AccountSocialLinks | POST | `/api/v1/account/social-links` | authenticated |
| AccountSocialLinks | PUT | `/api/v1/account/social-links/{socialLinkId}` | authenticated |
| AccountSocialLinks | DELETE | `/api/v1/account/social-links/{socialLinkId}` | authenticated |
| AccountNotificationSettings | GET | `/api/v1/account/notifications` | authenticated |
| AccountNotificationSettings | PUT | `/api/v1/account/notifications` | authenticated |
| AccountBilling | GET | `/api/v1/account/billing` | authenticated |
| AccountLifecycle | POST | `/api/v1/account/email/resend-verification` | authenticated |
| AccountLifecycle | POST | `/api/v1/account/email/verify` | authenticated (reachable while gated) |
| AccountLifecycle | PUT | `/api/v1/account/email/correct` | authenticated, unverified email only (reachable while gated) |
| AccountLifecycle | POST | `/api/v1/account/deactivate` | authenticated (email-verified) |
| AccountDataExport | GET | `/api/v1/account/export` | authenticated |
| AccountLogs | GET | `/api/v1/account/logs` | authenticated |
| Notifications | GET | `/api/v1/notifications` | authenticated |
| Notifications | GET | `/api/v1/notifications/unread-count` | authenticated |
| Notifications | PUT | `/api/v1/notifications/{id}/read` | authenticated |
| Notifications | PUT | `/api/v1/notifications/read-all` | authenticated |
| Notifications | PUT | `/api/v1/notifications/{id}/archive` | authenticated |
| Notifications | DELETE | `/api/v1/notifications/{id}` | authenticated |
| NotificationsAdmin | POST | `/api/v1/notifications/send` | `notifications.manage`; `channels` flag 8 (WhatsApp) also needs the WhatsApp service active (403 `Feature.Disabled`) |
| NotificationsAdmin | GET | `/api/v1/notifications/sent` | `notifications.manage` |
| NotificationsAdmin | GET | `/api/v1/notifications/sent/{id}` | `notifications.manage` |
| NotificationsAdmin | DELETE | `/api/v1/notifications/sent/{id}` | `notifications.manage` |
| Tickets | POST | `/api/v1/tickets` | authenticated |
| Tickets | GET | `/api/v1/tickets` | authenticated |
| Tickets | GET | `/api/v1/tickets/{ticketId}` | authenticated |
| Tickets | PUT | `/api/v1/tickets/{ticketId}/status` | authenticated |
| Tickets | POST | `/api/v1/tickets/{ticketId}/comments` | authenticated |
| Tickets | PUT | `/api/v1/tickets/{ticketId}/assignee` | `tickets.manage` |
| Changelog | GET | `/api/v1/changelog` | `changelog.read` |
| Changelog | GET | `/api/v1/changelog/{releaseId}` | `changelog.read` |
| Changelog | POST | `/api/v1/changelog` | `changelog.write` |
| Changelog | PUT | `/api/v1/changelog/{releaseId}` | `changelog.write` |
| Changelog | DELETE | `/api/v1/changelog/{releaseId}` | `changelog.write` |
| Changelog | POST | `/api/v1/changelog/{releaseId}/entries` | `changelog.write` |
| Changelog | DELETE | `/api/v1/changelog/{releaseId}/entries/{entryId}` | `changelog.write` |
| Settings | GET | `/api/v1/settings` | public |
| Settings | PUT | `/api/v1/settings` | platform-admin only (handler-gated); body `{ requireEmailVerification, mfaFeatureEnabled, forceEmailVerificationAtSignIn? }` |
| Integrations | GET | `/api/v1/integrations` | platform-admin only (handler-gated) |
| Integrations | PUT | `/api/v1/integrations/{id}` | platform-admin only (handler-gated) |
| Integrations | POST | `/api/v1/integrations/{id}/icon` | platform-admin only (handler-gated) |
| Integrations | DELETE | `/api/v1/integrations/{id}/icon` | platform-admin only (handler-gated) |
| Integrations | POST | `/api/v1/integrations/{id}/send-test-email` | platform-admin only (handler-gated) |
| Platform | POST | `/api/v1/platform/sessions/revoke-all` | platform-admin only (handler-gated, rate-limited) |
| Platform | GET | `/api/v1/platform/mfa/channels` | platform-admin only (handler-gated) |
| Platform | GET | `/api/v1/platform/mfa/channels/{channel}/impact` | platform-admin only (handler-gated) |
| Platform | POST | `/api/v1/platform/mfa/channels/{channel}` | platform-admin only (handler-gated, rate-limited) |
| Platform | POST | `/api/v1/platform/users/{userId}/mfa/reset` | platform admin, or delegated organisation admin (ordinary members only) |
| Platform | POST | `/api/v1/platform/users/{userId}/email` | platform admin, or support user for members of granted organisations |
| Platform | POST | `/api/v1/platform/workspaces/{workspaceId}/mfa-reset-delegation` | platform-admin only (handler-gated) |
| Platform | POST | `/api/v1/platform/support-sessions` | platform admin, or support user for granted pairs (rate-limited) |
| Platform | POST | `/api/v1/platform/support-sessions/end` | support-session callers |
| Platform | POST | `/api/v1/platform/assistants` | platform-admin only (handler-gated) |
| Platform | GET | `/api/v1/platform/assistants` | platform-admin only (handler-gated) |
| Platform | PUT | `/api/v1/platform/assistants/{userId}/grants` | platform-admin only (handler-gated) |
| Platform | GET | `/api/v1/platform/features` | platform-admin only (handler-gated) |
| Platform | PUT | `/api/v1/platform/features/{key}` | platform-admin only (handler-gated) |
| Platform | GET | `/api/v1/platform/workspaces/{workspaceId}/features` | platform-admin only (handler-gated) |
| Platform | PUT | `/api/v1/platform/workspaces/{workspaceId}/features/{key}` | platform-admin only (handler-gated) |
| Platform | GET | `/api/v1/platform/setup` | platform-admin only (handler-gated) |
| Platform | POST | `/api/v1/platform/setup/complete` | platform-admin only (handler-gated) |
| Workspaces | GET | `/api/v1/workspaces/{workspaceId}/members/{userId}/features` | workspace admin or platform admin (handler-gated) |
| Workspaces | PUT | `/api/v1/workspaces/{workspaceId}/members/{userId}/features/{key}` | workspace admin or platform admin (handler-gated) |
| Media | POST | `/api/v1/media/uploads` | authenticated (409 unless R2 storage) |
| Media | POST | `/api/v1/media/{mediaId}/uploaded` | authenticated (own asset) |
| Media | GET | `/api/v1/media/{mediaId}` | authenticated (own asset) |
| Jobs | GET | `/api/v1/jobs` | platform-admin only (handler-gated) |
| Jobs | GET | `/api/v1/jobs/{key}` | platform-admin only (handler-gated) |
| Jobs | PUT | `/api/v1/jobs/{key}/schedule` | platform-admin only (handler-gated) |
| Jobs | POST | `/api/v1/jobs/cron/describe` | platform-admin only (handler-gated) |
| Jobs | GET | `/api/v1/jobs/{key}/runs` | platform-admin only (handler-gated) |
| Jobs | GET | `/api/v1/jobs/runs/{runId}` | platform-admin only (handler-gated) |
| Jobs | GET | `/api/v1/jobs/runs/{runId}/logs` | platform-admin only (handler-gated) |
| Jobs | GET | `/api/v1/jobs/runs/{runId}/logs/export` | platform-admin only (handler-gated) |
| Jobs | POST | `/api/v1/jobs/{key}/trigger` | platform-admin only (handler-gated) |

---

## Persistence

- `CoreDbContext` in `Core.Infrastructure/Persistence/`
- Entity configs in `Persistence/Configurations/` (one file per entity, `IEntityTypeConfiguration<T>`)
- Migrations in `Persistence/Migrations/` — always run with both `--project` and `--startup-project`
- Seed data in `OnModelCreating` with stable GUIDs — re-running is idempotent
- UUID PKs everywhere. `numeric(18,2)` for money. `timestamptz` for timestamps.

---

## DI Composition

- `AddApplication()` (`Core.Application/DependencyInjection.cs`) — MediatR, FluentValidation, 10 pipeline behaviors (`UnhandledExceptionBehavior`, `LoggingBehavior`, `ValidationBehavior`, `CapabilityBehavior`, `FeatureBehavior`, `EmailVerificationBehavior`, `EmailVerificationEnforcementBehavior`, `CredentialsChangeEnforcementBehavior`, `PasswordChangeEnforcementBehavior`, `SupportSessionRestrictionBehavior`), `IUserScopeAuthorizer`, `IUserLookupService`, `IOrganisationPolicy` (platform level: `AppSettings` + `IServiceRegistry`), `IServiceRegistry` (Email/Sms/WhatsApp/Push active = sender `DeliversExternally` and valid settings)
- `AddInfrastructure(config)` (`Core.Infrastructure/DependencyInjection.cs`) — jobs engine (`IJobRepository`, `IJobRunner`/`TrackedJobExecutor`, `StarterRecurringJobs`, `IJobScheduler`/`HangfireJobScheduler`, `IJobScheduleSynchronizer`, `IJobCronService`, `IJobExecutionContextAccessor`, `NullJobRunEventPublisher`, singleton `IDbContextFactory<CoreDbContext>`; Hangfire itself, the server and `SignalRJobRunEventPublisher` come from `AddJobsEngine` in Core.Api), `CoreDbContext` (+ `IApplicationDbContext`), all repositories (`IUserRepository`, `IUserQueryRepository`, `IWorkspaceRepository`, `IWorkspaceMembershipRepository`, `IWorkspaceInviteRepository`, `IApiKeyRepository`, `IApiKeyService`, `IRoleRepository`, `IPermissionRepository`, `IRefreshTokenRepository`, `IRecoveryCodeRepository`, `IEmailVerificationTokenRepository`, `IMfaOneTimeCodeRepository`, `IActivityLogRepository`, `IUserActivityGroupRepository`, `INotificationRepository`, `INotificationQueryRepository`, `ITicketRepository`, `IChangelogRepository`, `IAppSettingsRepository`, `IAppIntegrationRepository`), `IAppIntegrationSecretProtector`, `IAppIntegrationSettingsProvider`, `JwtTokenProvider`, `PasswordHasher`, `TokenHasher`, `RefreshTokenGenerator`, `CurrentUserService`, `SessionWorkspaceResolver`, `CallerContextService`, `IActivityLogService`, `IUserActivityTimelineService`, `IImageProcessor`, `IFileStorageService` (Local or Cloudflare R2 based on `FileStorage:Provider`), `ITokenIssuanceService`, `IEmailSender`/`ISmsSender`/`IWhatsAppSender`/`IPushNotificationSender` (Logging dev-stubs, or `ResendEmailSender`/`TwilioSmsSender`/`TwilioWhatsAppSender`/`FirebasePushSender` per `Email`/`Sms`/`WhatsApp`/`Push:Provider`), `INotificationStrategy` ×4 + `INotificationDispatcher` (Strategy pattern over the MFA send channels), `INotificationPusher` (registered here as `NullNotificationPusher`, but `Program.cs` overrides it with `SignalRNotificationPusher` for real SignalR delivery), `ITotpService`/`ITotpSecretProtector`/`IRecoveryCodeIssuer`/`IMfaChallengeTokenService`, `ISecurityAlertDispatcher`, `IAccessTokenCutoff` (singleton — cached `AppSettings.TokensValidAfter` reader for JWT validation; `SetValidAfterAsync` is the write seam used by revoke-all-sessions), `IInstallationSettingsWriter` (scoped — the only write path feature code has to the first-run setup flag), `IAuthCache` (Redis when `Redis:ConnectionString` is set, else `NoOpAuthCache`; caches role permission names via `UserRepository` and feature-switch rows via `FeatureSwitchRepository`; `RoleRepository`/`FeatureSwitchRepository` invalidate before and after every write; keys in `AuthCacheKeys`; fails open — never cache memberships, users or workspaces, they must reflect changes at once), `DataRetentionService` (hosted — daily purge of expired tokens/codes, plus `Retention:ActivityLogDays`/`NotificationDays` in batches), account lockout (10 wrong passwords or MFA codes lock password login for 15 minutes; `User.FailedLoginCount`/`LockedUntil`), PBKDF2 at 600k iterations with rehash-on-login, `Swagger:Enabled` (off outside Development unless set), `DataProtection:CertificatePath` (encrypts the key ring when set), `ISessionRevocationSignal` (registered here as `NullSessionRevocationSignal`; `Program.cs` overrides it with the SignalR implementation after `AddInfrastructure` — last registration wins), `AuditableEntityInterceptor` — plus `AddDataProtection().SetApplicationName(DataProtection:ApplicationName ?? "Core.Api").PersistKeysToDbContext<CoreDbContext>()` (DP keys live in the DB so encrypted TOTP secrets and integration secrets survive restarts; the application name is fixed because the default, the content-root path, would make stored secrets unreadable when the API runs from another folder)

Add new service registrations to the relevant `DependencyInjection.cs`, never directly to `Program.cs`.

---

## Configuration Keys (`appsettings.json`)

| Key | Purpose |
|---|---|
| `ConnectionStrings:CoreDb` | PostgreSQL connection string (also Hangfire's storage: schema `hangfire`, created on first start; jobs have no other config keys — schedules are `JobDefinitions` rows) |
| `Jwt:Key` | HMAC-SHA256 signing key — **no value ships in `appsettings.json`**; Development uses the dev-only key in `appsettings.Development.json`. Everywhere else the app refuses to start without `Jwt__Key` (≥ 32 bytes, e.g. `openssl rand -base64 48`) — enforced by `JwtOptionsValidator` via `ValidateOnStart` |
| `Jwt:Issuer` / `Jwt:Audience` | Token issuer and audience |
| `Jwt:ExpiresInMinutes` | Access token TTL (default 15) |
| `Jwt:SupportSessionMinutes` | Support-session access token TTL (default 30, clamped 1-120; never refreshed) |
| `Cors:AllowedOrigins` | Array of allowed frontend origins |
| `RateLimiting:Auth:PermitLimit` | Max requests per window (default 10) — partitioned per client IP; covers login, register, refresh, reset and verify-email |
| `RateLimiting:Auth:WindowSeconds` | Window size in seconds (default 60) |
| `RateLimiting:OutboundSend:PermitLimit` / `:WindowSeconds` | Requests per window for `POST /notifications/send` and workspace invite-send (30 / 60), partitioned per client IP |
| `RateLimiting:ApiKey:PermitLimit` / `:WindowSeconds` | Requests per window for API-key traffic on the endpoints that accept a key (300 / 60), partitioned per key prefix + client IP; user tokens are not limited by it |
| `ApiKeys:MaxFailuresPerMinute` | Failed `X-Api-Key` attempts per client IP per minute before the API answers 429 (default 20) |
| `Redis:ConnectionString` | StackExchange.Redis connection string; empty = no cache (PostgreSQL every time; the test suite runs this way) |
| `Redis:KeyPrefix` / `Redis:TtlSeconds` | Per-instance key prefix (default `starter`) / safety-net TTL (default 120 s) |
| `Redis:CommandTimeoutMs` / `Redis:FailureBackoffSeconds` | Per-command timeout (250) / pause after a Redis failure (5) |
| `Retention:ActivityLogDays` / `Retention:NotificationDays` | Days to keep (365 / 180); 0 keeps forever |
| `Retention:BatchSize` | Rows per delete statement (5000) |
| `Webhooks:*` | Outbound webhooks (Phase 14): `MaxSubscriptionsPerWorkspace` (10), `MaxPendingDeliveriesPerSubscription` (1000), `MaxPayloadBytes` (65536), `TestEventsPerMinute` (5), `DeliveryRetentionDays` (30), `AutoDisableAfterFailures` (10), `TimeoutSeconds` (10), `AllowInsecureHttp` (false; true in Development), `AllowPrivateNetworks` (false, tests only) |
| `PasswordPolicy:MinLength` | Minimum password length (default 12; max 256 is fixed) |
| `Swagger:Enabled` | OpenAPI + Swagger UI; default on only in Development |
| `DataProtection:CertificatePath` / `:CertificatePassword` | PKCS#12 that encrypts the Data Protection key ring |
| `PasswordPolicy:*` | Complexity rules (MinLength, RequireUppercase, etc.) |
| `Email:Provider` | `"Logging"` (default, dev stub) or `"Resend"` — credentials in the `resend-email` `AppIntegration` row. Flat key, no shipped appsettings section |
| `Email:CodeTemplateAlias` / `Email:SupportEmail` | Alias of the published Resend template used for one-time-code emails (default `code-email`) and the support address shown in its footer. Not secrets, so config, not the integration row. The template variable contract lives in `Core.Application/Common/Email/CodeEmail.cs` |
| `DomainOutbox:*` | Domain event outbox: `Enabled` (true), `MaxAttempts` (5), `BatchSize` (100), `ClaimLeaseSeconds` (120), `RetentionDays` (30) |
| `NotificationOutbox:*` | WhatsApp notification outbox (Phase 10): `MaxAttempts` (5), `DispatchBatchSize` (100), `ClaimLeaseSeconds` (120), `RetentionDays` (30), `WhatsAppTemplates` (per-type template overrides, default empty) |
| `MfaReset:*` | Delayed self-service MFA reset (Phase 8): `DelayHours` (24, clamped 24-72), `MaxRequestsPerDay` (3), `ClaimLeaseSeconds` (120), `RetentionDays` (90) |
| `Sms:Provider` / `WhatsApp:Provider` | `"Logging"` (default) or `"Twilio"` — credentials in the shared `twilio` `AppIntegration` row |
| `Push:Provider` | `"Logging"` (default) or `"Firebase"` — credentials in the `firebase-push` `AppIntegration` row |
| `GoogleSignIn:ClientId` | Public Google OAuth Web client id (audience of accepted ID tokens). Empty (default) = Google sign-in off. Not a secret; env `GoogleSignIn__ClientId` |
| `Media:*` | Direct image upload: `AllowedImageTypes`, `MaxImageBytes` (5 MB), `MaxImageWidth` / `MaxImageHeight` (4096), `UploadUrlMinutes` (15) |
| `FileStorage:Provider` | `"Local"` (default) or `"Cloudflare"` — R2 credentials live in the `cloudflare-storage` `AppIntegration` row, never in config |
| `FileStorage:Local:BasePath` | Directory for local avatar storage |
| `Seed:AdminEmail` / `Seed:AdminPassword` | First platform admin, seeded at startup only while none exists. Required outside Development (seeding is skipped otherwise); Development falls back to `admin@example.com` / `Admin@1234` |
| `App:FrontendBaseUrl` | Base URL for links sent in emails (workspace invite links today) — default `http://localhost:5173` |
| `ForwardedHeaders:Enabled` | `true` behind a reverse proxy (staging: Caddy) so the per-IP rate limits see the real client IP. Only when the API is reachable solely through the proxy — default `false` |
| `ImageProcessing:MaxFileSizeBytes` | Upload size limit (default 5 MB) |
| `ImageProcessing:MaxSourcePixels` | Max encoded W×H pixels (default 40 000 000) — decompression-bomb guard, checked before pixel decoding |
| `ImageProcessing:MaxWidthPx` / `MaxHeightPx` | Max dimensions after resize |

Override any key with environment variables using `__` as the separator:
`ConnectionStrings__CoreDb`, `Jwt__Key`, `FileStorage__Provider`, etc.

---

## File Storage

`IFileStorageService` is resolved based on `FileStorage:Provider`:
- `"Local"` → `LocalFileStorageService` (disk, dev/single-server). Uploads are written under `FileStorage:Local:BasePath` and served back at `FileStorage:Local:BaseUrl` by `Core.Api/Spa/LocalUploadsHosting.cs` (`UseLocalUploads`, only while the provider is `Local`): a `PhysicalFileProvider` over exactly `BasePath`, `.webp` only (content-type provider with that single mapping), flat generated names only (`^[A-Za-z0-9_\-]+\.webp$`; sub-folders, other extensions, traversal and directory listings are 404), `nosniff`, `Cache-Control: public, max-age=86400`. This is separate from the client static files, which still hide `wwwroot/uploads`; `/uploads` stays a server path (strict `default-src 'none'` CSP, never `index.html`).
- `"Cloudflare"` → `CloudflareFileStorageService` (Cloudflare R2 via its S3-compatible API, production). Account id, bucket, access key id and public base URL come from the `cloudflare-storage` `AppIntegration` row's `SettingsJson`; the secret access key from its `SecretEncrypted` (Data Protection). Real rollout: Plan.md Phase 4.

Both providers delete only what they created: `StorageUrlOwnership.TryGetOwnedFileName` requires the URL to start with the provider's own base (`Local:BaseUrl` / R2 `publicBaseUrl`, case-insensitive, trailing slash ignored) followed by exactly one `[A-Za-z0-9_-]+.webp` name; Local also checks the resolved path stays inside `BasePath`. Anything else is logged as a warning (no URL contents) and treated as "already gone", never an exception. `CloudflareFileStorageService` disposes its per-call S3 client.

Images are validated (MIME type, file size, source pixel count) and re-encoded to WebP by `ImageProcessor` (SkiaSharp, MIT) before storage.

---

## Activity Logging

For business events in command handlers:
```csharp
await _activityLog.LogAsync(
    action: "User.Created",
    entityType: "User",
    entityId: user.Id,
    performedBy: callerId,
    metadata: new { email = user.Email }
);
```

`AuditableEntityInterceptor` auto-populates `CreatedAt/By`, `UpdatedAt/By` on every `SaveChanges`. You don't need `LogAsync` for those — only for explicit domain events.

---

## Testing

Integration tests use Testcontainers to spin up real PostgreSQL. Docker must be running.

```csharp
// Test as a specific user
public class MyTests(PgContainerFixture fixture) : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task Should_do_something()
    {
        As(userId: Guid.NewGuid(), email: "test@example.com");
        var result = await Mediator.Send(new MyCommand(...));
        Assert.True(result.IsSuccess);
    }
}
```

---

## Known Patterns to Preserve

1. **Never throw** across layer boundaries — use `Result.Failure`
2. **Never read claims** directly in handlers — use `ICallerContextService`
3. **Never touch** `CreatedAt/By/UpdatedAt/By` manually — the interceptor owns them
4. **Never register** services in `Program.cs` — use `AddApplication()` / `AddInfrastructure()`
5. **Always** run EF migrations with both `--project` and `--startup-project`
6. **Always** add new permissions to `PermissionCatalog` — never hardcode strings
7. **Always** use stable GUIDs for seed data — random GUIDs break re-runs
8. **Never store a timezone** — only `DateTimeOffset.UtcNow`, everywhere; the frontend converts to local time
9. **Never bypass** `DateTimeOffsetFormatConverter` — every timestamp in a response is `ddMMyyyy HH:mm:ss` UTC, for free, via `AddJsonOptions`
10. **Feature code asks `IOrganisationPolicy`, never `AppSettings` or options;** a feature whose service is not active is refused with `Feature.Disabled` by `[RequiresCapability]` (enforced by `ArchitectureTests`)

---

## Delivery Roadmap

One feature per phase, each shipped as its own tagged release of the starter. The starter is
**not deployed** — deployment is per tenant project. Finished phases (old 1–8.8 + 19) live in
`Plan.md`'s "Already built" section.

| Phase | Goal | Status (— = not started) |
|---|---|---|
| 1 | File storage fixes — serve local uploads, delete only our own files, dispose the S3 client | Done |
| 2 | Email verification flow | Done (6-digit codes, S9) |
| 3 | Forgot / reset password | Done (S10) |
| 4 | Cloudflare R2 storage rollout | — |
| 5 | Username as alternate login identifier | Done |
| 6 | Phone number & SMS | Done in code (confirmation, MFA number lock, hardened sender, sign-in by confirmed phone); the `twilio` test-send and a real Twilio round trip not done |
| 7 | Push notifications | Done in code (device registry, test-send, pruning of rejected tokens, MFA push over registered devices); no real Firebase send run, browser-side token registration not built |
| 8 | Two-factor authentication rollout | Done in code (engine, recovery codes, platform-admin override, delayed self-service email reset); real SMS/WhatsApp/Push/email sends not run (no credentials) |
| 9 | Social login — Google (GitHub/Facebook as their own later phases if wanted) | Done (ID-token flow; off until `GoogleSignIn:ClientId` is set) |
| 10 | WhatsApp notification channel | Done in code (templates, outbox with retry/dead-letter, hardened Twilio sender); real sandbox sends not run (no credentials) |
| 11 | Workspace branding / settings | Done |
| 12 | Invite management — list / resend / revoke pending invites | Done |
| 13 | Per-workspace API keys | Done (read-only scopes, opt-in `X-Api-Key` scheme) |
| 14 | Outbound webhooks | Done (signed, retried, SSRF-guarded deliveries on the jobs engine) |
| 15 | Platform-admin impersonation | Replaced by S6 support sessions |
| 16 | PlatformSupport — audited cross-workspace access | Replaced by S6 support users |
| 17 | Standalone workspace suspend / reactivate | Done |
| 18 | Session-rotation anomaly signal (optional) | Done (user-facing flag + activity log + alert; no admin view) |
| 19 | Security checkup & hardening audit | Partly (focused pass and fixes done, report `docs/security-checkup.md`; OWASP scanner pass, load test and some lows open; not signed off) |

Full detail and the current status table are in `Plan.md`. Finance-specific features (expenses, income, personal subscriptions,
CSV export) are **not** part of this starter — they belong to the projects built on
top of this starter.

> **Note (2026-08-09):** the Customer CRM feature originally delivered in Phase 8.8 (entity, `CustomersController`,
> `customers.*` permissions, seed data) was removed — a generic auth/tenancy starter has no need for a
> bundled CRM module. See `Plan.md` for the removal record.
>
> **Note (2026-08-16):** self-service account deletion (request/cancel + the `PendingDeletion` grace-period
> table and `AccountDeletionSweeperService` background anonymizer), originally delivered in Phase 8.7, was
> removed — not needed for now in this starter. Self-service **deactivation** (`POST /account/deactivate`)
> is untouched. See `Plan.md` for the removal record.

## Branches and sync (owner rules, 2026-11-16)

- Branch from `development`. Only `main`, `stage` and `development` are long-lived. Never create a branch unless it is needed; merge it into `development` and delete it (local and remote) as soon as it is merged.
- Never switch or check out a branch with uncommitted changes. Commit first, then switch.
- Commit and push every change before ending a session. Several devices work on the same branches, so unpushed work is invisible to the others.
- Before deleting a branch, confirm its tip is an ancestor of `development`, and re-fetch first to catch new pushes.
- Commit explicit paths only (rule 37). Never commit secrets, `.env`, `bin/`, `obj/` or `node_modules/`.
- Do not run the full test suite while implementing; run it once, right before merging to `stage`. Build (or type-check) is allowed at any time.
