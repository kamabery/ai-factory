# 36: The factory writes a job's eval when it moves to Done

**Status:** done 2026-12-23 on the local board (drafted 2026-12-15, grilled and built 2026-12-23, proven on J-066), merged in PR #66. **Branch:** `feature/36-eval-on-done`.
**Depends on:** nothing (run order only). Proven on the local board first, then the cloud board (README, "Both boards
at the end").

## Why

An eval records how well the factory handled a job: spec fit, acceptance criteria, what the reviewers caught, cost and
time. Today a Claude Code session writes it, when one happens to be open. A job finished without a session gets none,
and **Clear** keeps any finished job with no eval. On 2026-12-15 five done jobs, some from October, could not be cleared
for that reason. Kurt asked for the factory to do the eval itself when a ticket moves to Done.

This reverses a rule in the contract ("Evaluations"): an eval is written by a human session, "never by a `/factory`
agent".

## Decisions (Kurt, 2026-12-23)

| | Question | Decision |
| --- | --- | --- |
| D1 | Which jobs | Done only, whether merged by a drag or on GitHub. No back-dating. Clear no longer needs an evaluation for a discarded job. |
| D2 | Who judges | A new `evaluator` agent on Opus with Read, Grep, Glob and Write only. It does not run the product: the preview goes at the merge. |
| D3 | What it reads | The job folder, the idea's folder, the job's facts and events, and the merged diff, saved before the clone goes. |
| D4 | Where it runs | The runner's queue, after approved jobs, in a slot. An approval may wait for one evaluation. |
| D5 | When it fails | One retry, then `eval failed`. Pending and running block Clear; failed does not. A usage limit leaves it pending. |
| D6 | Cost | At most $5 per run (`--max-budget-usd`), shown apart from the job's cost. `FACTORY_EVALS=off` turns it off. |
| D7 | Trust | Each evaluation says `by: factory` or `by: session`. No agent writes the Human feedback. |
| D8 | Template lessons | Recorded automatically unless the section says "None". They stay proposals. |
| D9 | Existing evaluations | A session can replace the factory's. The factory never replaces one. |
| D10 | Both boards | Designed and unit tested here; 35's cloud proof job proves it live. |

D2 rests on J-065: both gaps its session evaluation found (the header at 390px, "Clear completed" never used on real todos)
were already written in the UI review and the approver's decision. So the evaluator's first task is the checks that somebody
raised and nobody made. It will miss what only using the product shows.

## Done when

1. On a scratch board without the existing evaluations, the evaluator judges J-064 and J-065, and its J-065 evaluation
   reports both gaps above.
2. One real job merged on the local board gets its evaluation with no session involved, and Clear then removes it.
3. Tests, each seen red first, cover the GitHub merge, the retry, the usage limit, the off switch and "never replaces";
   every suite is green.

## How it is built

The contract has it in full ("The factory's evaluation"). `CompleteMerge`, which both merges go through, saves
`merged.diff` and marks the job; `next -Eval` and `eval-mark` hold the state; `RunnerLoop` runs the pass.

## Progress

- **2026-12-23:** built on `feature/36-eval-on-done`. .NET: 1970 unit, 277 integration + 1 skipped, coverage gates ok. Vitest
  green. Playwright 60 of 61: the platform chip test timed out while the suites and an evaluation ran together, and passed
  3 of 3 alone.
- **Done when 1, met (2026-12-23).** The real runner and evaluator on a scratch board without the old evaluations: J-064 $0.53 in
  64 s, J-065 $0.81 in 85 s, both `good`, as the session rated them. J-065's names both gaps, and more that hold up: the SRE report
  cites a test that does not exist, and J-064's says the page made no API call when its telemetry log shows one.
- **Done when 2, met (2026-12-23).** J-066 on the live local board: Kurt dragged it to Done at 16:48:46Z, the runner started its
  evaluation at 16:49:05Z and recorded it at 16:50:27Z ($0.73, `good`, `by: factory`), with no session involved. It saved a
  template lesson (the browser telemetry relay lacks `[AllowAnonymous]`), confirmed in `template-projects`. Kurt's Clear then
  removed J-066 and the eight older jobs, and kept every evaluation.
- **Fixed after the proof (2026-12-23):** the Lessons tab said `no template gaps` for a lesson that came only from an
  evaluation; `lesson` now counts those too. J-066's own lesson keeps the old count, since the job was already cleared.
