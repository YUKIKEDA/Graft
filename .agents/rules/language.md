---
trigger: always_on
description: English is the repository language; bilingual docs keep a Japanese translation in sync
---

# Language

Human source of truth: [`docs/language.md`](../../docs/language.md).

## English everywhere

Write everything you commit or post on GitHub in **English**:

- Code: identifiers, XML docs, inline comments, exception messages
- Tests: method names, remarks, comments, assertion and skip messages
- Docs, `.agents/` rules and skills, `.github/` templates
- Commit messages, PR titles and bodies, Issues, review replies

Chat with the user may be in any language. Before writing comments or docs, read [`.agents/skills/english-writing/SKILL.md`](../skills/english-writing/SKILL.md). When a review corrects wording, add the general rule to that skill in the same change.

## Bilingual documents

These have a Japanese translation next to them. **English is the source of truth.**

| English               | Japanese                 |
| --------------------- | ------------------------ |
| `README.md`           | `README.ja.md`           |
| `CONTRIBUTING.md`     | `CONTRIBUTING.ja.md`     |
| `docs/design.md`      | `docs/design.ja.md`      |
| `docs/roadmap.md`     | `docs/roadmap.ja.md`     |
| `docs/conventions.md` | `docs/conventions.ja.md` |
| `docs/language.md`    | `docs/language.ja.md`    |

- When you change one file of a pair, change the other in the **same PR**, with the same headings in the same order
- If you cannot update the Japanese side, say so in `## Summary` and open a follow-up Issue `docs: sync <file>.ja.md`, linked in `## Related`
- A Japanese-only change must not change the meaning. Change the English file first
- Keep the language switch line at the top of both files
- Do not add a new bilingual document without adding it to the table above and to `docs/language.md` and `docs/language.ja.md`

## Where Japanese is allowed

- The `*.ja.md` files in the table above
- `.agents/skills/natural-japanese/` (vendored; do not edit)
- The Japanese terminology table in `.agents/skills/english-writing/SKILL.md`
- The language switch line
- Sample-app UI strings, XAML, and fixture JSON that the app under test displays
- The Win32 dialog accessible name, which matches the OS label
- Test data that is non-ASCII on purpose. Write the reason in a comment next to it

## Design source

The design source is [`docs/design.md`](../../docs/design.md). `.dev/` is local scratch and is gitignored.
