# 32: Epics off the board, on their own page

**Status:** roadmap item, drafted 2026-12-09, not grilled, not started. **Branch:** `feature/32-epics-page`.
**Depends on:** 28 (run order only; Kurt moved it ahead of 29, 30 and 31 on 2026-12-09). Proven on the local board first, then the cloud board (README, "Both boards at
the end").

## Why

A New repo idea becomes a repo idea (`kind: repo`) with a `PRODUCT.md` feature list, and its card (the repo session,
e.g. S-023 · I-040 for flagboard) stays in Ideas until every feature is implemented or it is dismissed (spec 22).
Each **Implement \<heading\>** opens a feature session, which makes a feature idea and its specs, which become jobs. On
2026-12-09 Kurt found this confusing: flagboard's one card kept "spawning" sessions, ideas and jobs (S-024/I-041/J-050,
J-051; S-025/I-042/J-052; S-026/I-043/J-053) beside it in the same column. He asked for epics like this to be kept off
the board, tracked on a page of their own reached from a new menu item.

## Scope (to settle in the grill)

- **The word.** A repo idea with a `PRODUCT.md` is an **epic**; its `PRODUCT.md` features are the epic's features.
  Settle whether a feature idea with several specs is also shown as an epic, or only repo ideas are.
- **Off the board.** The Ideas column no longer shows a repo idea's card or its repo session. It keeps feature
  sessions and feature ideas (the work in flight), each naming its epic (`flagboard · Toggle a flag`).
- **The Epics page.** A menu item (beside the board) opens `/epics`: one card per open epic, its features in
  `PRODUCT.md` order with each one's state (not started, in session S-NNN, idea I-NNN, building J-NNN, done), and the
  actions the repo card has today (**Implement \<heading\>**, the open feature session, **Dismiss**). Done and dismissed
  epics are listed apart, or hidden behind a filter.
- **Where the human is told.** The board needs a cue when an epic is waiting on the human (a feature ready to
  implement while nothing of the epic is in flight): a count on the menu item, or a chip, to settle.
- **The server.** Read-only from data the board already has (`board.json` ideas, sessions, jobs, `factory product`);
  the actions stay the existing thin `factory` wrappers. No new state.
- **Contract first:** "Board" (the Ideas column's rule), the repo card's section (spec 22) moved to the Epics page,
  and the dashboard routes.
