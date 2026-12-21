# 38: The gaps the first prototyped repo found

**Status:** agreed (Kurt, 2026-12-21), not started. **Branch:** `feature/38-first-run-gaps`.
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

J-062, P1's feature, may add to this list before spec 30 closes.

## Out of scope

The board's layout and the session's scrolling (37).

## Done when

- Each item has a test seen red first, and the contract is changed first where it describes the behaviour.
- On the live board: with Docker stopped, a merge is refused at once with the reason; and the board answers while a merge
  runs.
- TestGates, Vitest and the whole Playwright suite pass.
