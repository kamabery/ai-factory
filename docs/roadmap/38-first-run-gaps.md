# 38: The gaps the first prototyped repo found

**Status:** done 2026-12-22 on the local board: items 1-8, 10 and 12 in PR #62, 9 in PR #64, 11 and 3's template half in template-projects PR #30. Live proof at the end. **Branches:** `feature/38-first-run-gaps`, `feature/38-ui-review-preview`.
**Depends on:** 30. Runs before 31: parallel jobs would make each of these worse. Proven on the local board first, then the
cloud board (README, "Both boards at the end").

## Why

Spec 30's proof P1 (tagtodo, I-052, J-061) was the first real run from a new repo idea through its prototype to a feature.
The scaffold was right on its first build, but it took three refused merges to land, and the board named the real cause
of none of them. The tests missed these gaps because they use stand-ins for GitHub, Claude and the preview.

## Scope

1. **Say when Docker is off.** AppHost tests waited 10 minutes for containers, and the board said "gate red". A gate whose
   tests need Docker checks for it first and refuses with that reason.
2. **Keep the first cause.** A refused merge replaced J-061's flag ("GitHub 502") with `gate-failed`. A job that never
   built is refused before the gate runs, and keeps its flag.
3. **Leave the lock file alone.** The devops pass's `terraform init` edited `IaC/.terraform.lock.hcl`, which dirtied the
   clone, and no agent may restore it. Use `-lockfile=readonly`. Also find why the template commits a `hashicorp/time`
   entry that this scaffold's `init` removes; that half is a template-projects change.
4. **No frozen board during a merge.** `ApiGate` serves one API call at a time, so a merge holds every other call for the
   whole gate (3.5 minutes). Reads are answered meanwhile, session writes keep their order, and the card says it is
   merging.
5. **Tell a feature session about its app's prototype.** S-037 asked whether to prototype again, because it could not see
   that I-052's prototype was approved. Its first message says so, and the grill does not ask.
6. **One Sign in button too many.** `signin-smoke.mjs` finds the header's button by name alone, so a page with its own
   "Sign in" button fails the preview (proven in Playwright on 2026-12-21). It picks the header's.
7. **Messages that name the right move.**
   - "create it, empty, then approve the job again": from Ready the move is **Rework**.
   - "Start its features ... with Implement, on its card in Ideas": it is on the **Epics** page.

8. **A failed sign-in says why.** J-062's preview failed sign-in twice, and the smoke logged only the page's text, so the
   devops agent could not name the cause and blocked the job. The smoke logs console errors and each failing response
   (address and status, never a token or a query). `qa-login` also refuses a preview whose deploy failed, which is when a
   human needs it.
9. **Look at the screens before Ready.** The UI reviewer passed J-062 from the code alone, and missed three details of the
   approved prototype. Decide where in the pipeline the preview is compared with it.
10. **The card shows this round's preview.** While a new round builds, the card still says "preview: failed" from the
    round before. It shows a preview only for the current round.
11. **A Blazor app asks the API who is signed in.** The sign-in smoke waits for `GET /api/me` to answer 200, and the Blazor
    template never sends it, so J-062 had to add the call itself (`Auth/CurrentUserCheck.cs`, tagtodo 04fdaec). The template
    sends it once per sign-in; this is a template-projects change.
12. **A usage limit resumes by itself.** A job paused on the subscription's usage limit waits for a human to resume it
    (J-062, twice). The runner resumes it once the limit resets.

## Decisions (Kurt, 2026-12-22)

- **D1, item 1:** the gate reads the need from the repo: a `dotnet test` gate line that covers a `*.apphost.tests` project, or
  one that references Testcontainers, needs Docker. Nothing is declared in the spec.
- **D2, item 4:** reads never take the server's lock, and a merge does not hold it. Another write to the merging job is
  refused (`J-NNN is merging`); other writes keep their one-at-a-time order.
- **D3, item 9:** a second `ui-reviewer` pass in the SRE stage, only for a job with a prototype, on signed-in screenshots of the
  preview and the prototype that a new `factory` command takes. CHANGES starts a round, within the shared round limit.
- **D4, item 12:** the runner saves the limit's reset time (`rate_limit_info.resetsAt` of the run's last `rejected` event) on the
  flag, and the card shows it. Two minutes after it, the watchdog runs `resume`. With no reset time (a Foundry 429) the job
  waits for the human, as today. Five-hour and weekly limits alike.
- **D5, size:** two factory PRs: items 1-8, 10 and 12, then item 9 alone. Item 11 and item 3's template half are one
  template-projects PR. 31 waits for both factory PRs.

## Out of scope

The board's layout and the session's scrolling (37).

## Done when

- Each item has a test seen red first, and the contract is changed first where it describes the behaviour.
- On the live board: with Docker stopped, a merge is refused at once with the reason; and the board answers while a merge
  runs.
- TestGates, Vitest and the whole Playwright suite pass.

## Live proof (2026-12-22, J-063, tagtodo's "Tags on todos")

- **Item 1:** Docker was not stopped, and could not have shown it on J-063: a merge with a green gate does not run it again, and
  that gate starts no containers. Instead `gate-check` and `gate` (the merge's own gate call) ran on a scratch copy of the board
  with the Docker client pointed at a dead address and a gate line that covers the AppHost tests. Both refused in 0.4 s
  with the reason. J-063's own gate, which needs no Docker, ran and passed.
- **Item 4:** J-063's merge took 12 s. The board answered 46 reads during it, the slowest in 51 ms, with no error. The gate
  was already green, so this did not time a merge that runs one.
- **Item 9:** round 2 was sent back for two defects every other review had passed: a stored tag that could be recoloured by
  accident, and a suggestion list cut off by its dialog. Round 3 fixed both and passed. The picture step could not fill a
  FluentUI field by its label, so round 2 needed a second reviewer; fixed.
- **Item 12:** round 3 hit the 5-hour limit. The watchdog resumed it two minutes after the reset, and the four finished
  reviews were not run again.
- **Item 3:** the devops agent's lock-file commit blocked the job as `out-of-scope`, because no spec foresees that file. It is now
  never a stray.
- Also fixed: a rework kept the last round's SRE verdict on the card.

**Open:** `check telemetry` passes on a preflight request alone when the front end calls the API at another address, as this
Blazor app does. `aspire-addon infra check` does not report a `versions.tf` and lock file that disagree.
