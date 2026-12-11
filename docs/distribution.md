# Beam distribution and release engineering

This guide covers building, packaging, optionally signing and publishing releases of Beam for Windows x64 and ARM64. It applies to the `TEC-*` and `DST-*` requirements in [REQUIREMENTS.md](../REQUIREMENTS.md) and to roadmap milestone M6.

> PRs maintain a draft; merging into `main` automatically builds and publishes a versioned release through the **Release** workflow. **CI** only builds/tests/scans and uploads test results, not EXEs or portable ZIPs. Winget submission remains manual. See [ADR 0012](adr/0012-merge-release-automation.md) for the authorization change.

## Deliverables per version

| File | Description |
| --- | --- |
| `Beam-<version>-win-x64-portable.zip` | Self-contained single-file `Beam.exe` plus README, third-party notices and `licenses\` (x64) |
| `Beam-<version>-win-arm64-portable.zip` | The same for ARM64 |
| `Beam-<version>-x64-setup.exe` | Per-user Inno Setup installer (x64) |
| `Beam-<version>-arm64-setup.exe` | Per-user Inno Setup installer (ARM64) |
| `SHA256SUMS.txt` | SHA-256 of the four files above (`sha256sum` format) |

The release workflow also produces filled winget manifests as a workflow artifact (`winget-manifests`). They are not attached to the release.

## Prerequisites

- The .NET SDK from [global.json](../global.json): 10.0.100 or a later feature band (`rollForward: latestFeature`).
- PowerShell 7 (`pwsh`). The scripts also run on Windows PowerShell 5.1.
- For installers: Inno Setup 6.3 or later, from <https://jrsoftware.org/isdl.php>, `winget install --id JRSoftware.InnoSetup -e` or `choco install innosetup -y`. `installer\Beam.iss` compiles with 6.7.1 (the version on GitHub-hosted Windows runners) and with 7.1.1.
- For the optional upload gateway: Node.js 22 or 24 (see [cloud/worker](../cloud/worker)).
- For optional signing: a code-signing PFX and `signtool.exe` from the Windows SDK.

## Build and test locally

```powershell
dotnet restore Beam.slnx
dotnet build Beam.slnx -c Release --no-restore
dotnet test Beam.slnx -c Release --no-build --filter "Category!=Interactive"
./tools/Test-VulnerablePackages.ps1 -NoRestore      # fails on any vulnerable direct or transitive package
```

Tests that need a real interactive desktop are tagged `Category=Interactive`. CI excludes them, so run them manually on a Windows 11 desktop.

To avoid clashing with another build's `bin`/`obj` folders, pass `--artifacts-path artifacts\<name>` to `dotnet` commands, or `-ArtifactsPath` to the scripts.

## Portable publish (`tools\Publish-Beam.ps1`)

```powershell
./tools/Publish-Beam.ps1 -Runtime win-x64                        # version from Directory.Build.props
./tools/Publish-Beam.ps1 -Runtime win-arm64 -Version 1.2.3
./tools/Publish-Beam.ps1 -Runtime win-x64 -VersionSuffix ci.42   # 0.1.0-ci.42
```

The script runs this command:

```text
dotnet publish src\Beam.UI\Beam.UI.csproj -c Release -r <rid> --self-contained true
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
  -p:EnableCompressionInSingleFile=false -p:PublishReadyToRun=true -p:DebugType=none
  -p:Version=<version>
```

It then:

1. Stages the output in `artifacts\publish\<rid>\`.
2. Requires `README.md` and `THIRD-PARTY-NOTICES.md`, and copies `LICENSE*` when present.
3. Writes `artifacts\publish\Beam-<version>-<rid>-portable.zip` and prints its SHA-256.
4. Signs `Beam.exe` first when `-Sign` is passed.

The script is idempotent: it recreates the staging folder and ZIP on every run. It stops on the first failure (`$ErrorActionPreference = 'Stop'`, `$LASTEXITCODE` checks).

Other parameters:

- `-Project` and `-ExeName` publish a different project. They were used to validate the script with `tools\Beam.CaptureSpike`.
- `-Configuration`, `-OutputRoot` and `-ArtifactsPath` change the build configuration and output locations.
- `-AllowMissingNotices` skips the notices requirement. Use it only for local experiments.

### Why single-file with native self-extraction

Avalonia needs native SkiaSharp, HarfBuzzSharp and ANGLE libraries (`libSkiaSharp.dll`, `libHarfBuzzSharp.dll`, `av_libglesv2.dll`). They cannot be loaded from inside a single-file bundle. Two options were considered:

- **Put the native DLLs beside `Beam.exe`.** This gives a multi-file "single-file" app and is easy to break when users copy only the EXE.
- **Bundle them with `IncludeNativeLibrariesForSelfExtract=true` (chosen).** The release is one `Beam.exe`. On first start the .NET host extracts the native libraries to `%TEMP%\.net\Beam\<bundle-hash>\` and reuses them on later starts.

Bundle compression is disabled because decompressing on every launch costs startup time. The ZIP compresses the EXE instead.

Measured on an x64 development machine for 0.1.0-agentci.1:

- `Beam.exe` is 192.7 MB and the portable ZIP is 74.1 MB.
- `Beam.exe --background` logged "starting" about 0.2 s after the process began logging. Its working set was about 81 MB after 8 s.
- Only the three libraries above were extracted to `%TEMP%\.net\Beam\<hash>`.

Run the performance-review skill to get startup benchmarks for a release.

The installer's uninstaller removes `%TEMP%\.net\Beam`. With the portable ZIP, users can delete that folder manually.

## Installer (`installer\Beam.iss`, `tools\Build-Installer.ps1`)

```powershell
./tools/Publish-Beam.ps1   -Runtime win-x64 -Version 1.2.3
./tools/Build-Installer.ps1 -Runtime win-x64 -Version 1.2.3   # -> artifacts\installer\Beam-1.2.3-x64-setup.exe
```

`Build-Installer.ps1` looks for `ISCC.exe` in this order:

1. `-IsccPath`
2. `$env:ISCC_PATH`
3. `Inno Setup 6` and then `Inno Setup 7`, under Program Files (x86), Program Files and `%LOCALAPPDATA%\Programs`
4. `PATH`

If none is found, it fails with installation guidance. It passes these defines to ISCC: `/DAppVersion`, `/DAppNumericVersion` (x.y.z for VersionInfo), `/DArch` (`x64` or `arm64`), `/DSourceDir` (the publish staging folder) and `/DOutputDir`.

Installer behaviour:

- **Per-user install, no elevation.** It installs to `%LOCALAPPDATA%\Programs\Beam` (`PrivilegesRequired=lowest`). The x64 build allows `x64compatible` machines and the ARM64 build allows `arm64`, both in 64-bit mode.
- **Fixed AppId.** `{1C38431B-5648-4A71-A9F4-DA9C58A0F166}` makes upgrades replace the existing installation. Publisher is "Wouter Planet".
- **Installed build.** The installer writes `installed.marker` beside `Beam.exe`, which turns it into an installed build (see below).
- **Start menu shortcut** "Beam" with AppUserModelID `WouterPlanet.Beam`.
- **Tasks:**
  - "Start Beam when I sign in" (checked by default) writes `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` value `Beam` = `"<app>\Beam.exe" --background`. The uninstaller removes it.
  - An optional desktop shortcut "Beam Capture" (`--capture region`, unchecked by default).

  Inno Setup remembers the selected tasks on upgrade.
- **Launch after install.** "Launch Beam" runs after an interactive install; it is skipped for silent installs.
- **Closing a running Beam.** Beam's single-instance mutex is per-session and per-data-folder (`Local\WouterPlanet.Beam.<hash>`), so `AppMutex` cannot be used. Instead the installer and uninstaller:
  1. Run `Beam.exe --exit`, which asks the running instance to quit gracefully.
  2. Wait.
  3. Terminate only processes whose image path is the installed `Beam.exe`, as a fallback.

  Restart Manager (`CloseApplications`) covers anything else that has the files open.
- **Uninstall cleanup.** The uninstaller runs `"<app>\Beam.exe" --uninstall-cleanup` before deleting files. This removes:
  - settings in `%AppData%\Beam`;
  - history, logs and credentials in `%LocalAppData%\Beam`;
  - the startup Run value;
  - the AUMID registration;
  - the desktop shortcut.

  Exported images are kept. The uninstaller then deletes `%TEMP%\.net\Beam` and the install folder.

### Portable vs installed behaviour

| | Portable ZIP | Installed |
| --- | --- | --- |
| Detection | No `installed.marker` beside `Beam.exe` | `installed.marker` beside `Beam.exe` |
| Settings | Beside `Beam.exe` | `%AppData%\Beam` |
| History and logs | `%LocalAppData%\Beam` | `%LocalAppData%\Beam` |
| Start at sign-in | Enabled from Beam settings (HKCU Run) | Installer task or Beam settings |
| Removal | Run `Beam.exe --uninstall-cleanup`, then delete the folder | Apps > Installed apps > Beam > Uninstall |

## Code signing (optional)

Signing is optional and undecided (DST-04). Builds are unsigned by default. `tools\Sign-BeamFiles.ps1` signs with `signtool` (SHA-256 digest, RFC 3161 timestamp) and reads its configuration only from environment variables:

| Variable | Meaning |
| --- | --- |
| `BEAM_SIGNING_CERT_PATH` | PFX path (required to sign) |
| `BEAM_SIGNING_CERT_PASSWORD` | PFX password (optional) |
| `BEAM_SIGNING_TIMESTAMP_URL` | Timestamp server (default `http://timestamp.digicert.com`) |
| `BEAM_SIGNTOOL_PATH` | Explicit `signtool.exe` (default: newest Windows SDK) |

Locally, set these variables and pass `-Sign` to `Publish-Beam.ps1` (signs `Beam.exe`) and to `Build-Installer.ps1` (signs the setup and uninstaller through the Inno Setup `SignTool` hook).

In GitHub Actions, the release workflow signs only when repository secret `BEAM_SIGNING_CERT_BASE64` (base64 of the PFX) is set. In that case it:

1. Decodes the secret to `$RUNNER_TEMP`.
2. Uses secret `BEAM_SIGNING_CERT_PASSWORD` and optional repository variable `BEAM_SIGNING_TIMESTAMP_URL`.
3. Always deletes the PFX at the end of the job.

Without the secret, the workflow emits a "Code signing skipped" notice and continues unsigned. No secret is ever required. Unsigned binaries can trigger SmartScreen warnings.

## Continuous integration

| Workflow | Trigger | Jobs (check names) |
| --- | --- | --- |
| [ci.yml](../.github/workflows/ci.yml) | push to `main`, pull requests, manual | `Build and test (x64)`, `Build and test (ARM64)`, `Gateway tests (Node 22)`, `Gateway tests (Node 24)`, `Dependency review` (PRs only) |
| [codeql.yml](../.github/workflows/codeql.yml) | push to `main`, pull requests, weekly (Mon 04:27 UTC), manual | `Analyze (csharp)`, `Analyze (javascript-typescript)`, `Analyze (actions)` |
| [release-drafter.yml](../.github/workflows/release-drafter.yml) | `pull_request_target` into `main`: opened/reopened/synchronize/edited/labeled/unlabeled | `Label pull request`, then `Update draft release` |
| [release.yml](../.github/workflows/release.yml) | push to `main` (including merges), manual on `main` | `Draft release`, `Build, test and package (win-x64/win-arm64)`, `Checksums and winget manifests`, `Publish release` |

Details:

- **x64 build and test.** Restores, builds `Beam.slnx` in Release and runs `dotnet test --filter "Category!=Interactive"` with TRX and coverage. The job fails if no TRX file was produced. It uploads the `test-results-x64` artifact, then fails if `tools\Test-VulnerablePackages.ps1` reports any vulnerable package (including transitive ones).
- **ARM64 jobs** run natively on GitHub's `windows-11-arm` runners.
- **Gateway jobs** run `npm ci` (or `npm install` when there is no lockfile) and `node --test` in `cloud/worker`.
- **Dependency review** fails PRs that add dependencies with known vulnerabilities of severity high or above.
- **Permissions and pinning.** Every workflow defaults to `contents: read`. Write scopes are granted only to the jobs that need them: CodeQL `security-events: write`, PR labeling/drafting, and release publication. The `pull_request_target` workflow runs only pinned actions using configuration from the trusted base branch; it never checks out or executes PR code, including fork PRs. Every third-party action is pinned to a full commit SHA with a version comment, and checkouts do not persist credentials. Superseded CI and CodeQL runs are cancelled.

[Dependabot](../.github/dependabot.yml) checks NuGet (central package management at the repository root), GitHub Actions and npm (`cloud/worker`) weekly, grouping minor and patch updates. Create the labels `dependencies` and `ci` in the repository so Dependabot can apply them.

### Branch protection (manual configuration)

Repository files cannot enforce branch protection. In **Settings > Rules > Rulesets** (or Branches) for `main`, configure these settings:

- Require a pull request before merging.
- Require status checks to pass and the branch to be up to date. Required checks:
  - `Build and test (x64)` and `Build and test (ARM64)`
  - `Gateway tests (Node 22)` and `Gateway tests (Node 24)`
  - `Dependency review`
  - `Analyze (csharp)`, `Analyze (javascript-typescript)` and `Analyze (actions)`
- Block force pushes and deletions. Optionally require signed commits and linear history.
- Under **Code security**, enable Dependabot alerts and security updates, secret scanning and push protection. The dependency-review action requires the dependency graph.
- Restrict who can create `v*` tags with a tag ruleset.
- Allow the release workflow's `GITHUB_TOKEN` to create release tags; an incompatible tag ruleset will block publication. Do not require the removed `Publish portable` CI checks.

## Release process

1. **PR draft.** Release Drafter creates or updates an unpublished draft named `Beam v<next>` on PR events targeting `main`, after autolabeling:
   - It categorises PRs by label: Security, Features, Bug Fixes, Performance, Documentation, Maintenance. The `skip-changelog` label excludes a PR.
   - It resolves the next version from labels: `major` or `breaking` bump the major version; `minor`, `feature` or `enhancement` bump the minor version; anything else bumps the patch version.
   - The autolabeler applies labels from the branch prefix (`feat/`, `fix/`, `perf/`, `docs/`, `chore/`, …), conventional PR titles and changed paths.
   - Its configuration is [.github/release-drafter.yml](../.github/release-drafter.yml).
   - Drafting explicitly targets `main`, not GitHub's temporary PR merge ref. Release Drafter includes **merged** PRs, not unmerged proposals; the merging PR enters the notes when the release workflow refreshes them. Before the first published release there is no comparison baseline, so Release Drafter uses its initial-version/no-changes defaults.
2. **Merge and version.** A merge (or any direct push) to `main` triggers `release.yml`. Release Drafter updates the draft with `publish: false` for the triggering commit. Release builds use its resolved version in MSBuild and the packaging scripts; no manual tag or `Directory.Build.props` version bump is needed.
3. **Build and verify.** The release workflow:
   1. Builds and tests natively on x64 and ARM64 and runs the vulnerability gate.
   2. Packages both portable ZIPs and installer EXEs, optionally signing them.
   3. Stages files under one flat artifact root, verifies all four expected files, and generates `SHA256SUMS.txt` and winget manifests.
   4. Re-verifies the downloaded checksums and uploads only to a draft, never an already-published release.
4. **Publish.** After the four packages and checksums upload successfully, Release Drafter runs with `publish: true`, the same version/tag and the exact built commit. GitHub publishes the draft as the latest release and creates `v<version>` at that commit. Failed builds or uploads leave the release unpublished.

PR draft updates and the entire Release workflow share the `beam-release` concurrency group. `queue: max` serializes them without newer PR events replacing a pending release run (up to 100 pending runs).

**Recovery:** rerun failed jobs before merging further changes. Manual dispatch from `main` starts a new release cycle; other branches/tags are skipped. Do not rerun an already-successful release or manually create its tag. Inspect a failed draft for stale assets before retrying a different version. Never delete or overwrite a published version to retry.

The configured automation does not waive the outstanding interactive/hardware/license gates in [STATUS.md](../STATUS.md). Repository branch protection must enforce pre-merge checks; no workflow can establish those administrator settings by itself.

Verify the downloads:

```powershell
Get-FileHash .\Beam-1.2.3-x64-setup.exe -Algorithm SHA256   # compare with SHA256SUMS.txt
```

```bash
sha256sum --check --ignore-missing SHA256SUMS.txt
```

## winget (manual submission)

Templates live in `packaging\winget\WouterPlanet.Beam\__VERSION__\`: manifest schema 1.12.0, per-user `inno` installers for x64 and arm64, package identifier `WouterPlanet.Beam`. The release workflow uploads filled manifests as the `winget-manifests` artifact. To create them locally:

```powershell
./tools/New-WingetManifest.ps1 -Version 1.2.3 -InstallerDir artifacts\installer
# or with hashes from SHA256SUMS.txt: -X64Sha256 <hash> -Arm64Sha256 <hash>
winget validate --manifest artifacts\winget\manifests\w\WouterPlanet\Beam\1.2.3
```

The installer URLs point to `https://github.com/wouterplanet/Beam/releases/download/v<version>/Beam-<version>-<arch>-setup.exe`, so submit only after the release is published.

Before the first submission:

- Replace the placeholder `License` text in the locale manifest once a license is chosen.
- Consider adding `LicenseUrl`.

Then submit a PR to [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs) manually, using `wingetcreate submit` or a fork. Do not submit pre-releases to the community repository.

## Artifacts layout (local, `artifacts\` is git-ignored)

```text
artifacts\
  publish\
    win-x64\                         staged single-file app (Beam.exe, README.md, THIRD-PARTY-NOTICES.md, licenses\)
    win-arm64\
    Beam-<ver>-win-x64-portable.zip
    Beam-<ver>-win-arm64-portable.zip
  installer\
    Beam-<ver>-x64-setup.exe
    Beam-<ver>-arm64-setup.exe
  winget\manifests\w\WouterPlanet\Beam\<ver>\*.yaml
```

## Verification status

The following were run locally on Windows 11 x64:

- **Portable publish:**
  - `Publish-Beam.ps1` produced x64 portable ZIPs for Beam.UI and for `tools\Beam.CaptureSpike`, and the published executables started.
  - The ARM64 cross-publish produced a valid ARM64 PE image but was not run, because no ARM64 hardware was available.
- **Installers:**
  - `installer\Beam.iss` compiled for x64 and arm64 with Inno Setup 6.7.1 and 7.1.1.
  - A silent install, upgrade-while-running and uninstall-while-running round trip of the x64 installer verified the installed-mode marker, Run value, Start menu AUMID, desktop task, graceful close and complete uninstall cleanup.
- **Workflows and configuration:**
  - Release automation follow-up: dedicated release-workflow tests and their CI job were removed at the owner's request. Application build/tests and package integrity checks remain.
  - `actionlint` 1.7.12 reports only two unsupported `queue` keys. `queue: max` is supported by [GitHub's concurrency documentation](https://docs.github.com/en/actions/how-tos/write-workflows/choose-when-workflows-run/control-workflow-concurrency); linting with the narrow `-ignore '^unexpected key "queue" for "concurrency" section\.'` exception passes. This is a linter compatibility limitation, not GitHub execution evidence.
  - The Release Drafter and Dependabot configurations validate against their JSON schemas.
  - The winget manifests pass `winget validate`.

Not yet verified (blocked locally):

- Real GitHub Actions runs of the updated PR-draft/merge-publication path, including ARM64 runners and release uploads. The local `gh` identity has read-only repository access; no release was published during validation.
- Signing with a real certificate.
- Running on ARM64 hardware.
