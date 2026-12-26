# Graft — Agent notes

In-process UI testing for WPF. Design source of truth: `docs/design.md`. Open work: `docs/roadmap.md`. WPF gap matrix: `docs/competitive-gap.md`.

**Consumer usage example (canonical):** `tests/sample-apps/SampleWpfApp.Tests` (see `docs/guide/README.md`). FlaUI mirror: `tests/sample-apps/SampleWpfApp.FlaUI.Tests`. Shared core and external solver CLI: `tests/sample-apps/SampleApp.Core` and `tests/sample-apps/SampleCliApp`.

## Tooling (must follow)

| Concern       | Choice                          | Details                                                                                                                                                                     |
| ------------- | ------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Commits       | Conventional Commits            | `.agents/rules/conventional-commits.md` (`always_on`)                                                                                                                       |
| Pull requests | GitHub template + rules         | `.github/pull_request_template.md`, `.agents/rules/pull-requests.md`                                                                                                        |
| Shell         | PowerShell (Windows)            | `.agents/rules/powershell-shell.md` (`always_on`); skill: `.agents/skills/powershell-git/`                                                                                  |
| Formatter     | CSharpier                       | `.config/dotnet-tools.json`, `.csharpierrc.json`, format on save via `.vscode/`                                                                                             |
| CI            | GitHub Actions                  | `.github/workflows/ci.yml` (hosted: format/build/unit). Full UI: `.github/workflows/ui.yml` self-hosted interactive, opt-in via `GRAFT_ENABLE_UI_CI`. See `CONTRIBUTING.md` |
| Linter        | StyleCop.Analyzers              | `Directory.Build.props`, `stylecop.json`, `.editorconfig` (warning severity; failed via `TreatWarningsAsErrors=true`)                                                        |
| XML docs      | Required on `src/**` public API | Enforced via StyleCop and `TreatWarningsAsErrors=true`; `GenerateDocumentationFile` in `src/Directory.Build.props`                                                          |
| Test docs     | Required on Fact/Theory methods | `.agents/rules/testing.md` — `summary` + `remarks` (Preconditions/Steps/Expected); no Analyzer yet                                                                          |

## Quick commands

```bash
# Hosted CI equivalent (includes Release pack and package verification; no launched-app E2E):
./build.ps1

dotnet test tests/sample-apps/SampleWpfApp.Tests
# Full solution: SendInput UI tests flake under cross-assembly parallel launches.
# Required: -m:1 (or run UI projects sequentially). See docs/design.md §9.
dotnet test Graft.slnx -m:1
```

## Commit style (summary)

- `type(optional-scope): subject`
- Types: `feat|fix|docs|style|refactor|test|chore|build|ci`
- Scope: English, recommended not required; examples only (not a closed list)
- Subject: English; type and scope stay English
- Breaking: `!` and/or `BREAKING CHANGE:` footer

## C# style (summary)

- Format with CSharpier only; do not hand-warp layout against it
- StyleCop rules are warning-severity in `.editorconfig` and fail builds via `TreatWarningsAsErrors=true` in `Directory.Build.props`
- **Public API in `src/`** must have XML docs (`summary` / `param` / `returns` as needed) — enforced by `TreatWarningsAsErrors=true`
- **Tests (`tests/**`):** every Fact/Theory needs `summary` + `remarks` with `Preconditions` / `Steps` / `Expected` in English. Theory: one remarks block per method. See `.agents/rules/testing.md`
- `tools/`, sample-apps: XML docs not required
- Library packages multi-target `net8.0;net10.0` (`net8.0-windows;net10.0-windows` for `Graft.Instrumentation.Wpf`); `Graft.Instrumentation.Analyzer` stays `netstandard2.0`; `Graft.McpServer` stays `net8.0` with `RollForward=Major`

## Branches

- `type/<issue-number>-<slug>` after an Issue exists (`.agents/rules/workflow.md`)
- Solution file: `Graft.slnx` (classic `Graft.sln` is gitignored)

## Issues

- Open from a template; the template sets a `type:<value>` label: `bug`→`type:bug`, `feat`→`type:feat`, `refactor`→`type:refactor`, `test`→`type:test`, `design`→`type:docs`, `task`→`type:chore`
- Labels always use `<axis>:<value>`. Refactoring uses `refactor`, not `task`. Mapping: `CONTRIBUTING.md` § Issues, `.agents/rules/workflow.md`

## Pull requests

- Title: Conventional Commits (`type(scope): subject`)
- Body: follow `.github/pull_request_template.md` (English). `## Related` includes `Closes #N` on its own line
- Agent rule: `.agents/rules/pull-requests.md`

## Shell (Windows / PowerShell)

- Agent shell is PowerShell — **no bash heredoc** (`cat <<'EOF'`)
- Quote git upstream as `'@{u}'` (bare `@{u}` is a PowerShell hashtable)
- Multi-line commit/PR body: PowerShell here-string `@"..."@`
- Details: `.agents/rules/powershell-shell.md` / skill `powershell-git`
