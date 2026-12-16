# 36: The factory writes a job's eval when it moves to Done

**Status:** roadmap item, drafted 2026-12-15, not grilled, not started. **Branch:** `feature/36-eval-on-done`.
**Depends on:** nothing (run order only). Proven on the local board first, then the cloud board (README, "Both boards
at the end").

## Why

An eval records how well the factory handled a job: spec fit, acceptance criteria, what the reviewers caught, cost and
time. Today a Claude Code session writes it, when one happens to be open. A job finished without a session gets none,
and **Clear** keeps any finished job with no eval. On 2026-12-15 five done jobs, some from October, could not be cleared
for that reason. Kurt asked for the factory to do the eval itself when a ticket moves to Done.

This reverses a rule in the contract ("Evaluations"): an eval is written by a human session, "never by a `/factory`
agent".

## Scope (to settle in the grill)

- **The trigger.** A job reaches `done` through `merge` (a drag) and through `sync-prs` (a merge on GitHub); both should
  start the eval. Discarded jobs: the request names Done only, but Clear skips an unevaluated discarded job too.
- **Who judges.** A new read-only evaluator agent, and on which model. It must not be one of the job's own agents, and
  it writes only its markdown; the `factory eval` command records it, as now.
- **What it reads.** The spec, build report, reviews, decision, gate log, events, cost and the merged diff. `merge`
  deletes the clone, so the diff comes from GitHub, or the eval starts before the clone goes. Whether it may also run
  the built product, as a session can.
- **When it runs.** It must not delay the merge, or hold the next Approved job for long. Where it runs (the runner's
  queue or beside it), what the Done card shows meanwhile, and what **Clear** does with a job whose eval is running.
- **When it fails.** Whether it retries, and whether a failed eval still blocks Clear. `factory purge <id>...` already
  removes a named job without one.
- **Cost.** Every done job gets one more run: a limit per eval, whether it counts in the job's cost, and a switch to
  turn it off.
- **Trust.** The factory would be grading itself. The eval should say who wrote it, and Kurt's **Human feedback** stays
  separate and is never written by an agent.
- **Lessons.** Whether the eval's "Template lessons" section is recorded with `factory lesson`, which a session does by
  hand today.
- **Both boards (Kurt, 2026-12-16).** Designed for both from the start; the cloud half is proven by 35's cloud proof job. A cloud
  eval has to run in Azure, since a person's machine cannot write that board's state. The cloud dashboard scales to zero and
  takes a detached command with it, so there the eval runs in a runner job execution, not beside the dashboard. A PR
  merged on GitHub lands in Done only when the dashboard is next opened, so that is when its eval starts.
- **Existing evals. Whether a session can still replace the factory's eval (`factory eval` again does that now).
- **Contract first:** "Evaluations", "Purge", "Agents", "Runner", and the Evaluations tab's empty text.
