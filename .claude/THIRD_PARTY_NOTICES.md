# Third-party agents, commands and skills

Copied into this project on 2026-11-04 from https://github.com/wshobson/agents
(commit 7e2fb559cf4b824b27f1fec49fe88f7511066d26), plugins `team-collaboration`,
`documentation-generation` and `conductor`.

- Repository license: MIT, Copyright (c) 2024 Seth Hobson.
- The `conductor` plugin declares Apache-2.0 in its plugin.json and says it is adapted from a Google project
  under Apache 2.0. See https://github.com/wshobson/agents/tree/main/plugins/conductor
  and https://www.apache.org/licenses/LICENSE-2.0 .

Changes made when copying (no wording changes otherwise):
- Conductor commands are saved as `conductor-<name>.md`, so `/conductor:status` is `/conductor-status` here,
  and references to them inside the files were renamed to match.
- `$CLAUDE_PLUGIN_ROOT/templates/` in `commands/conductor-setup.md` now points to `.claude/conductor-templates/`.

Where things went:
- `.claude/agents/`: conductor-validator, api-documenter, docs-architect, mermaid-expert, reference-builder,
  tutorial-engineer, dx-optimizer
- `.claude/commands/`: conductor-*, doc-generate, issue, standup-notes
- `.claude/skills/`: context-driven-development, track-management, workflow-patterns,
  architecture-decision-records, changelog-automation, openapi-spec-generation
- `.claude/conductor-templates/`: Conductor's document templates

Also adapted (MIT, Copyright (c) 2025 VoltAgent) from https://github.com/VoltAgent/awesome-claude-code-subagents:
`agents/scrum-master.md`, `agents/technical-writer.md`.
