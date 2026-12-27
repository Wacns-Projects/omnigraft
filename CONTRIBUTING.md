# Contributing

Bug reports and small, focused pull requests are welcome. For a larger change, open
an issue first so we can agree on it.

## Setting up

You need Windows and the .NET 10 SDK or newer.

```powershell
dotnet build OmniGraft.slnx
dotnet test OmniGraft.slnx
```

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

- Run the tests, and add one for a bug you fixed.
- Give it a title such as `fix(window): keep the buttons visible`. It becomes a line in the release
  notes. [Titles of commits and pull requests](.github/COMMIT_CONVENTION.md) lists the types.
- Keep to one subject, so that the title can describe all of it. A fix and a feature are two pull
  requests, unless [they can't be separated](.github/COMMIT_CONVENTION.md#more-than-one-kind-of-change).
- Say what you tested by hand, and with which app versions.
- Check that nothing contains a token, email, account name or your user folder.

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

`.\tools\package.ps1` in PowerShell 7 builds the same packages on your PC.

By contributing you agree that your work is under the [MIT licence](LICENSE).
