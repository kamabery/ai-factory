# 44: Where and when the factory uses the `/code-review` skill

**Status:** drafted 2026-12-28, not grilled. **Branch:** `feature/44-when-to-use-code-review`. **Depends on:** 43 (the passes and the
local UI review change the same steps). Everything under "Proposed" is a recommendation to settle in the grill.

## Why

Kurt, 2026-12-28, after asking whether the `code-reviewer` agent uses the `/code-review` skill: a spec on "where and when to use" it, which
"may involve a standard list the user expands on".

It does not use it today, and the two do different jobs:

| | `code-reviewer` agent | `/code-review` skill |
| --- | --- | --- |
| Asks | Does the diff meet the spec, with real tests and a green gate? | What bugs are in this diff? |
| Knows | The spec, build.md, the round, its last review | The diff and the repo's `CLAUDE.md` |
| Runs | Every round of every job | Only when someone types it |
| Leaves | `review-code.md` with a `Verdict:` line the CLI reads | A list of findings, no verdict |

Nobody looks for bugs as such, and there is nowhere to write down "always check for this". What Kurt learns from one job's bug reaches the
next review only if someone edits an agent's prompt.

## Decided (Kurt, 2026-12-28)

- **The list is a checklist of what to look for**, not rules for when to review. The factory ships a standard one and the user expands it.
- **Order:** after the rest of 40, before 33.
- **Leaving the skill out is a real answer**, maybe the best one. The grill settles it first, from the comparison below; the checklist goes
  ahead either way.

## Proposed

**1. Where and when.**

| Place | Use it? |
| --- | --- |
| A job, once its reviewers all pass and before the deploy | Yes, once per job; skipped when the diff changes only documentation |
| Every round, inside `code-reviewer` | No: cost, and new findings each round, which is the rework 43 removes |
| The approver, after the deploy | No: a finding there wastes the deploy |
| A human session's branch in this repo, before its PR | Yes, with the same checklist, as a step in `CLAUDE.md` |

**2. The standard checklist.** Each item has a short name, one sentence saying what is wrong when it fails, and optionally the paths it applies
to. A first draft:

| Item | Look for |
| --- | --- |
| `authorization` | An endpoint or query that returns or changes another user's data, or has no role check |
| `lost-input` | A save, refresh or error that drops what the user typed (J-068, round 3) |
| `dead-end` | A state the user can reach and not leave, or an item they can no longer open (J-068, round 2) |
| `concurrency` | Two requests or instances changing the same row or file with no guard |
| `retry-safety` | A handler or job that does its work twice when it is retried |
| `data-migration` | A migration that loses data, or breaks the version still running |
| `error-handling` | An exception swallowed, or a failure shown as success |
| `async` | A blocking wait on async code, or a cancellation token not passed on |
| `query-cost` | A query per row, or a list read with no limit |
| `contract-break` | An API or event changed in a way that breaks its callers |
| `secrets` | A secret or personal data in code, logs or telemetry |

The review still hunts for bugs outside the list. The list is what it must never skip.

**3. The user expands it.** Two places add to the standard list: the factory's own list, for every target, and a file in a target's repo, for
that app ("money is always `decimal`, rounded once"). A target can add items but not remove a standard one; turning one off is only possible
in the factory's list. A target's file is read from the base branch, never the job's: otherwise a job could edit the list that judges it.

**4. It grows from real misses.** When a rework or an eval (36) names a bug that no review caught, the dashboard can propose a checklist item,
as lessons already propose template fixes. A human accepts it. This may be its own later step.

**5. What it leaves.** A new agent runs the skill with the combined checklist and writes `round-<n>/review-deep.md`: the usual `Verdict:` line,
then every item as looked at (with what was read), not applicable, or failed. `CHANGES` only for a real defect the diff caused, with a file, a
line and a way it fails; the rest are Notes. It starts the next pass like any review (43, L1). On later passes it rechecks its own findings
and what changed since.

## To check before the grill

- **Can a headless job run the skill at all?** Try `claude -p` with the job's settings and allowlist, on both providers (subscription and
  Foundry). It may start subagents, which an agent of ours may not be allowed to do; if so, the runner has to start it as its own process.
- **Can the skill be given a checklist?** It checks the repo's `CLAUDE.md` rules at medium effort and up, but whether it takes a list of ours is
  not known. If not, a second step goes through the checklist by itself.
- **Is the skill needed, or only the checklist?** On the diffs of a few finished jobs, compare the `code-reviewer` given the checklist with the
  skill given it: time, cost, and real defects the four reviewers missed. **If the skill finds nothing more, give the checklist to
  `code-reviewer` and leave the skill out.**
- **It can change under us.** The skill ships with Claude Code, not with this repo, so an update can change its output or levels.

## Questions for the grill

**First: is the skill needed at all?** Bring the comparison's numbers. The rest is asked in the light of the answer:

- **Leave it out:** `code-reviewer` gets the checklist and answers every item in `review-code.md`. No new agent, step or file; section 1's
  table, section 5's `review-deep.md` and questions 2 and 5 fall away.
- **Use it:** only if it found real defects that `code-reviewer` with the same checklist missed, at a cost worth paying on each job.

Then:

1. Which standard items? Does any overlap too much with the security or UX reviewer (`authorization`, `secrets`, `lost-input`, `dead-end`)?
2. Does it run on every job that changes code, or only on some, such as large ones or those whose spec asks for it?
3. Is the list edited as a file only, or on the dashboard too?
4. Does a finding block, or only advise until some jobs have shown it is worth blocking on?
5. What effort level, and is there a cost cap per job, as the eval has (36)?
6. Is growing the list from misses (4) in this spec or a later one?

## Done when

- The contract says where it runs, the checklist's format and how the lists combine, before any code.
- Tests, red then green: the lists combine; a target adds but never removes; its file comes from the base branch; a review that leaves out an
  item is refused; a documentation-only job skips the review.
- If the skill is left out, the same holds for `code-reviewer` and `review-code.md`, without the documentation-only skip.
- Proven live on the local board: a job with a planted defect that only a user-added item describes is sent back for it, and a clean job passes
  with every item answered.
