# Language

Human source of truth: [`docs/language.md`](../../docs/language.md).

## English everywhere

Write everything you commit or post on GitHub in **English**:

- Code: identifiers, XML docs, inline comments, exception messages
- Tests: method names, remarks, comments, assertion and skip messages
- Docs, `.agents/` rules and skills, `.github/` templates
- Commit messages, PR titles and bodies, Issues, review replies

Chat with the user may be in any language. Before writing comments or docs, read [`.agents/skills/english-writing/SKILL.md`](../skills/english-writing/SKILL.md). When a review corrects wording, add the general rule to that skill in the same change.

## Where Japanese is allowed

- `.agents/skills/natural-japanese/` (vendored; do not edit)
- The Japanese terminology table in `.agents/skills/english-writing/SKILL.md`
- Sample-app UI strings, XAML, and fixture JSON that the app under test displays
- The Win32 dialog accessible name, which matches the OS label
- Test data that is non-ASCII on purpose. Write the reason in a comment next to it
- `website/i18n/ja/` (Japanese user documentation translations for the Docusaurus `ja` locale; English under `docs/guide/` remains canonical)

## Design source

The design source is [`docs/design.md`](../../docs/design.md). `.dev/` is local scratch and is gitignored.
