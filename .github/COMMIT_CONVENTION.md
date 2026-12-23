# Titles of commits and pull requests

Every change goes through a pull request. It is merged as one commit that takes the pull request's
title and number, so the title is what people read in the history and in the release notes.

```text
type(area): what changes
```

- Start with one of the types below, in lower case.
- The area is optional: `accounts`, `usage`, `tokens`, `chats`, `window`, `tray`, `cli`, `update`, `docs` or `release`.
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

## More than one kind of change

Split them if each works without the other: one pull request for the fix, one for the feature. Each
then gets its own line in the release notes, and one can be taken back without the other.

Keep them together only if they can't be separated. Then:

- Use the type of what people notice most. That is `feat` if there is anything new, otherwise `fix`.
- A fix to something this same pull request adds is part of the feature, not a change of its own.
- Tick every kind that applies in the description, and list each change there.
- Give each change its own line in `CHANGELOG.md`. The release notes start with those lines, so a fix
  inside a `feat` is still announced.
- Add `!` if any part of it breaks something.

A check reads the title of each pull request and adds the label that puts it under the right heading.
Commits inside a pull request may have any title. History from before this convention stays as it is.
