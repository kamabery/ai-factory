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

## Factory lessons
- What to change in the factory (prompts, agents, contract, scripts) so the next run goes better.
  A human Claude Code session makes these; factory jobs never edit `factory/`.

## Checklist
- add `<name>` (this app): what to look for, in one line. Why: the job, the defect, who missed it, and what this would have caught.
- add `<name>` (every app): the same, when it can happen in any app. Why: as above.
- reword `<name>`: the new line. Why: as above.
- remove `<name>`. Why: as above.

## Template lessons
- What to change in `template-projects` (add-ons, IaC, the `aspire-addon` CLI, the `aspire-starter`
  skills) so the next scaffold needs no hand fix; "None." when there is nothing. The factory records this
  section as a lesson; a session does it with `factory lesson <id> -File <this section>`. The dashboard's
  Lessons tab proposes them as a template fix.

The human's own verdict is not written here. It is recorded as Human feedback in the dashboard's
Evaluations tab (`factory feedback`), and a re-eval keeps it.
