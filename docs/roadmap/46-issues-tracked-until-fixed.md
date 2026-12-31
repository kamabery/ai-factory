# 46: Problems are tracked one by one until they are fixed

**Status:** drafted and grilled 2026-12-29 (I1 to I11); the prototype approved the same day; built and reviewed, not merged. Not yet run for real: the issue-fixer agent and the sort of the old lessons. **Branch:** `feature/46-issues-tracked-until-fixed`. **Depends on:** 44 (its findings in template code are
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
4. **Statuses:** open, to approve (a fix is proposed), being fixed, fixed (with its PR), dismissed (with a reason). A fixed one that comes back reopens.
5. **Propose template fix** stays, now on the chosen entries, and something like it for factory entries, which a human session fixes.
6. **The old lessons and the evaluations' factory lessons are sorted once,** each checked against today's code, so the list starts true.

Every change goes through the `factory` CLI and leaves an event. `purge` never touches the entries.

## Words (Kurt, 2026-12-29)

- **Bug:** found while the job is in flight, before its merge. The factory's rounds fix it, or the person sends the job back with Rework.
- **Issue:** found after the feature was merged. It goes on the Issues tab.

## Decisions (grilled 2026-12-29)

| # | Decision |
| --- | --- |
| I1 | **The evaluation decides that two reports are the same problem.** It gets the open entries and names the match, or adds a new one. The person can join entries on the tab. |
| I2 | **An entry is made after the evaluation,** which knows the cause, so a job's own bugs stay off the list. A discarded job is evaluated too, which it is not today. |
| I3 | **Fixed when a PR that names the entry merges** (`Fixes ISS-n`), or by hand. A later job that hits it reopens it. |
| I4 | **An outside problem gets an entry the first time,** listed below the others, so that a repeat is noticed. |
| I5 | **The old lessons are sorted once,** factory notes included: one agent run, at most $10, each checked against today's code. The person sees the result first, and nothing is added before a yes. |
| I6 | **A template entry gets a short proposed fix, and nothing starts before the person approves it** (Kurt, 2026-12-29, on the prototype): what would change, its tests and its size, with Approve fix, Ask for changes and Not now. Approving queues the job. **A factory entry copies a prompt** for a human session, since no job may change what judges it. |
| I7 | **The menu counts open template and factory problems that hit two or more jobs,** which are listed first, and every proposal that waits for approval. **Changed 2026-12-30:** the menu shows the Open tab's number, all open ones, because two numbers that did not match looked like a fault. |
| I8 | **The tab is built to a clickable prototype** (`D:\code\Scratchpad\spec-46\issues-tab.html`), approved 2026-12-29. |
| I9 | **The person adds issues too:** on the template, the factory, one app, or "not sure", with **Add issue** or a tick under Human feedback. Theirs count at once, and an evaluation never rewrites their words. |
| I10 | **An issue in an app needs no job number.** The proposal reads the app and its history, and says the cause, the job that brought it in when the history shows one, and whether it came from the templates, which adds a template issue. When it cannot find the cause it asks, and proposes no guess. |
| I11 | **A job on the templates repo has no preview** (found while building): it has `IaC/` and no deploy workflow of its own. A fix that belongs in `.claude/` is one no job may make, so its proposal says a person has to. |
| I12 | **A factory entry gets a proposal too, and a proposal may suggest closing the entry** (Kurt, 2026-12-30, on the first real one). A factory fix is still made by a human session, whose prompt then holds the proposal. "Looks fixed already" and "Not a problem to fix" come with what shows it, and only the person's click closes it. An outside entry still gets none. |
| I13 | **While a job builds the fix, only the job closes the entry** (Kurt, 2026-12-30, on ISS-2): its merge marks it fixed. Mark fixed and Dismiss are gone meanwhile, and **Abort fix**, once the job has stopped or is ready, discards the job and opens the entry again. |
| I14 | **A proposed fix says what it adds to a hosted app's monthly bill** (Kurt, 2026-12-30, on ISS-34): "Nothing", or the resource that makes it cost more. The fixer cannot look up a price, so it names no amount the repo does not state. |
| I15 | **An entry being worked on is on In progress** (Kurt, 2026-12-30, on ISS-36, whose proposal was being rewritten: "it looked like it just disappeared"): one whose proposal is being written, and one a job is fixing. The page follows the unfolded entry when it moves. |
| I16 | **What an evaluation finds is off the board until three jobs have met it** (Kurt, 2026-12-30: three fix jobs had closed 3 entries and added 9). The factory keeps it and matches against it; it has no tab of its own. Serious ones show at once, with why: security holes met once (ISS-34 to 36) would never have been seen. So do the person's own, and any that is open again after it was closed or worked on. |
| I17 | **A proposal that waits for the person alerts them as a job does** (Kurt, 2026-12-31): it is in the app badge's number and shows a Windows notification, and so does a brief. The page of a local board keeps reading while it is minimised or covered, and a deployed one does not, since that would keep it awake and billing; until then no notification, a job's included, came while it was. |

## Done when

- The contract describes the entry, its statuses and the commands, before any code.
- Tests, red then green: one status per problem; a repeat adds a job and not an entry; a fixed one reopens; every source makes an entry of the
  right kind.
- The old lessons are sorted, and a spot check of the ones marked fixed holds against template-projects `main`.
- Proven live on the local board: a new app's first job and first deploy leave their problems on the tab, and one is taken from open to fixed.
