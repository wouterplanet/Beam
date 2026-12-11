---
name: handoff
description: Persist Beam development context when stopping, switching agents, or completing a task.
---

# Handoff

Use native handoff if available, but always persist durable state. Inspect git diff and test results. Update STATUS.md and TASKS.md with evidence, not guesses. Replace HANDOFF.md using docs/harness/handoff-template.md. Include branch, commit, dirty files, requirements, exact commands/results, untested cases, blockers and next action. Never include secrets or screenshot contents. Do not mark unverified work done.

Use repository root as the reference base. Follow AGENTS.md. No proprietary tool or connector is required.
