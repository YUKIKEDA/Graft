# Language policy

People who read Graft come from different language backgrounds. This page defines the language used across the repository.

The always-applied agent rule is [`.agents/rules/language.md`](../.agents/rules/language.md). How to write English in this repository is in [`.agents/skills/english-writing/SKILL.md`](../.agents/skills/english-writing/SKILL.md).

## Rule

**English is the language of the repository.** Everything that is committed is written in English, except the narrow exceptions listed below.

| Area                                                                            | Language |
| ------------------------------------------------------------------------------- | -------- |
| Code: identifiers, XML docs, inline comments, exception messages                | English  |
| Tests: method names, remarks, comments, assertion and skip messages             | English  |
| `docs/`, `AGENTS.md`, `SECURITY.md`, `README.md`, `CONTRIBUTING.md`             | English  |
| `.agents/rules/`, `.agents/skills/`, `.github/` (templates, workflows)          | English  |
| Commit messages, PR titles and bodies, Issue titles and bodies, review comments | English  |

Conversations in chat, or with the maintainer, may use any language. What is committed or posted on GitHub follows this table.

## Exceptions

Japanese text is allowed only in:

- `.agents/skills/natural-japanese/` (third-party skill, managed by `skills-lock.json`, not edited by hand)
- the terminology table in the writing skill, and examples in this policy
- sample-app UI strings, XAML, and fixture JSON that the app under test displays
- Win32 dialog accessible names, which match the OS label (for example `ファイル名(N):`)
- other test data that must be non-ASCII on purpose. Write the reason in a comment next to it
- `website/i18n/ja/` (Japanese user documentation translations for the Docusaurus `ja` locale; English under `docs/guide/` remains canonical)
