# 41: A canary only when it can tell us something

**Status:** grilled and built 2026-12-24 (C1-C8), not pushed; the proof on the local board is left. **Branch:** `feature/41-canary-when-needed`, on top of
`feature/40-idea-and-job-windows`. **Depends on:** the board of 37 and 39 (PR #67) and the windows built so far.

## Why

J-068 waited 24 minutes in Canary before it built (2026-12-24): a canary of about 13 minutes, run twice because the computer
restarted during the first. Nothing the canary tests had changed in a way that mattered: the only template change since the last pass
was application code (template-projects PR #31).

- **It asks too early.** The gate is before Building, though nothing deploys until after the reviews, and every deployable
  job proves itself on its own preview before Ready for review.
- **It asks too often.** Its fingerprint hashes the template pack's `.nupkg` file, so any template change counts, and so does
  rebuilding the pack with nothing changed (a zip holds its build times). Of the last 14 merges to template-projects,
  8 touched no infrastructure.
- **It finds little now.** Of the last 10 canaries, 9 passed, and the failure was a tool missing on GitHub's runner. The early ones earned
  their cost: each of the first 8 failed.
- **It cannot answer the question a new resource raises.** It deploys one fixed scaffold (Postgres, React, sign-in), so a job
  that adds Service Bus is not proven by it.

## Decisions (Kurt, 2026-12-24)

| # | Decision | Not chosen |
| --- | --- | --- |
| C1 | **Decided just before a job's deploy,** after its reviews. Building always starts at once. | Before building, from the spec; beside the build |
| C2 | **A job that adds a resource is proven by its own preview.** That alone starts no canary. | A canary scaffolded with that resource |
| C3 | **A new app's first deploy runs a canary first, only when the templates' infrastructure has changed since the last pass.** | Never; always |
| C4 | **A change to the factory's deploy code is proven by the next job's preview.** | A canary before the next deploy; one at each republish |
| C5 | **An existing app that takes newer template infrastructure is proven by its own preview.** So C3 is the only canary that runs before a deploy. | A canary first, as for a new app |
| C6 | **A failed preview that may be the factory's fault runs a canary before the agent tries again.** The canary fails too: the job stops as a factory problem, with no attempt used. It passes: the job goes on as today. | Stop and ask; use up the attempts |
| C7 | **No Canary column.** The card stays in Building with a Canary chip, its progress and why it runs. | The column, moved to after Building |
| C8 | **Built now, in its own PR,** ahead of the rest of 40. | After 40 |

## How

**What counts as the templates' infrastructure.** The pack's entries by content, never the `.nupkg` file itself: everything under `IaC/`,
`.github/workflows/` and `.github/scripts/`, and each `Dockerfile`; not Markdown, not tests (`*.tftest.hcl`, `*.test.sh`).
The canary records three hashes: `infra` (these), `templates` (every entry's content) and `deploy` (the factory's deploy code, as today).

**Is it the app's first deploy?** The target's `deploy.yml` has no successful run on GitHub. That needs no new state, and both
boards see the same answer.

**Before the deploy (C3).** `factory deploy`, on a first deploy whose `infra` differs from the last pass's, runs the
canary, then the attempt. A canary that fails blocks the job with flag `canary-failed` and the canary's error; no attempt is
used, and **Retry deploy** tries again.

**After a failed attempt (C6).** It may be the factory's fault when, since the last successful deploy or canary:
- the deploy code changed; or
- the templates changed, and this job uses them: it is the app's first deploy, or the job's diff touches `IaC/` or `.github/`.

Then the canary runs. If it fails, the attempt is given back and the job is blocked `canary-failed`. If it passes, the attempt counts and
the devops agent carries on. A successful job deploy records the deploy code as proven; a canary pass records all three hashes.

**One canary at a time.** A second job that needs one while it runs waits for that result. A canary whose process died
(a restart, as canary 61's) is run again by the resumed deploy, with no attempt counted.

**What goes.** The gate in `next`, and moving jobs to `canary`. The stage stays readable, so a job left in it by an older version is taken as an
approved one. `next -NeedsCanary` stays for one case: **Run canary** on the cloud board, which has to run in the runner.

**What stays.** `factory canary` by hand, `-Full` after changing template IaC, the banner, **Run canary**, the teardown.

## What it costs us

A template bug outside the infrastructure is now found by a real job, after its build is paid for. C6 limits that to one failed
deploy and a canary, instead of up to five attempts with an agent working on an app that is not broken.

The follow-up "Gate by input group" in [22](22-canary-visibility.md) is done by this.

## Done when

- A job on an existing app builds and deploys with no canary, whatever changed in the templates or the factory.
- Rebuilding the pack with no change, or changing only template application code, starts no canary.
- A new app's first deploy runs one when the infrastructure changed, and none when it did not.
- A failed deploy after a deploy-code change runs a canary; each result (pass, fail) does what C6 says.
- The board has no Canary column; a card shows the canary it waits for, in Building.
- The contract says all of this first; each test is seen red, then green; both suites and Playwright pass.
- Proven on the local board: one job on an existing app with changed templates goes to Ready for review with no canary.
