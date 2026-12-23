---
trigger: always_on
description: Conventional Commits format for all git commits in this repo
---

# Conventional Commits

All commit messages MUST follow Conventional Commits.

## Format

```text
type(optional-scope): subject

optional body

optional footer
```

## Types (English)

Use one of: `feat`, `fix`, `docs`, `style`, `refactor`, `test`, `chore`, `build`, `ci`.

## Scope

- English, kebab or short noun (examples: `protocol`, `instrumentation`, `analyzer`, `sample`, `smoke`, `build`, `deps`).
- Recommended when the change targets a clear area; not mandatory for tiny chores.
- New scopes are allowed; the example list is not a closed whitelist.

## Subject

- English. See `.agents/rules/language.md`.
- Type and scope stay in English.
- Imperative / concise; no trailing period required.
- Focus on why when helpful; avoid dumping file lists.

## Breaking changes

Use `type(scope)!: subject` and/or a footer:

```text
BREAKING CHANGE: description
```

## Examples

```text
feat(protocol): add length-prefixed framing
fix(instrumentation): do not open the pipe when GRAFT_ENABLE is unset
chore(deps): add StyleCop.Analyzers
docs: update the M0 task split
```

## Agent behavior

When creating commits in this repository, draft messages in this format. Do not use free-form subjects without a type prefix.
