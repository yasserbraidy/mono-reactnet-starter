# Frontend integration guide

For anyone building a client against this API (the reference client is `react-admin-starter`).
Everything here is what the code does today; when in doubt, the OpenAPI spec wins
(`/openapi/v1.json`, Swagger UI at `/swagger` — served in Development and Staging).

## Base URL

- Local: `https://localhost:7025/api/v1` (the React starter proxies `/api` there in `npm run dev`).
- Staging: `https://<STAGING_API_DOMAIN>/api/v1` (see `deploy/staging/README.md`).

All routes below are relative to `/api/v1`.

## Response envelope

Every endpoint answers with the same JSON envelope (camelCase):

```json
{ "status": true,  "message": "…", "payload": { … }, "errors": null, "code": null }
{ "status": false, "message": "Human-readable reason", "errors": { "WorkspaceId": ["…"] }, "code": "Validation.Failed" }
```

- `payload` is present on success responses that return data.
- `code` is the stable machine-readable failure id — **branch on `code`, never on `message`**.
  Several codes share one HTTP status.
- `errors` holds field errors for validation failures (keys are the C# property names).

Status codes: 422 validation · 404 not found · 409 conflict · 401 unauthenticated · 403 forbidden ·
429 rate-limited · 500 unexpected.

## Wire conventions

- **Dates**: every timestamp is UTC, formatted `ddMMyyyy HH:mm:ss` (e.g. `02112026 14:05:09`), in
  and out. Convert to the viewer's timezone for display. Date-only fields (birthday) are
  `ddMMyyyy`.
- **Enums are numbers**, not strings (e.g. notification `type` 0–4, `targetScope` 0 All /
  1 ByWorkspace / 2 ByUser).
- **Paging** (e.g. `GET /users?page=1&pageSize=50`, `GET /activity`): the payload is
  `{ items, page, pageSize, totalCount, totalPages }`.

## Authentication

1. `POST /auth/login` `{ identifier, password }` (`identifier` is an email or a username; the legacy `email` property is still accepted) →
   - normal: `payload.accessToken` (JWT, 15 minutes) **and** a refresh cookie;
   - MFA enabled: `payload` = `{ mfaChallengeToken, availableChannels, preferredChannel }` — then
     `POST /auth/mfa/send-code` (non-TOTP channels) and `POST /auth/mfa/verify`, which returns the
     access token + cookie like a normal login.
2. Send the access token on every call: `Authorization: Bearer <accessToken>`.
3. **Refresh cookie**: `refresh_token`, `HttpOnly; Secure; SameSite=Strict; Path=/api/v1/auth`,
   30 days. JavaScript can't read it. Requests to `/auth/*` must be sent with credentials
   (`fetch(..., { credentials: 'include' })`). `SameSite=Strict` means the browser only sends it
   when the page is on the **same site** as the API — serve the frontend from the same registrable
   domain (`staging.example.com` + `staging-api.example.com`), or through a dev proxy.
4. `POST /auth/refresh` (cookie) → a new access token **and a new cookie** (rotate-on-use).
5. `POST /auth/logout` revokes the session and clears the cookie.

### Native clients (`X-Client: native`)

A mobile or desktop app has no cookie jar to rely on. Send the header `X-Client: native` and no `Origin`:

- `POST /auth/login`, `/auth/mfa/verify`, `/auth/external/google`, `/auth/refresh`, `/auth/switch-workspace`
  and `/platform/sessions/revoke-all` answer with `refreshToken` in the body next to `accessToken`, and set
  no cookie.
- `POST /auth/refresh`, `/auth/switch-workspace` and `/auth/logout` take `{ "refreshToken": "..." }` in the
  body. A cookie is ignored.

A request that carries `Origin` is always treated as a browser, whatever the header says, so page script can
never get the refresh token. Rotation, reuse detection, lockout and MFA are the same in both modes, so the
rule below applies here too. Keep the token in the platform's secure storage (Keychain, Keystore).

### Required: one shared in-flight refresh

Refresh is rotate-on-use, and **reusing an already-used refresh token is treated as theft: every
session of that user, on every device, is revoked**. If several requests get 401 at once and each
calls `/auth/refresh`, the second call reuses the token the first one just rotated — and logs the
user out everywhere.

The 401 interceptor must therefore keep **one shared promise** for the refresh in progress; every
concurrent 401 awaits that same promise, then retries with the new token. The React starter does
this in `src/infrastructure/http/client/ApiClient/index.ts` (`refreshPromise`). (A short
server-side grace window is planned in Plan.md Phase 21; until then this is the client's job.)

## Workspaces (the tenant model)

- A user can belong to several workspaces, with a different role in each. The access token is
  scoped to one **session workspace**: claim `workspace_id`. Other claims: `sub` (user id),
  `email`, `sid` (session id), `role_level` (role level in that workspace; 1 = Admin),
  `permission` (one per permission), and `platform_admin: "true"` only for platform admins.
- `GET /auth/my-workspaces` lists your workspaces and your role in each (for a switcher).
- `POST /auth/switch-workspace` `{ workspaceId }` (cookie, like refresh) returns a new access token
  scoped to that workspace. The choice is per session/device and survives refresh.
- If your membership in the session workspace is removed or deactivated, the next request returns
  **401 `Auth.WorkspaceAccessRevoked`**. Refresh once: the session lands in another workspace you
  still belong to (the new token's `workspace_id` differs). If you have none left, refresh fails
  with `Auth.NoUsableWorkspace` → sign the user out.
- Workspace management: `/workspaces` (list, create, rename, delete, leave, members, roles you can
  assign, invites). Invite acceptance is public: `GET /invites/{token}`, `POST /invites/{token}/accept`.

## Real-time notifications

SignalR hub at `/api/v1/hubs/notifications` (base URL + `/hubs/notifications`). Browsers can't set headers on WebSockets, so pass the access
token as the `access_token` query parameter (the SignalR client's `accessTokenFactory` does this).

## What is available right now

`GET /api/v1/me/policy` (authenticated, any user) returns `payload` =
`{ capabilities: { emailVerification, mfaTotp, mfaEmail, mfaSms, mfaWhatsApp, mfaPush,
notificationEmail, notificationSms, notificationWhatsApp, notificationPush, securityAlertEmails,
invites, sendTestEmail }, mfaChannels: ["Totp", ...] }` (all booleans, camelCase). A delivery
service is active only when a real provider is configured and valid; with the default config only
`mfaTotp` is `true` and `mfaChannels` is `["Totp"]`. Use it to hide features and MFA channels. It is
a hint — the API gate is the truth and answers 403 `Feature.Disabled` for a disabled feature.
Register, login, TOTP and in-app notifications never depend on it (login skips an MFA channel whose
service is inactive instead of locking the user out).

## Errors worth handling explicitly

| `code` | Status | Meaning |
|---|---|---|
| `Auth.WorkspaceAccessRevoked` | 401 | Session workspace membership gone — refresh once |
| `Auth.NoUsableWorkspace` | 401 (refresh) / 403 (login) | No active workspace left — sign out |
| `Auth.WorkspaceDeactivated` | 403 | Login while every workspace is suspended |
| `Auth.NoMembership` | 403 | Switching to a workspace you're not in |
| `Users.PlatformAdminOnly` | 403 | Identity writes / creating users need a platform admin |
| `Users.OutOfScope`, `Activity.OutOfScope`, `Notifications.OutOfScope` | 403 | Outside your visibility |
| `Workspace.SoleAdmin` | 409 | Would leave a workspace without an Admin |
| `Feature.Disabled` | 403 | The feature needs a delivery service (email/SMS/WhatsApp/push) that isn't active — hide the feature; `GET /me/policy` says what is on |
| `Validation.Failed` | 422 | See `errors` |
