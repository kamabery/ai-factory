# 43: Fewer reworks: problems found early, and together

**Status:** drafted 2026-12-24, not grilled. **Branch:** none yet. **Depends on:** 30 (the prototype and the UI review), 38 (the preview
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

## Proposed (to grill)

1. **A stop that is not a review does not use the automatic fix.** To decide: count only rounds that were reviewed, or give the job one
   automatic fix again after each human rework. The second also covers J-068's round 3. Either way there must still be a hard limit, so
   a job cannot loop at the subscription's cost.
2. **One rule for differences from the prototype.** The diff's UI review uses the preview review's rule: missing, somewhere else, or
   behaving differently is `CHANGES` unless the spec excuses it. Colours, spacing and sizes that need a picture stay with the preview.
3. **The app is used before the deploy.** The UI reviewer, or the builder, runs it locally with sample data and takes the prototype's
   screens (`factory screens` does this against a preview today), including typing quickly and undoing. To decide: which agent; how it
   starts and stops the app and its containers; the time it adds; what a board without Docker does. This would catch the most and costs
   the most.
4. **A spec with a `- Design:` line always has `docs/DESIGN.md` in Scope: In.** The spec writer adds it, and `submit_specs` refuses a spec
   without it, so an agent's slip cannot bring it back.

Also to decide:

- **A rework carries the open Notes.** The Rework box could offer the last reviews' Notes to tick, so a known difference is not left
  out of the human's note, as both of round 2's were.
- **Smaller specs.** J-068 was one spec for the data model, ownership, history, a new home page and the task dialog. Whether the
  grill should split such a feature, given that each spec then has its own build, reviews and deploy.

1, 2 and 4 are small and could go first, in one PR. 3 is a piece of its own.

## Done when

- Each test is seen red, then green. The contract changes first ("Transitions", "Build checks").
- A job stopped for scope in round 1, then reworked, fixes its first review's findings without a human.
- A difference in placement from the prototype blocks at the diff's UI review.
- A design spec without `docs/DESIGN.md` in Scope is refused when it is submitted.
- Proven live on one job with a prototype. Compare its human stops with J-068's three.
