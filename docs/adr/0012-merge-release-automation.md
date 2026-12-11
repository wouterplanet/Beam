# ADR 0012: PR drafts and merge-triggered releases

- Status: Accepted
- Date: 2026-12-11
- Scope: TEC-04, DST-01, DST-02; supersedes the draft-only automation in ADR 0010

## Context

The owner requested PR drafts, merge-triggered publication of Windows x64/ARM64 EXEs,
no executable packaging in CI, no dedicated release-workflow tests, and a simple setup
following the supplied reference's `publish: false` / `publish: true` pattern.
This authorizes merge publication, not publication from the development session.

## Decision

- CI builds/tests both architectures and scans dependencies; no packaging or executable artifacts.
  No dedicated release-workflow tests or test job are added; application tests remain unchanged.
- PR labeling and drafting use `pull_request_target` with pinned actions, trusted base-branch
  configuration and no checkout or execution of PR code. Drafts target `main`; Release Drafter
  adds only merged PRs to the changelog.
- A push to `main` triggers the separate Release workflow. Protected-branch PR requirements
  remain an administrator responsibility. Manual dispatch on `main` supports recovery.
- Draft with Release Drafter's `publish: false`; build/test/package the exact triggering commit
  for both architectures using its resolved version. No committed version bumps.
- Verify checksums and upload both installer EXEs, both portable ZIPs and checksums to the draft.
  Only then use Release Drafter's `publish: true` with the same version/tag and built SHA.
- PR draft updates and Release share one concurrency group with `queue: max` so draft changes
  cannot race packaging/publication or replace pending runs. No custom release-management framework.
- Winget submission, signing purchases and legal license selection remain outside automation.

## Consequences

Merging is now a publication boundary; required checks and outstanding product acceptance gates
must be considered before merge. Failed builds/uploads cannot publish incomplete releases.
The release workflow's token needs permission to create tags/releases under repository rules.
No live release was triggered during implementation. Actionlint 1.7.12 needs a narrowly scoped exception for the documented
`queue` key until its schema catches up. No application runtime behavior changes.
