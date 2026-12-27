# Code signing policy

Free code signing is provided by [SignPath.io](https://signpath.io), with a certificate from the [SignPath Foundation](https://signpath.org).

## Roles

- **Author / reviewer / approver:** SumitaRinku (repository owner). Every release is approved manually in SignPath before signing completes.
- Releases are built only from this repository's tagged commits by the GitHub-hosted workflow `.github/workflows/release.yml`.

## What is signed

`SideMic.exe`, `SideMic.dll` (before packaging) and the installer `SideMic-win-Setup.exe`. Third-party binaries are not re-signed. Velopack's own `Update.exe` is added by `vpk pack` and is not signed by this flow.

## Privacy

SideMic does not send audio or personal data to any server. Neural voice models are downloaded only when the user chooses them. See the README.

## Maintainer setup (one-time, done by the repository owner)

1. Apply to SignPath Foundation and create the SignPath project `SideMic` with signing policy `release-signing` (manual approval), and artifact configurations `app` and `installer` (contents in `.signpath/artifact-configurations/`).
2. Add the "GitHub.com" trusted build system and install the SignPath GitHub App on this repository.
3. Enable MFA on all accounts involved.
4. Set repository variable `SIGNPATH_ORGANIZATION_ID` and secret `SIGNPATH_API_TOKEN` (API token of a submitter user).

Until the variable is set, the workflow skips all signing steps.
