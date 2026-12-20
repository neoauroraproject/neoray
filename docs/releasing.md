# Releasing Neoray

## GitHub Actions (normal releases)

Releases are built by [`.github/workflows/release.yml`](../.github/workflows/release.yml) on GitHub's Windows runners:

1. Set `<Version>` in `src/Neoray.App/Neoray.App.csproj` and write `build/notes-<version>.md` (`__SHA256__` is replaced with the installer's hash).
2. Commit, then push a tag: `git tag -a v0.2.5 -m "Neoray 0.2.5"` and `git push origin main v0.2.5`.
3. The workflow builds, runs the tests, builds the installer with `build/release.ps1`, attests its provenance and creates the GitHub Release with `Neoray-Setup-<version>.exe`, `Neoray-Setup.exe` and their `.sha256` files.

The tag must match `<Version>`, or the build stops. Every push and pull request to `main` also builds and runs the tests. Anyone can check that a download came from this workflow:

```
gh attestation verify Neoray-Setup-0.2.5.exe -R neoauroraproject/neoray
```

## Local build

```powershell
.\build\release.ps1 -Version 0.2.0 -RequireSigning
```

The script:

1. Runs `dotnet publish`: Release, `win-x64`, self-contained, ReadyToRun.
2. Signs Neoray's own binaries (`Neoray*.exe` and `Neoray*.dll`).
3. Builds `dist\release\Neoray-Setup-<version>.exe` with NSIS (`build\installer\neoray.nsi`). NSIS signs the uninstaller before it is packed into the installer.
4. Signs and verifies the installer.
5. Writes `<installer>.sha256` next to it.

Requirements: the .NET 9 SDK, NSIS 3.08 or later, and the Windows SDK (for `signtool`).

## Signing configuration

Set signing through environment variables. Never commit certificates or passwords.

| Variable | Use |
|---|---|
| `NEORAY_SIGN_THUMBPRINT` | A certificate in the Windows cert store, or on a USB token or cloud HSM. EV and new OV certificates must be stored this way. |
| `NEORAY_SIGN_PFX` + `NEORAY_SIGN_PFX_PASSWORD` | A `.pfx` file (older OV certificates only). |
| `NEORAY_SIGN_TIMESTAMP` | Optional. RFC 3161 timestamp server. Default: DigiCert. |

## SmartScreen

SmartScreen decides by the reputation of the publisher's certificate. Any signature alone is not enough.

- **Unsigned or self-signed:** every user sees "Windows protected your PC". A self-signed certificate is only trusted on the machine that made it.
- **OV certificate** (from Sectigo, DigiCert, SSL.com and others):
  - The installer shows your verified publisher name.
  - Warnings continue until enough users have downloaded signed builds to build reputation, which can take days to weeks.
  - Keep signing every release with the same certificate so reputation carries over.
- **EV certificate:** Microsoft has removed EV's instant SmartScreen bypass. It now builds reputation the same way as OV.
- **Azure Trusted Signing:** low monthly cost. Neoray is not set up for it yet. It would need its own `signtool` dlib setup in place of the variables above, and it has identity-verification and eligibility rules.

Also submit each new release to Microsoft (https://www.microsoft.com/wdsi/filesubmission) as "software developer". This speeds up reputation and helps with false positives from Defender, which VPN tools often trigger.
