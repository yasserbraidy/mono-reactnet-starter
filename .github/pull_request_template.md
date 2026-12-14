**Base branch must be development (promotions: stage, main).**

### Description

<!-- What the pull request does. Present tense, a short list if there are several changes.
     Over 400 changed lines: say why it cannot be split. -->

### Ticket

<!-- An issue link or the Plan.md phase. Write "none" if there is none. -->

### How to Test

<!-- Commands to run, pages to open, requests to send. -->

### Context / History

<!-- Why this change, earlier attempts, related pull requests. -->

### Screenshots

<!-- UI changes: before and after. Behaviour changes: logs or a recording. -->

### Checklist

- [ ] Tests added (new .NET tests have `/// <summary>` XML docs)
- [ ] Docs and API collections updated if an endpoint, config key or phase status changed
- [ ] No secrets
- [ ] Branched from `development`; commits are Conventional Commits with explicit paths
- [ ] `dotnet build BackendStarter.slnx` passes (backend changes)
- [ ] `npm run lint` and `npm run build` pass in `Core.Client` (client changes)
- [ ] Nothing changed in `Core.Client/src/kit` or `src/core`; starter code changes are small (see `STARTERS.md`)
