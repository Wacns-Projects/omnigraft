# Titles of commits and pull requests

Every change goes through a pull request. It is merged as one commit that takes the pull request's
title and number, so the title is what people read in the history and in the release notes.

```text
type(area): what changes
```

- Start with one of the types below, in lower case.
- The area is optional: `accounts`, `usage`, `tokens`, `window`, `tray`, `cli`, `update`, `docs` or `release`.
- Say what changes for the person using it, in 72 characters or fewer, without a full stop.
- Add `!` before the colon if something that worked before now works differently, and explain it in the
  description.

| Type | Use it for | Heading in the release notes |
|---|---|---|
| `feat` | Something new | New |
| `fix` | A bug that is gone | Fixed |
| `perf` | The same, but faster or lighter | Faster |
| `docs` | Documentation only | Documentation |
| `refactor`, `test`, `build`, `ci`, `chore`, `style` | Work that nobody sees in the app | Maintenance |
| `revert` | Taking a change back | Other changes |

Examples:

```text
feat(usage): show credits and extra spending
fix(window): keep the buttons visible at 200% text
perf(tokens): read only new records
feat(cli)!: rename --out to --file
```

A check reads the title of each pull request and adds the label that puts it under the right heading.
Commits inside a pull request may have any title. History from before this convention stays as it is.
