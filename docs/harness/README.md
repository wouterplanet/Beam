# Portable agent harness
Canonical instructions: root AGENTS.md. Canonical skills: .agents/skills/<name>/SKILL.md. Skills are plain Markdown and can be read explicitly by any agent, regardless of automatic discovery support. No connector or external orchestration service is required.

Use built-in planning, delegation, handoff and review where supported. The orchestrator and handoff skills are project-specific policies, not replacements for native features. If unavailable, execute sequentially. Persist state regardless of native context transfer. Never allow two agents to edit the same files concurrently; use isolated branches/worktrees when available and integrate through one owner.

Copilot: .github/copilot-instructions.md points to canonical instructions. If your client does not discover .agents/skills, explicitly reference the relevant SKILL.md or copy the skill directories into its supported discovery path. Codex: use AGENTS.md and .agents/skills where supported. Claude Code: CLAUDE.md points to AGENTS.md. Other agents: explicitly read AGENTS.md and the relevant skill. Automatic discovery and native handoff availability vary by client/version; not verified here. Avoid duplicate independent instruction sets.

Start prompt: Read AGENTS.md, STATUS.md, TASKS.md and HANDOFF.md. Use native planning if available and follow the orchestrator skill. Read BUILD-ALL.md and implement all M1–M6 tasks continuously. Validate, review and persist handoff at each checkpoint. Do not ask for intermediate approval.
