# Beam

![Beam logo](assets/beam-logo.png)

**Capture it. Beam it.** A tool by Wouter Planet.

Beam is a planned speed-first Windows 11 screenshot utility built with C# and Avalonia for x64 and ARM64. Development starts with local region capture and clipboard pasting; inline annotations, history and optional Cloudflare R2 sharing follow. No binaries are supplied in this specification package.

![Capture interface concept](assets/capture-reference.jpg)

## Project documentation
[Requirements](REQUIREMENTS.md) · [Architecture](ARCHITECTURE.md) · [Roadmap](ROADMAP.md) · [Design](DESIGN.md) · [Agent instructions](AGENTS.md)

Planned distribution: self-contained EXE, portable ZIP, installer and Winget. Installation instructions, contribution guide, R2 setup, shortcut reference and changelog will be maintained as implementation progresses. Proposed shortcut defaults: Print Screen region, Alt+Print Screen window, Ctrl+Print Screen monitor, Ctrl+C copy, Ctrl+S save, Ctrl+U upload, Ctrl+Z/Y undo/redo, Ctrl+H history, Delete annotation, Escape deselect/cancel; V/A/R/L/B/P tools. Defaults subject to Windows conflicts; use BUILD-ALL.md.

Copyright © Wouter Planet. Intended public-source distribution with redistribution restrictions; exact license not yet selected. Public visibility alone does not grant redistribution rights. Do not represent this project as open source until an appropriate license is chosen.

## Agent harness V3
[Full implementation mandate](BUILD-ALL.md): implement all six milestones without intermediate approval. Runtime verification remains mandatory.
See [portable agent harness](docs/harness/README.md), [status](STATUS.md), [tasks](TASKS.md) and [handoff](HANDOFF.md).
