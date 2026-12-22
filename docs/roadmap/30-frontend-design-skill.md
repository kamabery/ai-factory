# 30: New UI through the factory uses the Frontend Design skill, with a Prototype stage for complex UI

**Status:** done 2026-12-22 on the local board (grilled 2026-12-17, D1-D9 below): P2 proven 2026-12-18, P1 by tagtodo (I-052, J-061, J-062). Not proven live: a later feature
following `docs/DESIGN.md` with no `- Design:` line; tagtodo's next feature shows it. **Branch:** `feature/30-frontend-design`.
**Depends on:** 27 (run order only; nothing it builds is needed), plus a template-projects half (the skill's
template copy and DESIGN.md's direction section). Proven on the local board only (README, "Both boards at the end").
**Size:** grew in the grill from 1 session to about 2-3 (a new column and stage).

## Why

Kurt wants every new UI the factory builds to go through the Frontend Design skill (`frontend-design`, from
`anthropics/skills`), so new apps and new pages get a deliberate visual direction instead of the builder's
templated defaults (2026-12-03). Today nothing asks for it: the builder (`factory/plugin/agents/builder.md`) has the
`Skill` tool but is told only about `/aspire-starter:boot-strap-app`, and the ui-reviewer checks tokens and
consistency against the target's `docs/DESIGN.md`, not whether a design was thought through.

The skill is installed in this repo only, untracked (`.agents/skills/frontend-design`, pinned in `skills-lock.json`).
Found 2026-12-17, after it was reinstalled at `anthropics/skills@6e83444`: the installer writes to `.agents/skills/`,
which other agent tools read but Claude Code does not. Claude Code loads skills only from `.claude/skills/`,
`~/.claude/skills/` or a plugin, so this copy does not load even in a human session in this repo, never mind in a job.

What a job can load: the runner passes two `--plugin-dir`s (`ClaudeRunner.cs`): `factory/plugin` (the `factory`
plugin) and the template workspace (the `aspire-starter` plugin). The `ai-factory` NuGet package packs
`factory/plugin/**`, so the cloud runner image carries the factory plugin; it installs the template workspace's
packages only, not its skills.

For complex UI, a skill loaded mid-build is too late: the design should be seen and approved before specs are
written. So the grill added a **Prototype** stage (Kurt, 2026-12-17).

## Decisions (Kurt, 2026-12-17)

| # | Decision | Not chosen |
| --- | --- | --- |
| D1 | **The skill lives in both plugins**: `factory/plugin/skills/frontend-design/` and `template-projects/.claude/skills/frontend-design/` (an `aspire-starter` skill), each with its `LICENSE.txt`. | Factory plugin only; template plugin only |
| D1b | **The factory copy is canonical in ideation** (the idea session and the prototype session use `/factory:frontend-design`). **From the build on, the template copy is canonical** (builder and ui-reviewer use `/aspire-starter:frontend-design`, beside `DESIGN.md`). A factory unit test fails when the two `SKILL.md` files differ. | Template canonical throughout; no guard |
| D2 | **A Prototype stage after the brief.** An idea whose brief says `Prototype: yes` goes, once the brief is confirmed, to a new **Prototype** column; the human approves the prototype there, and only then does the spec-writer write the specs, citing it. Specs are written once, against the approved UI. | After specs (per spec); a factory job of its own |
| D3 | **A prototype is self-contained HTML/CSS/JS with fake data, in the idea's state** (beside the brief: `.factory-runs` locally, Blob in the cloud). The dashboard serves it in a sandboxed frame on the idea. No repo, build, preview or Azure, so it works for a New repo before any app exists. | React on a prototype branch; a claude.ai artifact |
| D4 | **The grill decides, as a brief line**: `- Prototype: yes - <why>` or `- Prototype: no - <why>`, and `submit` refuses a brief without it (as `- Home:` and `- Events:`). The human confirms or overrules it with the brief. Rule of thumb: yes for a New repo with a UI, a new screen or archetype, or a non-obvious flow; no for API-only work, a change to existing UI, or a standard list/detail. | Always for any new route; a checkbox the human ticks |
| D5 | **The prototype session continues the idea session's chat**: turns run `claude -p` on the run mode, load the frontend-design skill, and call new idea tools (`write_prototype`, `submit_prototype`). The screens refresh beside the chat; the human asks for changes, then approves, which hands over to the spec-writer. | A headless pass with rework notes; a separate session that cannot see the grill |
| D6 | **The direction may change tokens, type and layout, not the system.** It sets token values (palette, radius, shadow, motion), typefaces and type scale, and composition inside the archetypes. Token names, the shared components and the dashboard / list / modal-detail archetypes (`DESIGN.md` §2-4) stay. The build writes the values into the target's token stylesheet and records the direction in its `docs/DESIGN.md`, re-measuring AA contrast (§3). | Anything for a new app; tokens only |
| D7 | **A `- Design:` spec line**, written by the spec-writer: `- Design: prototype I-NNN` (build to the approved prototype; its files are copied into the job folder) or `- Design: new` (new UI without a prototype: the builder loads `/aspire-starter:frontend-design`, within D6). No line: the existing `DESIGN.md` applies and no skill is needed. The builder writes a `## Design` section in `build.md`. | Detected from the diff; the builder's judgment |
| D8 | **The ui-reviewer blocks on both**: `CHANGES` when a spec with a `- Design:` line has a `build.md` with no `## Design` section naming the prototype or the direction, or when the new screens leave the prototype (a missing screen or archetype, tokens not taken over). Small visual differences are Notes. | Blocking on `build.md` only; Notes first |
| D10 | **A New repo prototypes in its repo session** (found writing the contract): PRODUCT.md carries the `- Prototype:` line; after the product is confirmed the session goes on to the prototype while the bootstrap builds, and the approved prototype is the app's direction its first feature's specs cite (`- Design: prototype I-<repo idea>`). | In the first feature session; before the scaffold |
| D11 | **Task first** (Kurt, after reading the skill): these are line-of-business apps, so fewer clicks and an obvious next step outrank setting a tone, and a useless Home is worse than a plain one. No hero, no aesthetic risk that hides an action or adds a step, and the memorable thing is the primary task. The upstream skill stays unchanged (D9); template-projects `DESIGN.md` §9 says so and wins where they disagree, and the idea session's prompt puts the rule ahead of the skill. | Editing the skill's text; leaving the skill's hero guidance in force |
| D9 | **Track upstream.** Both copies are refreshed from `anthropics/skills` at each republish (the `republish` skill), so the D1b test keeps them equal. Assumed, not grilled: `skills-lock.json` is committed as the record of what was pulled, and `.agents/` is gitignored. | Pinned and refreshed by hand |

## Scope

- **Contract first:** the Prototype column and its transitions (brief confirmed with `Prototype: yes` -> Prototype
  -> specs), the idea's prototype files in the state layout, the `- Prototype:` brief line and its refusal, the
  `- Design:` spec line, `build.md`'s `## Design` section, "Agents" (builder reads, ui-reviewer checks), the new idea
  tools.
- **Template half (template-projects, its own PR first):** the skill under `.claude/skills/frontend-design` and in the
  plugin manifest; `DESIGN.md` gets a section on recording an app's direction (D6) and on the `- Design:` line.
- **Factory half:** the vendored factory copy and the D1b test; grill and brief rule (D4); prototype tools, turns and
  state on both stores (D3, D5); the dashboard's Prototype column and frame; the spec-writer's `- Design:` line (D7);
  builder and ui-reviewer (D7, D8); the republish refresh (D9).

## Done when

- A New repo idea with a UI on the local board: the brief says `Prototype: yes`; the prototype session produces
  screens in the dashboard; Kurt approves them; the specs carry `- Design: prototype I-NNN`; the first feature's
  `build.md` has `## Design` and the target's `docs/DESIGN.md` carries the direction; a later feature on the same app
  follows that file without a `- Design:` line.
- A job whose spec says `- Design: new` and whose build skips the skill gets `CHANGES` from the ui-reviewer (seen
  red, then green).
- A brief without a `- Prototype:` line is refused (unit test, red then green).
- Unit tests for the brief, spec and `build.md` parsing and the D1b copy check; the suites green locally, counts in
  the PR.
