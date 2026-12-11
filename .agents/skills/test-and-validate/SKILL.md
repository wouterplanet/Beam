---
name: test-and-validate
description: Validate Beam changes and acceptance criteria with automated tests, builds and Windows runtime evidence.
---

# Test And Validate

Read docs/harness/quality-gates.md. Run applicable build, unit, integration and UI tests; record exact commands, exit codes and environment. Verify x64 and ARM64 builds separately from native execution. Exercise relevant edge cases from ROADMAP.md. Do not fake interactive Windows tests on headless or non-Windows hosts. Mark unavailable checks blocked, not passed. Report requirement-level results and update handoff.

Use repository root as the reference base. Follow AGENTS.md. No proprietary tool or connector is required.
