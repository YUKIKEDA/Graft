---
trigger: always_on
description: Engineering standards — layout, TFM, analyzers, local build gate
---

# Engineering

Coding details: [`docs/conventions.md`](../../docs/conventions.md), and:

- [`.agents/rules/csharp-tooling.md`](csharp-tooling.md)
- [`.agents/rules/testing.md`](testing.md)

Human process: `CONTRIBUTING.md`. Local gate: `./build.ps1`.

## Layout

- Solution file: **`Graft.slnx`**. Do not commit `Graft.sln` (it is gitignored)
- Libraries stay split under `src/` (`Graft.Core`, `Graft.Protocol`, `Graft.Instrumentation`, `Graft.Instrumentation.Wpf`, `Graft.Instrumentation.Analyzer`, `Graft.McpServer`, `Graft.TestUtilities`). Do not collapse them into one project
- Tests stay under `tests/`. Sample apps stay under `tests/sample-apps/`
- `tools/Graft.SmokeClient` stays as the manual diagnostic client
- Canonical design is `docs/design.md`
- `.dev/` is local scratch and is gitignored. Do not treat it as permission to code

## Targets

- Library packages multi-target `net8.0;net10.0` (`net8.0-windows;net10.0-windows` for `Graft.Instrumentation.Wpf`). `Graft.Instrumentation.Analyzer` stays `netstandard2.0`. `Graft.McpServer` stays `net8.0` with `RollForward=Major`. Tests and tools default to `net8.0` (`net8.0-windows` for WPF)
- Nullable is enabled. `TreatWarningsAsErrors` is `true` in `Directory.Build.props`. StyleCop rules stay warning-severity in `.editorconfig` and fail builds through `TreatWarningsAsErrors`
- Format with CSharpier (`dotnet csharpier`). Do not switch the gate to `dotnet format`
- Public API under `src/` needs XML docs (enforced by `TreatWarningsAsErrors`). See `csharp-tooling.md`
- Every Fact/Theory has `summary` and `remarks` with the headings Preconditions / Steps / Expected, written in English. See `testing.md`
- Comments and XML docs are English. See [`.agents/skills/english-writing/SKILL.md`](../skills/english-writing/SKILL.md)

## Verification gate

- Windows, before a PR: `./build.ps1` (tool restore, CSharpier check, restore and build `Graft.slnx`, unit tests that do not launch an app, `GraftTest` builds, Release pack of all 9 packages with analyzer first, and `tools/verify-packages.ps1 -ExpectSymbols`)
- Launched-app and SendInput tests are not part of that script. Run `dotnet test Graft.slnx -m:1`
- Hosted CI is `.github/workflows/ci.yml`. Interactive UI CI is `.github/workflows/ui.yml` and stays opt-in
