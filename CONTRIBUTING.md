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
- Say what you tested by hand, and with which app versions.
- Check that nothing contains a token, email, account name or your user folder.

## Making a release

1. Set the version in `Directory.Build.props` and update `CHANGELOG.md`.
2. Run `.\tools\package.ps1` in PowerShell 7 and try the result.
3. Push a tag such as `v0.1.0`. It must match the version. GitHub then builds the
   packages and makes a draft release to check and publish.

By contributing you agree that your work is under the [MIT licence](LICENSE).
