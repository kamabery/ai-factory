# 45: The factory recovers from a failed deploy that is not the job's fault

**Status:** drafted 2026-12-28, not grilled. **Branch:** `docs/45-recover-failed-deploys` (the draft). **Depends on:** 41 (when a canary runs),
43 (passes). Everything under "Proposed" is a recommendation to settle in the grill.

## Why

J-070 (2026-12-28) was the live proof of spec 43. Its app work needed nobody, and it still stopped for a human once:

| Time (UTC) | What happened | What it cost |
| --- | --- | --- |
| 16:57 | Attempt 1: the API app was created before its permission to pull images, and failed | Fixed in the template (template-projects PR #35) |
| 17:04 | Attempt 2, with the right fix: "already exists". Attempt 1's half-made app was in Azure and not in the Terraform state | An attempt that could not have worked |
| 17:04 to 17:32 | Canary #64: linking the sign-in app to the user flow hit its 20 minute limit, a step that took 6 s in the job's own deploy | 28 minutes, and the job blocked |
| 18:02 to 18:19 | A human tore the preview down and retried: clean | The stop |
| 20:23 | The teardown after the merge: Entra's known 404. taskgantt has the old order (fixed for new apps in template-projects PR #33) | A failed teardown on the board |

From the first deploy to a working preview took 91 minutes; the clean attempt took 13. None of it was about the app.

## Proposed

**1. Tear down before a retry that cannot work.** When an attempt fails with "already exists" and the job's preview has never been up,
`factory deploy` runs the job's `destroy` before the next attempt, and gives the failed attempt back. No canary runs for it. A preview that was up
is never torn down this way: it may hold what a human is looking at.

**2. One canary timeout is not a verdict.** A canary that fails on a timeout (`context deadline exceeded`, `timed out`) runs once more after its
teardown. Only a second failure blocks the job. Any other failure blocks at once, as today.

**3. A shorter limit on the user flow step.** In the template, `msgraph_resource_action.user_flow_link` may take 20 minutes. It took 6 s and 22 s in
J-070. The longest good run in the logs we still have decides the new limit.

**4. A teardown that meets Entra's 404 is tried again by itself.** `sweep` already retries a failed teardown, when the runner drains or the
server starts. Proposed: for this error only, retry at once, one time, before the board says it failed.

## Not proposed: a second review of late commits

J-070's evaluation asked for commits made after the reviews to go back to a reviewer. The approver must already read each one, and escalates any that
changes application behaviour (`factory/plugin/agents/approver.md`). It did so for J-070's four lines of Terraform. Proposed: leave it.

## To settle in the grill

1. Is "already exists, and never up" narrow enough to delete without asking?
2. Does the torn-down attempt count towards the five?
3. A second canary costs about 12 minutes, up to 28 if it hangs again. Worth it before a human is asked?
4. Is 3 a template PR of its own, now, rather than part of this spec?
5. Is 4 worth building, if new apps no longer meet the 404? Existing apps do until their `IaC/` is changed.
6. Order: proposed before 44, since each failed deploy costs a stop.

## Out of scope

Why canary #64 timed out. It was the first canary with PR #33's order, and one failure proves nothing: the next canary tells. The fixes to
taskgantt itself, which are a job of its own.

## Done when

- A job whose first deploy leaves something behind reaches its preview with no human, in a test against the stubs, seen red first.
- A canary that times out once and then passes blocks no job; one that fails twice, or fails for another reason, does.
- A preview that was up is never torn down by a retry, with a test that tries.
- The contract says all of it, before the code.
