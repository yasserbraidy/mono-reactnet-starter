---
name: build-ops
description: Use when asked to verify a production build, check environment/config wiring, or make sure mock mode hasn't been silently re-enabled in the React client in Core.Client/ (run from that folder; it never builds or tests the .NET backend). Read-only: reports, does not fix or deploy. Triggers on "check the build", "verify production build", "is the build clean", "type-check the app", "check env vars", "did we accidentally turn mock mode back on", "build health check". This frontend has no database of its own; its operational risks are a bundle that builds but doesn't type-check, a misconfigured API base URL, and the mock data layer coming back. Deployment is out of scope: the client is published by `dotnet publish Core.Api` and shipped by the root Dockerfile, and nothing here deploys.
---

# build-ops

Scope: `Core.Client/` of this repository. Run every command below from `Core.Client/`. For the backend use `dotnet build BackendStarter.slnx` (root CLAUDE.md); `dotnet build`, `dotnet test` and `dotnet ef` never need or start npm.

This frontend has no server-side state to back up or restore. Its real operational risks are:

1. **A build that succeeds but doesn't type-check.** `npm run build` is `vite build`, which
   transpiles per file with esbuild and does **not** run the TypeScript checker. A type error can
   ship in a "successful" build. There is no test suite, so `tsc` is the main regression net.
2. **A wrong or missing `VITE_API_BASE_URL`**, pointing the built app at the wrong backend.
3. **The mock data layer coming back.** `CLAUDE.md`: the app runs against the real backend only;
   `enableMock` is `false`, `MockApiClient` is removed, `src/domain/mock/` is dead code.

It does **not** cover deployment or hosting. The published app is built by `dotnet publish Core.Api`
(its `PublishClient` target runs `npm ci` and `npm run build`, publish only) and served by
`Core.Api/Spa/`; the root Dockerfile builds the client in a Node stage. Don't invent deployment steps.

## Build health check (safe, read-only, no confirmation needed)

Run all of these, in order:

```bash
npx tsc --noEmit -p tsconfig.json
npm run build
npm run prettier                  # format check (CI runs it); `npm run prettier:fix` only if the user asks
npx eslint <changed files>        # or: npm run lint, for the whole repo
```

CI has two client levels (Node 20 in both). A pull request into `development` runs
`.github/workflows/check-development-client.yml` (only when `Core.Client/**` changed): `npm ci` and
`npm run lint`. A pull request into `stage` or a push to `stage` runs `ci.yml`, which calls
`.github/workflows/ci-client.yml`: `npm ci`, `npm run prettier`, `npm run lint` and `npm run build`.
Neither runs `tsc --noEmit`, so the local type check above is still required.

Report each as PASS/FAIL. Surface a `tsc` failure prominently — `npm run build` can pass while
`tsc` fails.

**Lint baseline:** `npm run lint` exits 0 on `stage` — the old `_source/` template snapshot that
ESLint couldn't parse has been deleted (and stays in the ignore list), the real source errors are
fixed, and remaining findings are `react/jsx-sort-props` warnings plus pre-existing prettier
drift. For a branch, lint only the files it changed (`git diff --name-only origin/development...HEAD --
'*.ts' '*.tsx'`) and compare against the same files on the branch it will merge into (`origin/development`, or `origin/stage`): report **new**
errors/warnings, not the baseline.

If `npm run build` fails with `'vite' is not recognized` or similar, `node_modules` is incomplete:
the fix is `npm ci`. If `npm ci` fails with `EPERM`/`EBUSY` on Windows, a running dev server
(`npm run dev`) is holding files open — ask the user to stop it first. Never kill processes
yourself.

After a successful build, sanity-check the output:

```bash
ls -la build/                       # output dir from vite.config.ts; must exist, contain index.html and be non-empty
```

## Environment / config audit (read-only)

1. **API base URL** — `import.meta.env.VITE_API_BASE_URL` is read in
   `src/infrastructure/http/client/ApiProvider/index.ts` and `src/hooks/useNotificationHub.ts`
   (both fall back to `/api`). In dev, `/api` (and `/uploads`) are proxied by Vite (port 5273) to
   `https://localhost:7125` (see `vite.config.ts`; the older 7025/5173 in some client docs are not
   this repository's ports). Check which `.env*` files exist (`.env.development`, `.env.example`)
   and that a production build doesn't bake in a `localhost` URL — flag that if found. In the
   published app the client and the API share one origin, so `/api/v1` (relative) is the expected value.
2. **Firebase config** — `src/configs/firebase.config.ts` reads `VITE_FIREBASE_*`. Missing values
   only matter if social/OAuth sign-in is in use; report them as advisory.
3. **Token persistence** — `appConfig.accessTokenPersistStrategy` in `src/configs/app.config.ts`
   is `'cookies'` today. Flag a change to `'localStorage'` as worth a second look (XSS exposure),
   advisory only.
4. **API prefix** — `appConfig.apiPrefix` is `/api`; it must match the Vite proxy key.
5. **Security headers** — `nginx/security-headers.inc` is mirrored by the backend's
   `SecurityHeadersMiddleware` (a backend test, `ClientHostingTests`, compares them). If a change touches
   one, report that the other must change too.
6. **Docker context** — `.dockerignore` (repo root) must not exclude `Core.Client/docs/` or
   `Core.Client/.claude/`: Tailwind scans them, so excluding them changes the CSS. Report a violation.

Report findings. Never edit `.env*` files or `app.config.ts` unless the user asks for that
specific change.

## Mock-mode regression guard (read-only, build-blocking)

```bash
grep -n "enableMock" src/configs/app.config.ts      # expected: enableMock: false
grep -rn "MockApiClient" src/                        # expected: no output
grep -rn "domain/mock" src/                          # expected: no output (nothing imports it)
```

Any `enableMock: true`, any `MockApiClient`, or any import from `src/domain/mock/` is a regression:
report it as build-blocking. Mock mode in production would silently serve fake data app-wide.

## Hard constraints

- **Never** edit `.env*` files or `app.config.ts` without an explicit request for that change.
- **Never** invent deployment/hosting steps, and never deploy.
- **Never** modify `src/kit/` or `src/core/` to make a check pass.
- **Never** commit or push from this skill (commits go through git-chunk-commits with explicit paths; pushing needs the owner's approval).
- **Never** stop or kill a running dev server or other process — ask the user.
- Prefer reporting over fixing: if `tsc` fails, report the exact errors; fix only on request.
