# Quality gates
Required before merge: all applicable tests pass, x64 and ARM64 builds succeed, dependency vulnerability scan passes agreed policy, static analysis runs. Release Drafter generates draft notes on PRs; publishing is separate in the merge-triggered Release workflow, authorized in [ADR 0012](../adr/0012-merge-release-automation.md). CI does not package or upload EXEs.

M1-01 must create actual GitHub Actions checks and document exact commands once the solution exists. Suggested commands: dotnet restore, dotnet build -c Release, dotnet test -c Release, dotnet list package --vulnerable --include-transitive (adapt to selected SDK). Configure protected branch required checks in GitHub; repository files alone cannot enforce branch protection. Pin action versions securely. No secrets for untrusted PRs.

Runtime gates: interactive Windows tests for hotkeys, overlay, clipboard and multi-monitor/DPI; native ARM64 evidence separate from cross-build. Record skipped checks as blocked. Benchmark targets are proposed until measured. Missing required evidence blocks acceptance and release readiness, but not implementation of independent tasks. Run the tester skill at every runnable milestone; record PASS/FAIL/BLOCKED per scenario. No fabricated waivers. Review changes for architecture boundaries, resource disposal, privacy and regressions. Use synthetic screenshots only.

This package specifies gates; it does not pretend to contain working CI for a nonexistent solution.
