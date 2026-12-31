Rating: good | mixed | poor

# Eval: J-NNN — <title>

## Gate, cost and time
- Gate result, rounds, cost, duration. Where the time went.

## Verdict
One paragraph: did the factory turn the human's intent into mergeable work, and at what price?

## Spec
- Fit to the brief: what it kept, dropped or decided that the brief left open.
- Size: acceptance criteria count, and whether it should have been split.
- Gate: does the gate prove the headline of the idea, or only what is easy to test?

## Build
- Each acceptance criterion: met, partly met or missed, with the evidence (a test, a file, a command).
- Anything built that the spec did not ask for.

## Reviews
- What each reviewer caught that mattered, and what they missed or raised as noise.
- The approver's decision, and whether it was the right one.

## Checks nobody made
- Each check that a report asked for or said was not made, and that no later step made: which report, and how to make it.
  Say so when nothing used the feature in a running app with real data.

## Issues
<!-- What this job met that is wrong in the templates, in the factory, or outside both. The factory puts them on the Issues tab. "None." when there is nothing. -->
- ISS-NNN: a known one, by its id in eval-facts.json: what happened in this job. A Serious line, as under a new one, may follow it.
- new template: a title that says what goes wrong
  - What: what happens, for someone who has not seen this job.
  - Cause: why, or not known.
  - Belongs: where the fix goes, a file if you can name it.
  - Here: what happened in this job.
  - Serious: only for a hole in security, lost data, a merge that skips the checks, or a new app that cannot build or deploy: which, and how. Else leave the line out.
- new factory: as above, for its prompts, agents, contract or CLI. A human Claude Code session makes these fixes.
- new outside: as above, for GitHub, Azure, Docker and the like.

## Checklist
- add `<name>` (this app): what to look for, in one line. Why: the job, the defect, who missed it, and what this would have caught.
- add `<name>` (every app): the same, when it can happen in any app. Why: as above.
- reword `<name>`: the new line. Why: as above.
- remove `<name>`. Why: as above.

The human's own verdict is not written here. It is recorded as Human feedback in the dashboard's
Evaluations tab (`factory feedback`), and a re-eval keeps it.
