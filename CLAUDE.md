# CLAUDE.md

Project rules for Claude Code in **mono-reactnet-starter**: one repository, one app. The .NET API
and the React client are built and run together.

## Layout

```
Core.Api/ Core.Application/ Core.Domain/ Core.Infrastructure/ Core.Test/   .NET backend (Clean Architecture)
Core.Client/                                                                React client (the UI layer)
docs/backend/                                                               backend starter README and CLAUDE.md
```

- Runtime target: React at `/`, the API at `/api/v1`. One server in production, one `dotnet run` in development.
- Hosting code (static files, SPA fallback, dev proxy) goes in `Core.Api` only (`Core.Api/Spa/`). `Core.Domain`,
  `Core.Application` and `Core.Infrastructure` never know the client exists.
- The client talks to the API over HTTP only (`Core.Client/src/infrastructure/api/`).

## Guides (read before changing code in that area)

- Backend: @docs/backend/CLAUDE.md (full guide: `docs/backend/README.md`)
- Client: @Core.Client/CLAUDE.md
- Where the code came from and how to take starter updates: `STARTERS.md`

Where a starter guide still says `backend/`, `frontend/` or "one repository with `git subtree`", the
paths in this file win: the backend is at the repository root and the client is `Core.Client/`.
Ports differ from the guides too: API https 7125 and http 5121 (guides: 7025, 5120), Vite 5273 (guide: 5173).

## Rules

- Do not rename `Core.*` projects or namespaces. Keep changes to starter code small, so porting
  starter updates stays easy. Project settings (names, ports, JWT, workflows, Docker) go in their own commits.
- No domain features yet. This is still a starter.
- Verify facts in the code. If a stated fact is wrong, stop and say so instead of working around it.
- Work in stages: show the plan, wait for approval, implement, verify, report, commit a checkpoint.
- Ask before every `git push`. Never deploy. Never push to the two source starter repositories
  (`dotnet-backend-starter`, `react-admin-starter`).
- Commits: Conventional Commits, explicit paths (never `git add -A` or `git add .`), no `--no-verify`.
  No AI attribution lines (no `Co-Authored-By`, no "Generated with").
- No secrets in the repository: no real keys, passwords or tokens, in code, config or history.
- Every new .NET test has `/// <summary>` XML docs.
- `dotnet test` and `dotnet ef` must never need or start npm.
- `.dockerignore`: never exclude `Core.Client/docs/` or `Core.Client/.claude/` (Tailwind scans them; the CSS changes). Re-check the CSS hash after any change (see README, Docker).

## Branches and pull requests

- Every task gets its own short-lived branch from `development` and one concern, with a draft PR into `development`.
  Delete the branch after the merge. Merge with a merge commit, never squash or rebase.
- Promotion only: `development` -> `stage` -> `main`, hotfixes included. No direct pushes to these three.
  `promotion-guard.yml` fails a PR with the wrong head branch; blocking the merge needs a branch rule.
- PR size in changed lines: over 400 warns (say why it cannot be split), over 1000 fails unless the PR has the
  `size-exception` label. Generated migration files and lock files are not counted.
- Fill in every section of the PR template. UI or behaviour changes need visual proof.
- Where a starter guide says to merge into `development` locally or push before ending a session, these rules and
  "Ask before every `git push`" win.

## What CI runs

- PR into `development`: backend build and client lint, each only when that part changed. No tests.
- PR into `stage` and push to `stage`: full CI (`ci.yml`: backend tests, client build, quick start, Docker build).
- Push to `stage` also publishes `ghcr.io/<repository>` and `-migrator`, tagged `tree-<git tree hash>`, after the other jobs pass.
- Push to `main`: `main.yml` retags those images `main`; if they are missing it runs the full CI and publishes them.
- Nothing runs on push to `development`.
- Security: CodeQL on PRs into `stage` and weekly; Trivy on both images in `ci-docker.yml` and on the repository
  files in `security.yml`; Dependabot monthly. Accepted findings go in `.trivyignore` with a reason and an expiry date.
  Third-party actions are pinned to a commit SHA with the version in a comment.

## Serving the client (published app)

`dotnet publish Core.Api` builds `Core.Client` and puts it in `wwwroot`. `Core.Api/Spa/SpaHosting.cs` then serves it:
static files with `wwwroot/uploads` hidden (the client static files never expose uploads; the storage provider's own `.webp`-only mapping does), and an `index.html` fallback
for client routes only (GET/HEAD; never under `/api`, `/health`, `/openapi`, `/swagger`, `/uploads`, `/assets`, and
never for a path that looks like a file). Hashed `/assets/*` are immutable for a year, `index.html` is `no-cache`.
`SecurityHeadersMiddleware` keeps `default-src 'none'` for server paths and gives client responses the headers of
`Core.Client/nginx/security-headers.inc`; change one, change the other (`ClientHostingTests` compares them).
The local file storage provider serves its uploads through its own mapping (`Core.Api/Spa/LocalUploadsHosting.cs`): only `FileStorage:Local:BasePath`, at `FileStorage:Local:BaseUrl`, `.webp` files with flat generated names, no listing, only while the provider is `Local`. That mapping is separate from the client static files, so `wwwroot/uploads` stays hidden from them. Both storage providers delete only URLs under their own base.

## Commands

```bash
# .NET 11 SDK and dotnet-ef 11 are expected on PATH (Linux: export DOTNET_ROOT=$HOME/.dotnet).
dotnet build BackendStarter.slnx
dotnet test BackendStarter.slnx          # needs Docker (Testcontainers)
cd Core.Client && npm ci && npm run lint && npm run build

# Development: API + Vite with hot reload in one command (needs the database up; see run-starter.sh)
dotnet run --project Core.Api --launch-profile https
```

## Starter updates

The starters are the source of truth and nothing links this repository to them in git. To take an
update, ask Claude to compare the starter's `stage` branch with the commit recorded in `STARTERS.md`,
port the relevant changes by hand, build and test, then update the recorded commit. To send a fix back,
make one isolated `fix(starter):` commit without project code, and open a pull request in the starter;
never push to its `stage`, `main` or `development` directly.
