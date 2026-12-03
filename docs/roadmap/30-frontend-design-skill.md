# 30: New UI through the factory uses the Frontend Design skill

**Status:** roadmap item, drafted 2026-12-03, not grilled, not started. **Branch:** `feature/30-frontend-design`.
**Depends on:** 27 (run order only; nothing it builds is needed). Proven on the local board only (README, "Both boards
at the end").

## Why

Kurt wants every new UI the factory builds to go through the Frontend Design skill (`frontend-design`, from
`anthropics/skills`), so new apps and new pages get a deliberate visual direction instead of the builder's
templated defaults (2026-12-03). Today nothing asks for it: the builder (`factory/plugin/agents/builder.md`) has the
`Skill` tool but is told only about `/aspire-starter:boot-strap-app`, and the ui-reviewer checks tokens and
consistency against the target's `docs/DESIGN.md`, not whether a design was thought through. The skill is installed
in this repo only, untracked (`.agents/skills/frontend-design`, pinned in `skills-lock.json`), so a job's temp clone
of its target cannot load it at all.

## Scope (to settle in the grill)

- **Ship the skill with the factory.** Vendor it into the plugin (`factory/plugin/skills/frontend-design/`, with its
  `LICENSE.txt` and the pinned commit), so every job loads it on both boards (the cloud runner image included).
  Decide what happens to the untracked `.agents/` copy and `skills-lock.json`.
- **Builder uses it for new UI.** `builder.md` loads `frontend-design` before it writes a new page, route, screen or
  app shell (a new app's bootstrap and its first feature included), and records in `build.md` that it did, with the
  direction it chose. Changes to existing UI follow `docs/DESIGN.md` and need no skill.
- **The design direction lives in the target.** For a new app, the skill's direction is written into the target's
  `docs/DESIGN.md` (the tokens the ui-reviewer already enforces), so later jobs stay consistent instead of
  re-designing each page.
- **The judge checks it.** The ui-reviewer returns `CHANGES` when the diff adds new UI and `build.md` does not show
  the skill was used. The skill's text is guidance; the check is the line in `build.md`.
- **Contract first:** "Agents" (builder reads, ui-reviewer checks), and the `build.md` template's new section.

## Open questions for the grill

1. What counts as "new UI": a new route or page, a new component, any `src/ui/**` file the base does not have?
   Detected by the builder's judgment, by the spec-writer marking the spec, or by the diff?
2. Does the spec-writer use the skill too, so a new-app spec (or `PRODUCT.md`) carries the design direction the human
   approves, or is that the builder's call?
3. The skill pushes "distinctive, take aesthetic risk"; the template ships a style guide and shared components.
   Does the skill's direction override the template's look for a new app, or work within its components?
4. Is the ui-reviewer's check blocking (`CHANGES`) or a Note at first?
5. The skill's updates: pinned at a commit and refreshed by hand, or tracked from `anthropics/skills`?

## Done when

- A new-app idea on the local board builds a first feature whose `build.md` names the skill and its direction, and
  whose `docs/DESIGN.md` carries it; a later feature on the same app follows that file without reloading the skill.
- A job that adds a page without the skill gets `CHANGES` from the ui-reviewer (seen red, then green).
- Unit tests for any template or contract parsing that changes; the suites green locally, counts in the PR.
