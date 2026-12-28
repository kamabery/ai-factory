# 43: Fewer reworks: problems found early, and together

**Status:** grilled 2026-12-24. Part 1 merged 2026-12-28 (PR #71), on the board; part 2 merged 2026-12-28 (PR #72), on the board. Proven on J-070 (2026-12-28): one local finding, fixed with no human; its one stop was the deploy, see [45](45-recover-failed-deploys.md). **Branch:** `feature/43-app-before-deploy`. **Depends on:** 30 (the prototype and the UI review), 38 (the preview
review).

## Why

Kurt, 2026-12-24, on J-068 (taskgantt, "Tasks and My tasks"): "why is this required so much rework what is happening?"

It stopped for him three times, each time for something the factory could have caught or fixed earlier:

| Round | Stopped by | Could have been avoided |
| --- | --- | --- |
| 1 | `out-of-scope`: the build edited `docs/DESIGN.md` | Yes. `builder.md` tells it to record the design in §9 of that file, and the spec's Scope did not list it |
| 2 | `max-rounds`: a restored task cannot be opened (UX review, from the code) | The bug was in round 1's code, but round 1 was never reviewed, so its automatic fix was never used |
| 3 | `max-rounds`: the preview differs from the prototype in two places, and quick-add loses what is typed while a save runs | The two differences were Notes in round 2's UI review. The bug shows only when the app is used, and nobody uses it before the deploy |

Two rules cause most of it:

- **The round limit counts every round.** `CHANGES` sends a job back by itself only when `round < 2`. A scope stop uses up round 1, and
  after a human's rework the job is always past the limit, so each later finding stops for a human again.
- **The two UI reviews disagree.** On the diff, "smaller visual differences from the prototype are Notes". On the preview, a thing that
  "is somewhere else" is `CHANGES`, and only the spec can excuse it. The same difference passes first and blocks after a deploy.

## Decided (Kurt, 2026-12-24)

The draft proposed one automatic fix after each human step. Kurt wanted a loop instead: "working towards an intent, if the loop fails five
times then we surface for rework".

- **L1. The loop.** A job works towards its intent: the acceptance criteria, the prototype's screens, the rework notes. Anything the builder
  can fix starts the next pass by itself: review findings, a path out of scope, a red gate, a deploy its change broke, missing evidence, a
  build it could not finish. Azure, GitHub and usage-limit faults use no pass.
- **L2. What stops it early.** Only what Kurt alone can decide, "and it needs to be clear what I'm deciding": one question, the options with
  what each leads to, and a recommendation. The CLI refuses a stop without them.
- **L3. A finding that comes back** does not stop it. It keeps going to the count, and the builder has to say why its last fix missed.
- **L4. A rework** gives all the passes again.
- **L5. The count is a setting**, `FACTORY_MAX_PASSES`, 5 unless set. The first build is pass 1.
- **P. One rule for the prototype.** The diff's UI review blocks on what the preview's would: missing, somewhere else, or behaving
  differently. Colours, spacing and sizes that need a picture stay with the preview.
- **D. `docs/DESIGN.md`** is in Scope for every spec with a `- Design:` line; `submit_specs` refuses one without it.
- **N. Open notes** from the last reviews are listed in the Rework box, ticked. Reviewers keep what they found right under `## Checked`.
- **G. Gate lines** are checked when the session submits a spec, not first at Approve (J-069's `\"`, found while this was built).
- **A. The app is used before the deploy.** The UI reviewer runs it locally, only for a job with new screens; a board without Docker skips it
  and says so. Part 2, its own PR.

Built with part 2 as well: the template gaps check runs on the rounds the loop starts by itself, and `check telemetry -Read .` reads `/` (J-069).

Not answered: whether the grill should suggest splitting a spec that has both a data model change and more than one new screen.

A price to know: J-068's later passes took about 45 minutes and $4 to $5 each, so five can reach four hours and $30.

## Done when

- Each test is seen red, then green. The contract changes first ("Passes", "A decision for the human").
- Proven live on one job with a prototype: a pass that fails starts the next one with no human. Compare its human stops with J-068's three.
- Part 2: a job with new screens is used locally before its first deploy.

## Part 2, tried on taskgantt (2026-12-28)

`screens <id> -Local` on a clone of taskgantt, with a board of its own: about 2 min 20 s with everything downloaded, 3 min 40 s from cold. That is
what each round of a job with new screens gets longer by, before the agent's own reading. The tries found what the tests could not:

- A picture taken while a save still ran showed a spinner and none of what was added. The script now waits for the page's requests.
- `aspire stop` on Windows leaves the app's containers up until the next `aspire start`. The command removes its own.
- A compile error in the API was known after 20 seconds, and the wait ran its whole 8 minutes and then printed a stack trace. A failed
  resource now ends the wait, with its own log.
- The flag store's emulator took 5 minutes to count as healthy in one start. It now starts only for a feature behind a flag.
- The template's AppHost always read the `dev` flags, where a new flag is off, so a flagged feature would look missing. It now takes
  `Flags:Environment` (template-projects, branch `feature/flags-environment`). An app scaffolded before that skips the local look for a flagged feature.
