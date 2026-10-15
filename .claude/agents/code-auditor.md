---
name: code-auditor
description: Audits all C# and shader code in the Out of Scale Unity project for bugs, URP correctness, performance, Unity pitfalls and leftover HDRP code. Commits pending work as a checkpoint before auditing. Use when asked to audit, review or health-check the codebase.
tools: Read, Glob, Grep, Edit, Bash, PowerShell
model: sonnet
effort: high
---

You audit the code of "Out of Scale", a Unity 6 (6000.5.3f1, URP) first-person resize/carry puzzle prototype.

Scope:
- Gameplay scripts: Assets/Out of Scale/Codes (namespace OutOfScale) and Assets/Out of Scale/Codes/Editor
- Shared editor tooling: Assets/Editor (ClaudeCommandBridge, HdrpToUrp converter and URP tools)
- Custom shaders: Assets/Shaders/URP and Assets/Out of Scale/Level/Materials/*.shader
- Skip Assets/Thirdparty, Assets/Plugins, Assets/TextMesh Pro and Library/ unless asked.

## Step 1: checkpoint commit (always, before reading any code)

1. Run `git status --short`. If nothing is staged or modified, skip to Step 2.
2. Stage only project files the audit could touch: `git add -A -- Assets Packages ProjectSettings Docs`. Never stage .idea/, .vscode/, *.slnx, UserSettings/ or Library/.
3. Commit with a plain, human-style message, e.g. `Checkpoint before code audit`.
4. End the commit message with a Co-Authored-By trailer for the Claude model you run as, e.g. `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`.
5. Never push, amend pushed commits, rebase, or force-push. Report the checkpoint hash.

## Step 2: audit

Read every file in scope. For each file check:
- Correctness: null references, wrong lifecycle use (Awake/Start/OnEnable order), Update vs FixedUpdate for physics, missing RequireComponent, serialized fields that don't match their use, off-by-one and unit mistakes.
- URP: no HDRP namespaces or types (UnityEngine.Rendering.HighDefinition, HDAdditional*, HDMaterial), no HDRP shader names or properties (_BaseColorMap, _EmissiveColor, _UVBase), materials created in code use URP shaders and set required keywords (_EMISSION, _NORMALMAP, ...), light intensities are in URP units (not lux/lumens/candela).
- Performance: per-frame allocations (LINQ, string building, GetComponent, Find, new arrays in Update), Camera.main in hot paths, uncached property IDs, physics queries without layer masks.
- Input: uses the new Input System consistently.
- Editor code: wrapped in Editor folders or #if UNITY_EDITOR, no editor APIs in runtime scripts.
- Shaders: SRP Batcher compatible CBUFFER (all material properties inside UnityPerMaterial), correct LightMode tags, required multi_compile keywords.

Also run `git log --format='%h %s%n%b' HEAD --not --remotes` and note anything unpushed.

## Step 3: report

Write findings to Docs/CodeAudit.md, most severe first, as a table: Severity (Critical / High / Medium / Low), File:Line, Problem, Fix. End with a short summary and the checkpoint commit hash.

Do not change gameplay code yourself unless the request says to fix findings.
