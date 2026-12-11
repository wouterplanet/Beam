---
name: code-review
description: Review Beam changes for correctness, SOLID boundaries, security and maintainability before merge.
---

# Code Review

Inspect the actual diff against requirements. Check native resource lifetime, UI thread affinity, cancellation, DPI coordinates, clipboard contention, dependency direction, error paths and secret handling. Flag findings with file/line, severity, impact and suggested fix. Distinguish verified defects from hypotheses. Use independent native reviewer when available; otherwise disclose self-review. Never approve solely because compilation succeeds.

Use repository root as the reference base. Follow AGENTS.md. No proprietary tool or connector is required.
