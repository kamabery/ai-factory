# 39: Prototype and Canary only when a card will use them, and every phase explains itself

**Status:** roadmap item, grilled 2026-12-23: built with 37 and 40 (decision U5 in [40](40-one-idea-one-window.md)), prototypes next. **Branch:** `feature/37-40-board-and-idea-window`.
**Depends on:** 22 (the Canary column), 30 (the Prototype column). Overlaps [37](37-board-ux.md), which changes the same
grid (see "With 37"). Proven on the local board first, then the cloud board (README, "Both boards at the end").

## Why

Kurt, 2026-12-22: show and hide Prototype and Canary depending on whether any active card is going to use them, and give
every phase a tooltip icon that says clearly and simply what is going on in it.

- **Room.** `Board.tsx` always draws seven equal columns. Most jobs never enter Prototype or Canary, so two of the seven
  are usually empty, and they make every card narrower (37 has the measurements).
- **Meaning.** Nothing on the board says what a column is for. "Canary" in particular means nothing to someone new.

## 1. Two columns come and go

Ideas, Building, Ready for review and Done always show. There is no Approved column (decision U8 in
[40](40-one-idea-one-window.md)): its jobs are shown in Building, marked Approved. Prototype and Canary show only while one of these is
true, worked out in the dashboard from what it already polls:

| Column | Shown while |
| --- | --- |
| Prototype | an open idea session's phase is `prototype` |
| Canary | a job's stage is `canary` |
| Canary | a **deployable** job (deploys on, not a bootstrap) is `approved`, and a canary is due (`GET /api/canary`), running or failed |

- **Canary shows ahead of time; Prototype cannot.** Whether an idea needs a prototype is decided in its grill, and the
  phase becomes `prototype` as soon as a brief that says `- Prototype: yes` is confirmed. Before that nobody knows.
- **A column holding a card is never hidden**, whatever else the rule says. While the canary's state is not yet
  known (first load, or a failed read), only the cards in the column decide.
- **Hiding Canary hides no news.** The canary banner and the "canary due" chip stay as they are, so a running or
  failed canary with no job waiting is still reported.
- The order of the columns never changes, and the others share the freed width. Neither column takes drops, so
  nothing moves out from under a drag that could have landed there.

## 2. Every phase has an info icon

A small info icon beside each column's name opens a short explanation: what is happening, and whose move it is.
Draft wording, to settle in the grill:

| Column | Text |
| --- | --- |
| Ideas | Ideas being talked through with Claude and turned into specs. Your move: answer its questions, then approve each spec. |
| Prototype | Claude is making a clickable mock-up of the screens, before any real code. Your move: open it, then approve it or ask for changes. |
| Canary | A test deployment of a sample app, to prove deploying works before your job relies on it. Nothing for you to do unless it fails. |
| Building | A card marked Approved is waiting its turn and says what for. Then agents write the code, review it, deploy a preview when the job has one, and run the final checks. Your move only if a card is blocked. |
| Ready for review | Built and checked. Your move: try it, then drag it to Done to merge, or send it back with a note. |
| Done | Merged. Clear removes the finished cards that have been evaluated. |

- **Works for everyone.** It opens on hover, on keyboard focus and on tap, closes on Escape, and is read by a screen
  reader. So it is a real button with a popup, not a `title` attribute, which touch and keyboard users never see.
- The texts live beside `COLUMNS` in `lib/board.ts`, so a new column cannot be added without one (a required field).
- The dashboard has no tooltip component today; this adds one to `components/ui`. The grill picks a small library or
  the browser's own popover.

## Contract first

"Board columns and stages": when Prototype and Canary show, and that every column has an explanation. No stage,
transition, endpoint or `board.json` field changes.

## With 37

37 also asks what to do with empty columns, and its prototypes should assume this spec's rule: the board has five to
seven columns. This one is small and needs no layout decision, so it can be built before 37.

## To settle in the grill

- **Backlog specs.** Does an unapproved spec in Ideas count as "going to use" Canary? Proposed: no, only from Approved.
- **Building's steps.** Do build, review, deploy, SRE, approve and gate each get their own explanation (on the card's
  sub-stage), or is the column's enough? Proposed: the column's only.
- **The idea session's stepper** (brief, prototype, scaffold, specs, build): the same icons there? Proposed: no.
- **Its place in the order.** Proposed: with 37, after 38.

## Out of scope

Hiding any other column, a setting to pin columns, card width and scrolling (37), and what the canary does or when it
is due.

## Done when

- With no card that will use them, the board shows five columns, and with one, the right column appears in its usual
  place without a reload and goes again when the last such card leaves.
- Vitest covers each row of the table in 1, plus deploys off, a bootstrap, and the canary state not known.
- Every column shown has an info icon whose text opens by hover, keyboard and tap, checked in Playwright, at phone
  width too, in light and dark.
- `cloud.spec.ts` no longer expects exactly seven columns: it checks the five that always show, and the order.
- Vitest and the whole Playwright suite pass, each new check seen red first.
