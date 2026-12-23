---
trigger: always_on
description: PR title/body must follow the repo pull request template
---

# Pull requests

## Title

Same as Conventional Commits: `type(optional-scope): subject` (English).

## Body

Follow `.github/pull_request_template.md` exactly — same section headings:

1. `## Summary`
2. `## Related`
3. `## Test plan`
4. `## Risk / Rollback`
5. `## Checklist`

- Write the title and body in **English** (`.agents/rules/language.md`).
- Empty optional fields: write `N/A`, do not delete the section.
- When using `gh pr create`, pass a body that matches this template (PowerShell here-string; see `powershell-shell` rule).
- Do not invent alternate section names.
- **Issue link (required):** In `## Related`, put a GitHub closing keyword on its **own line**:
  - `Closes #N` or `Fixes #N` or `Resolves #N`
  - A bare URL, or `Issue: #N`, does not close the Issue
  - After `gh pr create` / `gh pr edit`, verify with `gh pr view --json closingIssuesReferences`
- Record `./build.ps1` in the test plan when the change can affect the build or tests. Launched-app tests stay `dotnet test Graft.slnx -m:1`
