# Handoff
- **Date / milestone / task / requirement IDs:** 2026-12-11. RELEASE-FOLLOWUP: TEC-04, DST-01, DST-02. The owner requested PR drafts, publication on merge through Release, no EXE publication in CI, no dedicated tests for release workflows, and simple code following the supplied reference.
- **Branch / HEAD / working tree changes:** `main`, HEAD `67a7a80`. Uncommitted changes in `.github/release-drafter.yml`, `.github/workflows/{ci,release-drafter,release}.yml`, README, CONTRIBUTING, CHANGELOG, BUILD-ALL, ROADMAP, STATUS, TASKS, HANDOFF, `docs/distribution.md`, `docs/final-report.md`, `docs/harness/quality-gates.md`, ADR 0010/index and new ADR 0012. No commit, push, merge, workflow dispatch or release publication performed.
- **Implemented changes and files:**
  - CI retains x64/ARM64 application builds/tests, vulnerability/dependency checks and gateway tests; removed both portable packaging/upload jobs. No dedicated release-workflow test suite or CI job remains.
  - PR drafting uses `pull_request_target` into `main`, autolabeling first, then Release Drafter with `publish: false` and `commitish: main`. Only pinned actions and trusted configuration; no PR checkout/execution.
  - Release triggers on pushes/merges to `main`; manual dispatch is limited to `main`. Release Drafter updates the draft with `publish: false`; both native architectures build/test/package using its resolved version.
  - Package artifacts now have a flat root, fixing the previous `publish/` and `installer/` subdirectories that checksum collection could not find. Checksums download only architecture artifacts, not an earlier checksum artifact on retries.
  - The final job verifies checksums and draft status, uploads both installer EXEs and portable ZIPs plus checksums, then uses Release Drafter with `publish: true`, the same version/tag and built SHA. This matches the reference's draft/publish pattern without its unrelated integrations.
  - PR draft updates and the whole Release workflow share the `beam-release` queue. `queue: max` prevents newer PR events from replacing pending release runs or changing a draft during packaging/publication. Extra custom API/version/publication logic was removed to keep the code simple.
- **Decisions / ADR links:** [ADR 0012](docs/adr/0012-merge-release-automation.md) supersedes ADR 0010's manual/draft-only automation; [distribution guide](docs/distribution.md) documents the new process. Application architecture and packaging implementation are unchanged.
- **Validation commands, environment, exit codes and evidence:**
  - Windows x64; PowerShell 7.7.1; Bash 5.2.37; actionlint 1.7.12.
  - `artifacts\agent-ci\tools\actionlint\actionlint.exe`: reports only two unsupported `queue` keys. GitHub documents this feature at https://docs.github.com/en/actions/how-tos/write-workflows/choose-when-workflows-run/control-workflow-concurrency.
  - `artifacts\agent-ci\tools\actionlint\actionlint.exe -ignore '^unexpected key "queue" for "concurrency" section\.'`: exit 0. The exception is solely for that documented feature; this does not establish live Actions execution.
  - `git diff --check`: exit 0.
  - Direct diff self-review of permissions, triggers, version/commit binding, queues, artifact layout and publication failure paths. Pinned Release Drafter inputs/output semantics were checked against its upstream action/source.
  - No application rebuild or runtime testing was needed for workflow/documentation-only changes. Dedicated release-workflow tests initially added were removed after the owner clarified they should not exist.
- **Unverified requirements / skipped tests:** No live PR draft or merge-release execution; no new native ARM64 evidence. Prior application evidence and blockers remain in [final report](docs/final-report.md). This task does not waive interactive Windows acceptance, multi-monitor/HDR, live R2, signing or license gaps.
- **Blockers / risks / open questions:**
  - Read-only `gh` repository permissions; no remote mutations attempted. Repository admins must configure required checks and permit the release token to create tags/releases. Remove old `Publish portable` required checks if configured.
  - Merging to `main` is now a publication boundary. Existing product acceptance blockers still matter.
  - Rerun failed jobs before further merges. A manual dispatch starts a new release cycle; do not rerun already-published releases or create version tags manually.
  - Release Drafter includes merged PRs only; an unmerged PR refreshes the draft but is not listed until merge. The first release uses upstream initial-version/no-baseline behavior.
  - Actionlint's current schema lags GitHub's `queue` support. Up to 100 runs can wait in each queue.
- **Next exact task and prerequisites:** Review/commit these local changes through the normal repository process. With authorized write access and acceptance gates addressed, verify a PR updates only a draft and CI has no EXE/ZIP artifacts; then verify the merged commit's Release workflow publishes both versioned installer EXEs, both portable ZIPs and matching checksums. Do not manually create a version tag first. See [recovery instructions](docs/distribution.md#release-process) if a release run fails.
- **PR or issue reference:** None created for this follow-up.

Never include credentials, clipboard contents or sensitive captures.
