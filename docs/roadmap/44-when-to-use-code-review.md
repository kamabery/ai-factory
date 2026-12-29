# 44: Where and when the factory uses the `/code-review` skill

**Status:** drafted 2026-12-28, grilled 2026-12-29 (S1 to S9), built and proven live on the board 2026-12-29 (J-071, J-072); in PR #75, not merged. **Branch:** `feature/44-when-to-use-code-review`. **Depends on:** 43 (the passes and the
local UI review change the same steps). "The design" below follows the decisions.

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
- **Order:** after the rest of 40, then 46, then 33 (46 added 2026-12-29).

From the grill, 2026-12-29:

- **S1: the skill is used, once per job**, after the reviewers pass and before the deploy, beside `code-reviewer` and not in its place.
- **S2: the evaluations manage the checklist.** The evaluator (36) reads what a finished job's reviews caught and missed, and that is where
  changes to the list come from. It is part of this spec, not a later one.
- **S3: an evaluation's additions go in on their own.** Rewording or removing an item waits for a human to accept it: an addition can only make
  the review stricter, the other two can weaken it.
- **S4: a narrow blocking rule, from the start.** A finding sends the job back only when the job's diff caused it, it names a file and a line, and
  someone using the app normally would lose data or typed input, get stuck or be unable to open something, see or change another person's
  data, or find that something the spec asked for does not work. Everything else is a Note.
- **S5: the list is worked on a Checklist tab on the board.** The standard items ship with the factory. Added ones, Kurt's and the
  evaluations', are factory state outside git, kept by `purge`, and each is for every app or for one. There is no checklist file in a target's repo.
- **S6: it starts with the 11 items below.** `authorization` and `secrets` left the draft because the security reviewer checks both on every job;
  `late-answer` and `keyboard` came in for the two defects both sides of the comparison missed. The user and the evaluations grow it from there.
- **S7: an evaluation gives its reasons.** Every recommendation for the list, whether it adds, rewords or removes, says why: the job, the defect
  or the noise behind it, who missed it, and what the item would have caught. One without a reason is refused. The tab shows the reason.
- **S8: which jobs, and the limits.** Every job that changes code, except the first job of a new app; a documentation-only job skips it. Medium
  effort on Sonnet, $3 at most (`--max-budget-usd`; the dearest in the comparison was $0.85). At the cap or on a failure the job carries on, and
  its card says the deep review did not finish. After it sends a job back it does not run again: `code-reviewer` checks that its blocking
  findings are fixed. The catch, accepted: a new defect in that fix meets only the normal reviewers.
- **S9: template code is reviewed at its source.** The first job is 20,000 to 30,000 lines of template output, so it is not deep-reviewed. Instead
  the same review runs on a template-projects change before its PR, and on any job a finding in template-sourced code (`factory provenance`'s
  rule) is also recorded as a template gap, even when it is only a Note. Tracking each problem until it is fixed is spec 46.

### The comparison behind S1 (2026-12-29)

Four diffs of finished jobs, frozen at a commit whose defects are known. Each was reviewed once by `code-reviewer` and once by `/code-review`
at medium effort, both on Sonnet with the draft checklist and the job's spec, by reading only.

| Known defect | `code-reviewer` | `/code-review` |
| --- | --- | --- |
| J-070, round 1: Esc does nothing in the notes | missed | missed |
| J-070, round 1: the link bar writes one link's address to another | missed | found |
| J-068, round 2: a restored task cannot be opened | found, blocking | found |
| J-068, round 2: quick-add erases what was typed while it saves | missed | found |
| J-063, round 2: a stored tag is recoloured when the tags load late | missed | missed |
| **Average per review** | $0.54, 86 s | $0.67, 134 s |

- Only the skill saw J-068's telemetry check still pointing at the deleted `/tasks`, which J-069 later fixed.
- The one defect `code-reviewer` found matches a checklist item written from that defect, so it says little for the checklist alone.
- The skill called 21 findings "Important" over the four diffs, two of them on J-065, the clean job. Those checked are real in the code, but many
  are narrow. It gives no verdict, so what blocks needs a rule of ours.
- One review per diff and side: the lead rests on two defects and may partly be luck.
- **Headless:** `claude -p "/code-review medium main...HEAD ..."` runs the skill, takes a checklist file named in the prompt, and used no subagents.
  The permissions were a read-only cut of a job's, not a job's own, and Foundry was not tried. Both are still to check.

## The design

**1. Where and when.**

| Place | Use it? |
| --- | --- |
| A job, once its reviewers all pass and before the deploy | Yes, once per job; not on a new app's first job, nor when the diff changes only documentation (S8) |
| Every round, inside `code-reviewer` | No: cost, and new findings each round, which is the rework 43 removes |
| The approver, after the deploy | No: a finding there wastes the deploy |
| A human session's branch in this repo or in template-projects, before its PR | Yes, with the same checklist, as a step in each `CLAUDE.md` (S9) |

**2. The standard checklist.** Each item has a short name, one sentence saying what is wrong when it fails, and optionally the paths it applies
to. The first list (S6):

| Item | Look for |
| --- | --- |
| `lost-input` | A save, refresh or error that drops what the user typed (J-068, round 3) |
| `dead-end` | A state the user can reach and not leave, or an item they can no longer open (J-068, round 2) |
| `late-answer` | A slow response that changes something the user has since moved on from (J-063, round 2) |
| `keyboard` | Esc, Enter or Tab that does nothing, or the wrong thing, where the user is typing (J-070, round 1) |
| `concurrency` | Two requests or instances changing the same row or file with no guard |
| `retry-safety` | A handler or job that does its work twice when it is retried |
| `data-migration` | A migration that loses data, or breaks the version still running |
| `error-handling` | An exception swallowed, or a failure shown as success |
| `async` | A blocking wait on async code, or a cancellation token not passed on |
| `query-cost` | A query per row |
| `contract-break` | An API or event changed in a way that breaks its callers |

The review still hunts for bugs outside the list. The list is what it must never skip.

**3. The user expands it, on the Checklist tab (S5).** Add, reword, turn off or remove an item, see which job it came from, and accept or reject
an evaluation's proposal. Every change goes through the `factory` CLI and leaves an event, which is the list's history. A job's review gets the
standard items, the added ones for every app, and the added ones for its own app. No job can write to any of them.

**4. The evaluations manage it (S2, S3).** When an evaluation finds a defect that no review caught, it adds an item to the checklist, with
its reasons (S7). It can also propose to reword an item, or to remove one that only makes noise; those wait for a human. An added item is for the
job's own app unless the defect could happen in any.

**5. What it leaves.** `factory deep-review` runs the skill with the combined checklist and writes `round-<n>/review-deep.md`. It is a claude of its
own, not an agent in the job's session, because only that can have its own $3 cap and read-only permissions. The findings come back in a fixed
shape and the CLI applies S4, so the model does not grade itself. The file has the usual `Verdict:` line,
then every item as looked at (with what was read), not applicable, or failed. `CHANGES` only for a finding that meets S4; the rest are Notes. It
starts the next pass like any review (43, L1), and does not run on that pass (S8).

### After the build (2026-12-29)

- With a fixed output format and the CLI applying S4, the review of the frozen diffs blocked on J-068's two bugs and on J-070's link bar, at $0.50 to
  $0.81 each. It also blocked J-065, the clean job, on a delete that goes on after the user has left the page. Not reproduced: a missed bug or a false alarm.
- The built command, run for real on J-068, first lost a complete answer: the skill can run in an agent of its own, which hands the answer in and stops,
  and then claude's result line has none. The CLI now takes the last answer handed in.
- `/code-review medium` on this branch, with the checklist, found ten things and all were fixed: a deep finding that an extra round could drop, a killed
  review paid for twice and one that hangs, two checklist changes at once, a failed poll that closed an open form, a command line that grew with the list
  (now at most 40 items), a review that could have read `.env`, a damaged `checklist.json` taken for an empty one, a proposal number used twice, a filter
  left on after its last item went, and a name another app had already taken.

### Live proof (2026-12-29, `kamabery/ai-factory-hello`)

- **J-071, a planted bug.** Its spec asked for `--out <file>` and left out what happens to a file that exists. The four reviewers passed code that
  writes over it, and three of them had noted that it does. The deep review sent it back on `file-overwrite`, an item a person had added for that app
  ($0.11). Round 2 refuses an existing file, the code reviewer checked the finding, and the deep review did not run again. $2.94, 7.3 minutes.
- **J-072, a clean change.** Passed with no findings and all 12 items answered ($0.07). $1.54, 3.2 minutes.
- J-071's table says `looked at` for `file-overwrite`, the item its finding is about, where `failed` is meant. The verdict comes from the findings,
  so nothing depends on it.

## Still to check

- **Foundry.** The deep review has only run on the subscription.
- **It can change under us.** The skill ships with Claude Code, not with this repo, so an update can change its output or levels.

## Done when

- The contract says where it runs, the checklist's format and how the lists combine, before any code.
- Tests, red then green: the lists combine; an item for one app never reaches another's review; an evaluation adds by itself but only proposes to
  reword or remove, and is refused without a reason; a review that leaves out an item is refused; a documentation-only job and
  a new app's first job skip the review; a review that hits its cap or fails lets the job carry on and says so; a finding in template-sourced code
  becomes a template gap.
- Proven live on the local board: a job with a planted defect that only a user-added item describes is sent back for it, and a clean job passes
  with every item answered.
