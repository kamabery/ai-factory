# 46: Problems are tracked one by one until they are fixed

**Status:** drafted 2026-12-29, not grilled. **Branch:** `feature/46-issues-tracked-until-fixed`. **Depends on:** 44 (its findings in template code are
one source). **Order:** right after 44, before 33 (Kurt, 2026-12-29).

## Why

Kurt, 2026-12-29, on a new app's first job: "we don't want to analyze all the code, but we do want to track issues with build or deploy so they can
be addressed. we also want to track template bugs."

The factory already writes most of them down. What is missing is what happens next, on the local board that day:

- **49 lessons, all `open`,** holding 172 template gaps (a gap that a report and the evaluation both name counts twice). No `lesson-mark` was ever used.
- **A lesson has one status for all its items.** J-070's missing `depends_on` for the image pull is fixed in template-projects; J-067's
  `Trust Server Certificate=true` is not. The board shows both lessons as open.
- **Factory problems are tracked nowhere.** About 170 bullets under `## Factory lessons` stay in the evaluations' text. Only `## Template lessons`
  becomes a lesson.
- **A first job never deploys,** so a template's deploy defects show on the app's first feature (J-062 recorded 18 gaps, J-068 16).

## Proposed

1. **An Issues tab replaces Lessons.** One entry per problem: a kind (**template**, **factory**, or **outside**, such as GitHub, Azure or Docker), what
   happens, its cause, why it matters, where the fix belongs, and every job that hit it.
2. **Where entries come from:** failed builds, gates, deploys and canaries; the reports' `## Template gaps`; an evaluation's template and
   factory lessons; and 44's findings in template-sourced code.
3. **A repeat adds its job to the entry that is there,** so what happens most rises to the top. The evaluator is given the open entries and names the
   one it matches; with no match it is a new entry.
4. **Statuses:** open, being fixed, fixed (with its PR), dismissed (with a reason). A fixed one that comes back reopens.
5. **Propose template fix** stays, now on the chosen entries, and something like it for factory entries, which a human session fixes.
6. **The old lessons and the evaluations' factory lessons are sorted once,** each checked against today's code, so the list starts true.

Every change goes through the `factory` CLI and leaves an event. `purge` never touches the entries.

## Questions for the grill

1. Who decides that two reports are the same problem: the evaluator, a rule, or a human?
2. Does a failed deploy or gate make an entry at once, or only after the evaluation has judged its cause?
3. Who marks one fixed: a human, or the factory when a PR that names it merges?
4. Is an `outside` problem worth an entry the first time, or only when it repeats?
5. Does the one-time sort run as an agent pass, and what may it cost?
6. Does the tab need prototypes to pick from, as 37 did?

## Done when

- The contract describes the entry, its statuses and the commands, before any code.
- Tests, red then green: one status per problem; a repeat adds a job and not an entry; a fixed one reopens; every source makes an entry of the
  right kind.
- The old lessons are sorted, and a spot check of the ones marked fixed holds against template-projects `main`.
- Proven live on the local board: a new app's first job and first deploy leave their problems on the tab, and one is taken from open to fixed.
