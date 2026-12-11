---
name: orchestrator
description: Plan and coordinate Beam tasks when starting or resuming a milestone, using native planning and delegation when available.
---

# Orchestrator

Read STATUS.md, TASKS.md and HANDOFF.md; verify git state and CI. Select the earliest dependency-ready task across M1–M6. Continue after each task; record blocked verification separately. Map requirement IDs, dependencies and acceptance tests. Use native planning/subagents if supported; otherwise execute sequentially. Assign disjoint files to parallel workers, integrate centrally, and advance through all six milestones without approval when dependencies permit. Route implementation, review and validation to the relevant skills. Record blockers and invoke handoff before stopping.

Use repository root as the reference base. Follow AGENTS.md. No proprietary tool or connector is required.
