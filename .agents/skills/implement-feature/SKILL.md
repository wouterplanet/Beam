---
name: implement-feature
description: Implement a scoped Beam feature or bug fix against approved requirements and architecture.
---

# Implement Feature

Read the relevant requirement IDs, ROADMAP.md and ARCHITECTURE.md. Define acceptance tests before coding. Keep Core independent of UI and native APIs; use DI and MVVM at real boundaries. Preserve offline capture and avoid synchronous disk/network work on the hot path. Add regression tests, handle disposal and cancellation, and document material decisions in docs/adr. Do not expand scope; apply BUILD-ALL.md defaults and record decisions in ADRs. Run validation and handoff.

Use repository root as the reference base. Follow AGENTS.md. No proprietary tool or connector is required.
