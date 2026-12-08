# 31: More than one job building at a time

**Status:** roadmap item, drafted 2026-12-08, not grilled, not started. **Branch:** `feature/31-parallel-jobs`.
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

## Scope (to settle in the grill)

- **How many at once.** A limit (`FACTORY_MAX_JOBS`, default 1, so nothing changes until it is raised), and whether
  it is per board or per target.
- **Same target.** Two jobs on one repo: run them both, or hold the second (`waiting: J-NNN on <owner/name>`)? Each
  round's first step is `git merge factory/base`, so a job started beside another does not see its code; the merge
  order and the gate's clean-tree check still decide what lands.
- **The runner.** One runner with N slots, or N runners, and what replaces `runner.lock` (one PID today). `host
  stop`'s busy check and the dashboard's watchdog follow.
- **Shared things.** The canary (it gates every deployable job; still one at a time), HCP and the preview platform
  (two applies at once on one subscription), the subscription's or Foundry's rate limits (two builders plus up to
  eight reviewers), and App Service F1's free-plan limit per region.
- **The board.** The Approved card's `data-wait` rules (rule 1 changes), the Building column with several cards,
  and `next`'s ordering.
- **Contract first:** "Runner", the Approved card's wait rules, and the `next` rules (Canary).
