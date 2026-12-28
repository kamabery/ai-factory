# 45: The factory recovers from a failed deploy that is not the job's fault

**Status:** grilled (R1 to R7 below) and built 2026-12-28, not merged. **Branch:** `feature/45-recover-failed-deploys`; the template half is `fix/user-flow-link-timeout`. **Depends on:** 41 (when a
canary runs), 43 (passes).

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

## Decisions (grilled 2026-12-28)

| | Question | Decision |
| --- | --- | --- |
| R1 | When may the factory tear a preview down and retry without asking? | Only when all four conditions under "To build" hold. The draft's "already exists, and never up" was too loose |
| R2 | Does the failed attempt count towards the five? | Yes. R1 allows one teardown a round, so it costs at most one, and each attempt keeps its own number and log |
| R3 | Run a timed-out canary once more? | Not now. A timeout has failed one canary's deploy (#64) in 63 logs, and with R1 J-070 would not have run it. Reopen if a second one times out |
| R4 | A shorter limit on the user flow step? | 5 minutes, down from 20, in a template-projects PR of its own, now. The step took 5 to 22 s in the 27 good runs read from GitHub |
| R5 | Retry a teardown that meets Entra's 404 at once? | Not now. New apps have the fix (template-projects PR #33), it blocks no job, and `sweep` retries it. Reopen if an app with the new order still hits it |
| R6 | Order | 45, then 44, 33, 35 |
| R7 | A second review of commits made after the reviews? | No. The approver must already read each one, and escalates any that changes application behaviour (`factory/plugin/agents/approver.md`) |

## To build

**In the factory: one teardown before a retry that cannot work.** After a failed attempt, `factory deploy` takes the job's preview down and makes the
next attempt in the same call, when all of these hold:

1. The log has Terraform's own error: `a resource with the ID "..." already exists - to be managed via Terraform this resource needs to be imported
   into the State`. Other "already exists" errors do not count, such as a flag's row (J-051).
2. That ID is in the job's own resource group, `rg-<project>-j<NNN>`.
3. The preview has not been up since its last teardown: `deploy.appliedAt` is empty. `destroy` clears it from now on; today it does not.
4. No automatic teardown has been made in this round. The `deploy` record keeps the round of the last one. Without this, a resource the
   template declares twice would loop.

Then:

- The attempt counts and is logged like any other failure, and a `note` event says what was left behind and that the preview is being taken down.
- No canary runs for it.
- After a fifth attempt nothing is torn down: the job is blocked, as today.
- When the teardown itself fails, the failed attempt is handled as today: a canary if one is due, then the devops agent.

**In template-projects, its own PR:** `create = "5m"` on `msgraph_resource_action.user_flow_link` in `IaC/auth.entra-external.tf`. A canary is
already due before the next new app's first deploy, and covers this too. Apps that exist keep 20 minutes.

## Out of scope

Why canary #64 timed out. It was the first canary with PR #33's order, and one failure proves nothing: the next canary tells. The fixes to
taskgantt itself, which are a job of its own.

## Done when

- A job whose first deploy leaves something behind reaches its preview with no human, in a test against the stubs, seen red first.
- Tests try each condition alone, and nothing is torn down: another "already exists" error, a resource outside the job's group, a preview that was
  up, and a second time in the round.
- A preview that was up, was torn down and is then half-made again is recovered.
- A teardown that fails leaves the attempt to today's handling.
- The contract says all of it, before the code.
- The template's limit is 5 minutes, and a canary has passed with it.
