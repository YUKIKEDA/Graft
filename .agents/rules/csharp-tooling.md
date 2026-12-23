---
trigger: glob
description: CSharpier formatting and StyleCop analyzer conventions for C# work
globs: "**/*.cs, **/*.csproj, **/*.props, **/*.targets"
---

# C# formatting and linting

## Formatter: CSharpier

- CSharpier is the only C# formatter. Do not fight it with hand-formatting or alternate formatters.
- Local tool is pinned in `.config/dotnet-tools.json`. After clone: `dotnet tool restore`.
- Format: `dotnet csharpier format .` (or path). Check: `dotnet csharpier check .` (CI later).
- Editor: install recommended `csharpier.csharpier-vscode`; format on save is enabled via `.vscode/settings.json`.
- Config: `.csharpierrc.json`.

## Linter: StyleCop.Analyzers

- Referenced for all `.csproj` via `Directory.Build.props`.
- Settings: `stylecop.json` + `.editorconfig`.
- **`src/**` public API requires XML docs** (warning): `SA1600` and related enabled under `[src/**/*.cs]`.
- `src/Directory.Build.props` sets `GenerateDocumentationFile=true`.
- `tests/`, `tools/`, sample-apps: documentation rules stay off.
- File-header rules stay off. `SA1101`, `SA1502`, `SA1009`, `SA1111` stay off (CSharpier / modern C#).
- Severity stays **warning** in `.editorconfig`, and `TreatWarningsAsErrors=true` in `Directory.Build.props` fails builds on warnings.
- When adding/changing public members under `src/`, include XML docs in the same change.

## Interaction

- Let CSharpier own whitespace/layout.
- Let StyleCop own naming, ordering, and readability rules that do not conflict with CSharpier.
- If a StyleCop rule conflicts with CSharpier output, disable or downgrade that StyleCop rule in `.editorconfig` rather than disabling format on save.
