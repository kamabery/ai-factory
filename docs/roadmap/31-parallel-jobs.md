# 31: More than one job building at a time

**Status:** roadmap item, drafted 2026-12-08, grilled 2026-12-22 (D1-D6, P1-P6); built, and proven on the local board 2026-12-22 (J-064 and J-065), merged in PR #65. Cloud board parallelism (P2) is a later part. **Branch:** `feature/31-parallel-jobs`.
**Depends on:** 30 (run order only). Proven on the local board first, then the cloud board (README, "Both boards at
the end").

## Why

The runner drains Approved one job at a time (contract, "Runner"), and an Approved card says `waiting: J-NNN is
building` until the job in Building leaves it. Building covers the whole run: build, the four reviewers, the preview
deploy, the SRE check and the approver. So a job whose preview is redeploying holds every other target's work too.
Kurt saw it on 2026-12-08: flagboard's J-052 (Flag grid) waited while J-051's round 2 preview redeployed, and asked for
parallel builds after 30.

Each job already builds in its own clone (`<work>\jobs\<id>`), so the code does not collide. What one at a time
protects today is everything the jobs share, and the grill has to settle each.

## Decided (Kurt, 2026-12-22)

- **D1. Who it is for.** Enterprise subscriptions and cloud mode; it is a demo of both. Kurt will not run parallel jobs on
  his own subscription, so the default stays one at a time.
- **D2. Same target runs in parallel.** Two jobs on one repo may build side by side. The second is not held.
- **D3. Re-check before merge.** When main has moved since a job's gate, `merge` first merges the new main into the job's
  branch and reruns the gate on the result. A conflict or a red gate sends the job back for rework. Today `merge` gates
  only the job's own branch, so two changes that merge cleanly as text can land without being tested together.
- **D4. The proof.** Two small changes to `kamabery/tagtodo`, in parallel, on the local board with `FACTORY_MODE=cloud`
  (Foundry), then back to `local`. No fresh repo and nothing that needs a canary run. The cloud board's proof waits for
  the deferred cloud release.
- **D5. Foundry quota.** Measure at the Opus deployment's present capacity (40). If a rate limit stops a job, show the
  numbers and ask before raising it with Terraform.
- **D6. The two changes.** An open-todo count above the list ("3 open"), and a "Clear completed" button that deletes the
  checked-off todos. Neither needs a migration; both touch the todo page, so the second merge exercises D3.
  **Correction, 2026-12-22:** tagtodo already shows "N open" (`Pages/Todos.razor`), so the first change needs replacing.
  Replaced by an overdue count beside it ("3 open, 1 overdue"), confirmed by Kurt.

## Also decided (Kurt, 2026-12-22)

- **P1. Limit.** `FACTORY_MAX_JOBS`, per board, default 1. The proof runs at 2.
- **P2. Runner.** One runner process with N slots, keeping `runner.lock` and its one PID, so the watchdog and `host stop`
  keep working as they do. The deployed cloud runner (one job per execution, one execution at a time) is a later part.
- **P3. Rate limits.** When a job is flagged `usage-limit`, nothing new starts; jobs already running finish or are flagged
  themselves. Each flagged job is resumed on its own.
- **P4. Canary.** One at a time. Running jobs go on, and no deployable job starts until it passes.
- **P5. The board.** An Approved card waits for a free slot, naming the jobs that hold them. At a limit of 1 the text is
  what it is today.
- **P6. Done when.** Both D4 jobs are in Building at the same time and both reach Ready for review; the first merges, and
  the second is re-checked on the new main before it merges; with the limit at 1 nothing else changes.

## Known risks

- tagtodo's AppHost pins the API's port and Keycloak's 8080. Its gate does not start the AppHost, uses no Docker and no
  fixed port, and no agent is told to run the AppHost; an agent that does so on its own could still collide.
- Two jobs that each add an EF migration conflict in the model snapshot. The proof's two changes add none.
- Changing a canary input makes the current pass stale, and the proof would then need a canary first.

## Order

Contract first ("Runner", the Approved card's wait rules, `next`, "Gate and merge"), then each test seen red, then the
code: queue, runner, merge re-check, board. Then the live proof.

## Measured (2026-12-22, 16 logical cores, 32 GB)

J-063's three gate lines on two clones of tagtodo, a full build each time, 433 tests passing in every run: 49 s for one
gate alone, 60 s each for two at once. About 7 GB of memory was free afterwards. Two `claude` processes were not part of it.

## Built (2026-12-22)

- `MaxJobs` (`FACTORY_MAX_JOBS`), `Queue`, `next` and `set-stage`; `RunnerLoop` with slots; the shared `runner.log`,
  settings file and console code page made safe for two jobs.
- `merge`'s re-check, proven on real git: three tests fail with it switched off.
- The Approved card's text, and `maxJobs` in `GET /api/ideate/config`.
- Suites: unit 1933, integration 275 + 1 skipped, Playwright 61, Vitest and the coverage gates green.
- Not built: parallel executions on the deployed cloud board (P2).

## Proven (2026-12-22, local board on Foundry, limit 2)

- J-064 (overdue count) and J-065 (Clear completed) were taken 4 s apart, were in Building together, and both reached
  Ready for review in round 1: about 31 and 32 minutes, $2.57 and $3.20, 33 minutes for the pair.
- D5: no rate-limit retries in either job's log at capacity 40, so it was not raised. Two small jobs only.
- D3: J-064 merged first. `merge` brought the new main into J-065 and reran its gate on the two together (459 tests).
  J-065 then merged, and main's tree is the one that was gated.
- **Found by the proof:** GitHub answered 405 to J-065's first merge, asked seconds after the re-check's push, and the
  job was flagged `merge-blocked`. `merge` now waits up to 60 s while the PR's `mergeable` is null, then asks once more.
- **Still open:** that wait has only been seen in unit tests. J-065's second drag came after GitHub had its answer. The
  next merge that needs a re-check is its first live use.
- Also fixed: an idea with specs to approve opened on an empty brief; it now opens on the spec, with Approve first.
- Suites after these fixes: unit 1938, integration 275 + 1 skipped, Vitest 186, Playwright 61, coverage gates green.
