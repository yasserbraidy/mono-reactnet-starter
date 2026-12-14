---
name: tag-release-logs
description: >
  The release chain for this repo, in three sequential phases — Phase A: compute and push the next
  SemVer tag from Conventional Commits (git-semantic-tag); Phase B: turn that tag into a GitHub
  Release with categorized notes (github-release-publisher) — no workflow here deploys on a
  release (deploy-staging.yml is manual and disabled), so a release deploys nothing; Phase C: seed
  the same release into this app's own in-database changelog (ChangelogRelease/ChangelogEntry,
  served at /api/v1/changelog; the client's Changelog page is still demo data) so users see it
  in-product too
  (changelog-publish). Use when asked to cut a release tag, bump the version, publish/cut a GitHub
  Release, write release notes, or publish/seed the changelog for a version. Triggers on "what's
  the next version", "tag a release", "bump to the next version", "create a semver tag", "ship
  vX.Y.Z", "publish a release", "create the GitHub release", "write release notes", "publish the
  changelog", "add this release to the changelog", "seed the changelog for vX.Y.Z". A request to
  "ship" or "release" a version runs all three phases in order; a request naming one phase
  specifically ("just tag it", "write the release notes", "seed the changelog") runs only that
  phase, provided its own prerequisite already holds (Phase B needs a pushed tag; Phase C needs a
  tag, and is commonly run standalone right after Phase B).
---

# tag-release-logs

This repo ships a release in three steps, each with its own confirmation gate because each one is
public-facing or a real write. Pushing a tag is visible to every clone the moment it reaches
origin; a GitHub Release is a public artifact; seeding the changelog is a persistent write to a
database users read. **Never chain two phases' confirmations into one "yes"** — each phase gets
its own explicit sign-off, even when running all three back to back for one "ship it" request.

**Version source of truth:** git tags (`vX.Y.Z`) and Conventional Commit history. Only `v*` tags
count as releases — `backup/*` tags (e.g. `backup/stage-pre-overwrite`) are safety snapshots and
the scripts ignore them.

**One repository, one version.** The backend (root) and the React client (`Core.Client/`) are
released together under one `vX.Y.Z` tag; there is no separate client tag. (The Core.Client
tag-release-logs skill is the same chain, scoped to client-visible changes.)

**Releases come from `main`.** Only `main`, `stage` and `development` are long-lived: work flows
`development` -> `stage` -> `main`. Tag the commit on `main` that is being released. If HEAD is on
`stage`, `development` or a work branch, stop and ask the user whether they really want to tag a
non-`main` commit. Pushing a tag is a push: ask for explicit approval first (root CLAUDE.md: ask
before every `git push`), and never deploy.

Figure out from the request which phase(s) to run:

| Request | Phase(s) |
|---|---|
| "ship vX.Y.Z", "cut a full release", "release this" | A → B → C, in order |
| "what's the next version", "bump the version", "tag a release" | A only |
| "publish the release", "write release notes", "ship this tag" (tag already exists) | B only |
| "publish the changelog", "seed the changelog for vX.Y.Z" | C only |

---

## Phase A — Tag the version (git-semantic-tag)

Computes the next `vX.Y.Z` tag from Conventional Commits since the last tag, previews it, and —
only after explicit confirmation — creates an annotated tag and pushes it to origin.

**Never guess a version by eye.** Always run the scripts; they parse real commit history.

### A1 — Compute the next version

```bash
bash .claude/skills/tag-release-logs/scripts/next-version.sh
```

Reads stdout: `LAST_TAG=`, `NEXT_VERSION=`, `BUMP=` (major/minor/patch). Reads stderr for the
human-readable commit breakdown. Read-only.

Handle the exit code:
- **0** — a version was computed. Continue to A2.
- **2** — no `feat`/`fix`/`perf`/breaking commits since the last tag. Tell the user there is
  nothing release-worthy yet and stop — do not force a tag onto a docs-only diff.
- **3** — no `vX.Y.Z` tags exist yet (true for this repo until its first release). Ask the user
  what the first version should be. `v0.1.0` fits while the app is pre-production; `v1.0.0` fits the first real production launch. This is the user's call, never a
  silent default. **Do not pick `1.3.5`–`1.3.10`**: those versions are taken by the demo releases
  seeded in `CoreDbContext.SeedChangelog`, and `ChangelogRelease.Version` is unique, so Phase C
  would fail with a conflict.
- **1** — environment/usage error. Surface the exact message and stop.

### A2 — Show the plan, ask for confirmation

```
Last tag:      v0.3.0
Next version:  v0.4.0  (minor bump)
Since v0.3.0:  2 feat, 1 fix/perf, 0 breaking, 5 other commit(s)

  feat(workspace): A3 scope roles, activity, tickets and users through memberships
  feat(workspace): A4 membership-based notification recipients and user creation
  fix(workspace): protect platform admins from workspace admins
```

(List the actual `feat`/`fix`/`perf`/breaking subjects — `git log <last-tag>..HEAD --pretty=%s`
filtered to those types.)

Then ask: **"Reply yes to tag and push `vX.Y.Z`, no to cancel, or give a different version to
override."** Do not run A3 until the user explicitly confirms.

### A3 — Create and push (only after confirmation)

```bash
bash .claude/skills/tag-release-logs/scripts/create-tag.sh vX.Y.Z --yes
```

Without `--yes` the script only prints what it would do. `--yes` is the only thing that makes it
real; never pass it before A2's confirmation.

On success, report the created tag. If the request was "ship it", continue to Phase B; otherwise
remind the user that Phase B (GitHub Release) and Phase C (in-app changelog) are separate steps.

### Hard constraints (Phase A)

- **Never** pass `--yes` before the user has confirmed the specific version in A2.
- **Never** overwrite or delete an existing tag (local or remote) — `create-tag.sh` refuses to
  clobber one; if a tag is wrong, tell the user and let them decide.
- **Never** force-push a tag.
- The tag annotation (`-m`) is the bare version string or a short summary the user supplies — no
  tool or assistant attribution of any kind.
- If `next-version.sh` and a manual read of the log disagree, trust the script — it catches
  `BREAKING CHANGE:` footers buried in long commit bodies.

---

## Phase B — Publish the GitHub Release (github-release-publisher)

Turns an already-pushed `vX.Y.Z` tag into a GitHub Release with categorized notes, using `gh`.

**Publishing a release does not deploy anything here.** `.github/workflows/` holds `ci.yml` (pull request
into and push to `stage`, calling the reusable `ci-backend.yml`, `ci-client.yml`, `ci-docker.yml` and
`ci-quickstart.yml`), `check-development-backend.yml` and `check-development-client.yml` (pull request
into `development`), `main.yml` (push to `main`, retags the published images), `security.yml` and `deploy-staging.yml`; the
last one is `workflow_dispatch` only and inert unless the owner enables it, and none triggers on
`release: published`. Re-check `.github/workflows/` before assuming this still holds: if a workflow
is ever triggered by `release: types: [published]`, B4 *is* a deploy trigger, must never be run
with `--draft` (a draft never fires it) and needs the owner's explicit say-so. This repo never
deploys on its own.

### B0 — Preconditions

```bash
gh auth status                                   # must show an authenticated account
git describe --tags --exact-match HEAD           # confirms HEAD is the tag being released
```

If `HEAD` isn't exactly the target tag, stop and say which commit/tag mismatch you found.

### B1 — Find the previous release tag

```bash
git tag -l 'v[0-9]*' --sort=-v:refname | sed -n '2p'   # the release tag before the current one
```

Empty output means this is the first release — pass `--root` as the "from" ref in B2.

### B2 — Generate the release notes

```bash
bash .claude/skills/tag-release-logs/scripts/generate-release-notes.sh <previous-tag-or---root> <current-tag> <current-tag> > "$TMPDIR/release-notes.md"
```

Read-only. Categorizes into 🚀 Features / 🐛 Bug Fixes / ⚡ Performance & Maintenance, with ⚠️
Breaking Changes prepended when applicable. It drops any commit whose subject carries tool
attribution wording, as a defense in depth.

### B3 — Show the notes, ask for confirmation

Print the generated Markdown in full and ask: **"Reply yes to publish this as the GitHub Release
for `<tag>`, no to cancel, or describe any edits."** Apply requested edits and re-confirm.

### B4 — Publish (only after confirmation)

```bash
gh release create "<tag>" \
  --title "Release <tag>" \
  --notes-file "$TMPDIR/release-notes.md"
```

Add `--prerelease` only if the tag has a prerelease suffix (`-rc.1`, `-beta.1`) and the user
confirmed it.

### B5 — Confirm it landed

```bash
gh release view "<tag>"
```

Report the release URL. If the request was "ship it", continue to Phase C; otherwise remind the
user that the GitHub Release and the app's Changelog page are separate systems that don't sync.

### Hard constraints (Phase B)

- **Never** run B4 before the user has seen and confirmed the actual notes text.
- The release title is `Release <tag>` and the body is exactly what the script produced plus any
  human-requested edits — no signature, badge, or tool/assistant attribution anywhere.
- Never delete or overwrite an existing release unless the user names that specific release.

---

## Phase C — Seed the in-app changelog (changelog-publish)

`ChangelogRelease`/`ChangelogEntry` (`Core.Domain/Changelog/`) are the app's user-facing "what
shipped and when", served at `GET /api/v1/changelog`. The client page `Core.Client/src/features/changelog/`
still renders a hardcoded demo array (flagged "Demo data" in `features.config.ts`), so seeding the table
does not change what that page shows until the client is wired to the endpoint.
They are distinct from `ActivityLog` (per-action audit trail) and `UserActivityGroup` (demo
per-user feed). The table currently holds demo releases `1.3.5`–`1.3.10` seeded in
`CoreDbContext.SeedChangelog`; real releases are added through this phase.

Backend and client live in this one repository and share one version and one changelog table. A
project built on the starter may still receive changes from the source starters (see
`STARTERS.md`); read C0 before creating a release row so one change does not appear twice.

### C0 — New release, or an addition to an existing one?

```bash
curl -s "$CHANGELOG_BASE_URL/api/v1/changelog?page=1&pageSize=5" -H "Authorization: Bearer $CHANGELOG_API_TOKEN"
```

If a release row already exists for this version or the same coordinated change (for example a
backend half and a client half shipped in separate tags the same week), **add entries to that
release** via C4's `POST .../entries` instead of creating a new one, so the changelog reads as one
product's history. Otherwise create a new release.

### C1 — Gather the categorized commit list

Reuse Phase B's categorization:

```bash
bash .claude/skills/tag-release-logs/scripts/generate-release-notes.sh <previous-tag> <new-tag> <new-tag>
```

Map onto `ChangelogEntryType`. **The API takes the enum as a number** (this repo has no
`JsonStringEnumConverter`):

| Notes section | ChangelogEntryType | JSON value |
|---|---|---|
| 🚀 Features (`feat:`) | `Added` — or `Changed`/`Removed` if the commit replaces or removes something users could do before | 0 (`Changed` = 1, `Removed` = 3) |
| 🐛 Bug Fixes (`fix:`) | `Fixed` | 4 |
| `perf:` commits | `Changed` | 1 |
| ⚠️ Breaking Changes | Whatever actually changed (`Added`/`Changed`/`Removed`) — write the description so the break is obvious | — |
| A `chore:` that is a real security dependency bump | `Security` | 5 |
| Other `refactor:`/`chore:`/`build:`/`ci:`/`style:`/`docs:`/`test:` | **Omit by default** — not user-visible | — |

(`Deprecated` = 2.) Rewrite each surviving commit into a plain, user-facing sentence — not the
raw commit message. `feat(workspace): A4 membership-based notification recipients` becomes
"Workspace notifications now reach every member, whichever workspace they're currently in". Match
the voice of the seeded entries in `CoreDbContext.SeedChangelog`: plain, short, no jargon, no
file or ticket references.

### C2 — Show the plan, ask for confirmation

```
New ChangelogRelease  (or: adding entries to existing release "0.4.0", per C0)
Version:     0.4.0        (no leading "v" — the frontend adds it when displaying)
ReleasedAt:  01112026 00:00:00

Entries:
  [Added]   Workspace admins can manage their members' roles from the workspace drawer
  [Changed] Users now keep their own role in each workspace they belong to
  [Fixed]   Workspace notifications reach members who are currently in another workspace
```

Ask: **"Reply yes to publish this to the changelog, no to cancel, or describe edits to the
wording/categorization."** Do not call the API until the user confirms.

### C3 — Obtain an authenticated token

Needs a bearer token for a caller holding `changelog.write` (a platform admin has it). Never ask
for a password in chat and never hardcode one:

1. If `$CHANGELOG_API_TOKEN` is set, use it.
2. Otherwise tell the user to export one (an access token from their browser session or the Bruno
   collection: `export CHANGELOG_API_TOKEN=...`) and stop until it's set.
3. `$CHANGELOG_BASE_URL` defaults to `http://localhost:5121` (the API's local `http` profile in
   `Core.Api/Properties/launchSettings.json`). Never assume a staging/production host unless the
   user names it.

### C4 — Publish (only after confirmation + token)

Dates go in this API's format, `ddMMyyyy HH:mm:ss` UTC (`DateTimeOffsetFormatConverter`).

**New release:**

```bash
curl -s -X POST "$CHANGELOG_BASE_URL/api/v1/changelog" \
  -H "Authorization: Bearer $CHANGELOG_API_TOKEN" \
  -H "Content-Type: application/json" \
  -d '{
    "version": "0.4.0",
    "releasedAt": "01112026 00:00:00",
    "entries": [
      { "type": 0, "description": "Workspace admins can manage their members' roles from the workspace drawer" },
      { "type": 1, "description": "Users now keep their own role in each workspace they belong to" },
      { "type": 4, "description": "Workspace notifications reach members who are currently in another workspace" }
    ]
  }'
```

**Adding to an existing release found in C0** — one call per entry:

```bash
curl -s -X POST "$CHANGELOG_BASE_URL/api/v1/changelog/$RELEASE_ID/entries" \
  -H "Authorization: Bearer $CHANGELOG_API_TOKEN" \
  -H "Content-Type: application/json" \
  -d '{ "type": 0, "description": "..." }'
```

Check each response for success and a returned id; report failures immediately. A 409 on create
means the version already exists (check the demo seed range above).

### C5 — Report

```
Changelog updated: 0.4.0 (released 01112026)
  + Added   Workspace admins can manage their members' roles from the workspace drawer
  + Changed Users now keep their own role in each workspace they belong to
  + Fixed   Workspace notifications reach members who are currently in another workspace

Visible at GET /api/v1/changelog and on the app's Changelog page.
```

For a "ship it" request, summarize all three phases together (tag, release URL, changelog).

### Hard constraints (Phase C)

- **Never** call C4 before the user confirmed the exact wording/categorization in C2.
- **Never** ask for a password in chat or embed one in a command — only an already-issued token.
- **Never** target a non-localhost `$CHANGELOG_BASE_URL` unless the user names that host.
- **Never** invent history — only summarize what the script (or the user) reports.
- **Never** duplicate a release that already exists for the same change — run C0 first.
