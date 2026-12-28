# Build: <job-id> — round <n>

Branch: factory/<job-id>
Commits: <sha list>

## Merge from base
<`git merge --no-edit factory/base`: "already up to date", "clean", or each conflicted file and how
both sides were kept.>

## Spec against base
<!-- Only when the orchestrator says the job's base moved (a sibling job merged). Otherwise delete
     this section. The second line must be exactly `Spec holds: yes` or `Spec holds: no`. -->
Spec holds: <yes | no>
<Why, from what the merged job changed. If no: the `Scope +: <glob>, ...` line and the AC wording
the spec needs, for the human to rework with.>

## What changed
<Files and the reason for each.>

## Intent
<!-- What the job still has to be, one line per item: each acceptance criterion, each prototype screen the spec builds, each rework
     note. Carry the list over from the last round's build.md. For an open item, say what was tried in which round and why it missed:
     the human reads this list if the passes run out. -->
- AC1: met: <where it is proven>
- Rework 2, "<note>": open: round 2 tried <x>, which missed because <y>

## Evidence
<!-- Paste command + exit code. Claims without output are not evidence. -->
- `dotnet test <name>.slnx` → exit <code>
- `npm run build` (src/ui/react) → exit <code>

## Design
<!-- Only for a spec with a `- Design:` line (spec 30); otherwise delete this section. -->
- Built to: <prototype I-NNN (the job's prototype/) | a new direction chosen with /aspire-starter:frontend-design>
- Recorded in: docs/DESIGN.md §9 <what it now says: subject, typefaces, palette intent, composition>
- Task first: <how the primary task stays the most visible thing, with no hero and no added click>

## Template gaps
<!-- From round 2 on. Run `F provenance <id>` before you hand on: it prints the files this round
     changed that came from a template (the bootstrap scaffold or an `addon:` commit). Name every one
     here, either as a gap the templates should fix, or as `<path>: job-specific, <why>`. The factory
     refuses to move the job to review while one is unnamed. Round 1: "None". -->
- Symptom / Cause / Fix applied here / Belongs in `template-projects:<path>`
- `<path>`: job-specific, <why this fix belongs to this app only>

## Rework notes addressed
<Only in rounds after 1: each CHANGES item or human rework note, and what was done about it.>
