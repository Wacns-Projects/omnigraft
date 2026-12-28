# Contributing

Everybody is welcome to help, and much of it needs no code. Please keep to the [code of conduct](CODE_OF_CONDUCT.md).

## What helps most

- **Say what works for you.** Kimi Code and Grok Build were only tried with stand-ins so far, not with real accounts. Windows 10,
  several screens and screen readers need people who use them too. Tell it in the
  [discussions](https://github.com/Wacns-Projects/omnigraft/discussions), or in a
  [bug report](https://github.com/Wacns-Projects/omnigraft/issues/new?template=bug.yml) if something is wrong.
- **Translate.** A language is one file of texts. [Languages](docs/languages.md) shows how. The Arabic draft needs somebody who
  speaks Arabic to read it.
- **Improve the documentation** where it is unclear, wrong or missing something.
- **Fix a bug or build a feature.** Look for the label
  [good first issue](https://github.com/Wacns-Projects/omnigraft/issues?q=is%3Aissue+is%3Aopen+label%3A%22good+first+issue%22) or
  [help wanted](https://github.com/Wacns-Projects/omnigraft/issues?q=is%3Aissue+is%3Aopen+label%3A%22help+wanted%22), or take
  something from the [roadmap](ROADMAP.md).

You can send a small fix right away. For anything larger, open an issue first so we can agree on it and nobody works for
nothing. What stands under **Parked** or **Won't build** on the roadmap isn't taken without that.

## Setting up

You need Windows and the .NET 10 SDK or newer.

```powershell
dotnet build OmniGraft.slnx
dotnet test OmniGraft.slnx
```

The tests of the window open real windows for a moment. For a small change, run the ones that fit, and leave the rest to GitHub,
which runs them all for every pull request:

```powershell
dotnet test tests/OmniGraft.Tests --filter "FullyQualifiedName~TaskbarTests"
```

## Find your way

| Folder | What is in it |
|---|---|
| `src/OmniGraft.Core` | Accounts, limits, tokens and conversations, without a window |
| `src/OmniGraft.App` | The window, the icon by the clock and the settings |
| `src/OmniGraft.Cli` | The `omnigraft` command |
| `tests` | Tests of the core and the command, and of the window |

[How OmniGraft works](docs/how-it-works.md) explains the rest. Before you change something people see, read [DESIGN.md](DESIGN.md),
which says where things go and how they look, and [PRODUCT.md](PRODUCT.md), which says who it is for.

## Keep your own accounts safe

A development copy uses your real accounts unless you tell it not to. Point it at an
empty folder first:

```powershell
$env:OMNIGRAFT_HOME = Join-Path $env:TEMP "omnigraft-dev"
```

This moves OmniGraft's own folder only. `default` accounts are still your real ones,
so do not run `open`, `close`, `run` or `usage` on them while testing a change.

To work on the window with made-up accounts:

```powershell
dotnet run --project src/OmniGraft.App -- --demo
```

Add `--scene` and a name for a rare situation, such as `--scene no-apps`. `DemoScenes.cs` has them all.

Tests must use made-up data in temporary folders. They must not start a provider's
app, contact a provider, or read a real sign-in.

## Style

- Match the code around your change. Keep it small and direct.
- Comment only on what the code cannot show.
- Messages for people say what happened and what to do, in plain English.
- Warnings are errors.
- When you adapt code from another project, check its licence and add a one-line
  credit where it is used.

## Before you open a pull request

Fork the repository, make a branch in your fork and open the pull request against `main`.

- Run the tests, and add one for a bug you fixed.
- Give it a title such as `fix(window): keep the buttons visible`. It becomes a line in the release
  notes. [Titles of commits and pull requests](.github/COMMIT_CONVENTION.md) lists the types.
- Keep to one subject, so that the title can describe all of it. A fix and a feature are two pull
  requests, unless [they can't be separated](.github/COMMIT_CONVENTION.md#more-than-one-kind-of-change).
- Say what you tested by hand, and with which app versions.
- Check that nothing contains a token, email, account name or your user folder.
- For something people notice, tick it in `ROADMAP.md` or add it there, and update its row in `docs/features.md`.
- Leave the version in `Directory.Build.props` as it is. Raising it publishes a release, which the maintainer does.

## After you opened it

- With your first pull request, the checks start only when the maintainer has allowed them. After that they start by themselves
  and take about 15 minutes.
- An automatic review may leave comments. Answer them, or say why you disagree. Every comment has to be resolved before the merge.
- The maintainer reads it, may ask for changes and merges it. Your name then stands beside it in the release notes.


`main` is protected. A pull request can be merged when GitHub has built and tested it, checked its
title, and looked for security problems in the code and in new packages. It then joins the merge
queue, where GitHub tests it together with those ahead of it and merges it if that works.

## Making a release

Nobody publishes by hand. Merging a change that raises the number in `Directory.Build.props` does it:

1. Raise the number in the pull request that finishes a version, and give the version its part at the top of
   `CHANGELOG.md`. That part opens the release notes, followed by every pull request since the last release.
   Leave the number alone in changes that people can't use yet.
2. GitHub builds the packages for that pull request and tries them: it starts the portable copy, updates the
   version before and installs from nothing. The run keeps pictures of the window. Look at them and at the notes.
3. After the merge, GitHub builds, tests and tries it again and then publishes it. If a step fails, nothing is
   published, and the next merge tries again. So does the **Release** workflow, started by hand on `main`.

The version for ARM is built, tested and tried beside the other one, on GitHub's PCs with such a processor, and is part of the same
release. Installed copies look for updates by the names `releases.win.json` and `releases.win-arm64.json`, so these never change.

If GitHub has no ARM PCs for hours and a version for everybody else is urgent, cancel the run that waits and start **Release** by hand
on `main` with the box about ARM ticked. All tests and trials of the x64 version still have to pass. The release then has no files for
ARM at all, and copies on ARM stay as they are until the next version. Nothing adds the missing files later.

### Test versions

To give a version only to people who chose test versions, set `TestVersion` in `Directory.Build.props` to `true` in the pull request
that raises the number. The rest is the same. GitHub then marks the release as a pre-release, which all other copies leave out.

- For the next version that is for everybody, raise the number again and set `TestVersion` back to `false`. Its notes also tell what
  the test versions before it brought.
- Don't take the mark off a published test version instead. It would still call itself a test version.
- Installed copies see only the 10 newest releases. So after 9 test versions in a row, a normal one has to come first. The workflow
  refuses another test version until then.
- It also refuses one while an earlier number in `CHANGELOG.md` never came out. Nobody else would get that version any more. Publish it
  first, or put its part into that of the test version.

`.\tools\package.ps1` in PowerShell 7 builds the same packages on your PC, and with `-Processor arm64` those for ARM.

By contributing you agree that your work is under the [MIT licence](LICENSE).
