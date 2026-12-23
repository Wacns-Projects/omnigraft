# Security

## Reporting a problem

Please do not open a public issue. Use **Report a vulnerability** on the
[Security page](https://github.com/Wacns-Projects/omnigraft/security) of the repository. If
that button is not there, open an issue that only asks for a private way to get in
touch, with no details.

Say which version you use, what happens and how to reproduce it. Never send a real
token, sign-in file or the contents of `.omnigraft`.

Only the latest version gets security fixes.

## What matters most

- A sign-in token being shown, logged or sent anywhere except the service that
  issued it.
- One account's sign-in being used for another.
- OmniGraft changing or signing out a `default` account.
- Deleting or writing files outside OmniGraft's own folder.

## What OmniGraft does not protect against

Accounts are kept apart so they can be used side by side. This is not a security
barrier: any program running as your Windows user can read every account's files.
Anyone who can sign in to your Windows account can use them too.

Antigravity sign-ins for extra accounts are kept in a file and not in Windows
Credential Manager. Do not share, sync or upload `%USERPROFILE%\.omnigraft`.

Releases are not code-signed. Download them only from this repository and check them
against `SHA256SUMS.txt`.
