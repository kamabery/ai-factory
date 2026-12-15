# 32: Epics: when an idea is one, and a page of their own off the board

**Status:** **done 2026-12-15** on the local board (decisions E1-E12 and "Proof" below); the cloud board gets it with the cloud release. **Branch:** `feature/32-epics-page`.
**Depends on:** 28 (run order only; Kurt moved it ahead of 29, 30 and 31 on 2026-12-09). Proven on the local board first, then the cloud board (README, "Both boards at
the end").

## Why

A New repo idea becomes a repo idea (`kind: repo`) with a `PRODUCT.md` feature list, and its card (the repo session,
e.g. S-023 · I-040 for flagboard) stays in Ideas until every feature is implemented or it is dismissed (spec 22).
Each **Implement \<heading\>** opens a feature session, which makes a feature idea and its specs, which become jobs. On
2026-12-09 Kurt found this confusing: flagboard's one card kept "spawning" sessions, ideas and jobs (S-024/I-041/J-050,
J-051; S-025/I-042/J-052; S-026/I-043/J-053) beside it in the same column. He asked for epics like this to be kept off
the board, tracked on a page of their own reached from a new menu item.

## Decisions (Kurt, 2026-12-14)

Grilled against flagboard's history: repo session S-023 (I-040), its feature sessions S-024, S-025, S-026 and S-028, and
S-027 (I-044, UI polish), a feature on the same repo outside the epic (`from: null`). I-040 and its feature ideas
were purged on 2026-12-14, so only the closed sessions, the events and the evals remain.

| # | Decision | Not chosen |
| --- | --- | --- |
| E1 | **One file per epic.** A promoted epic's feature list is `docs/epics/<slug>.md` on the target (`## Features`, then `###` headings, as in PRODUCT.md). `checkout` commits it on the epic's first feature job's branch (`docs: epic <name>`, author `factory`), just as the bootstrap's branch carries `docs: product`. Until that PR merges, `factory product` reads the idea's copy. PRODUCT.md stays the repo epic's list and is never edited (spec 22). | A heading per epic appended to PRODUCT.md; the list kept only in factory state |
| E2 | **Two kinds of epic.** A *list epic* is an idea with a feature list: a New repo idea, or one the grill promoted. A *spec epic* is any idea with 2+ specs. A spec epic keeps its card in Ideas while it is in flight. The Epics page also lists it, one row per spec with its job's state, and it leaves Ideas when done, like any idea. A feature of a list epic that has 2+ specs gets no card of its own: its row on the list epic's card expands to its specs. | Only ideas with a feature list are epics; spec epics shown only on the Epics page; nested ones getting a card too |
| E3 | **Promotion is decided at the brief only.** On an existing repo, the grill proposes an epic when it finds 2+ separately shippable features or more than 5 specs' worth. The brief gains a `Shape` section (`feature`, or `epic of N` with the list), and the human confirms or overrules it there. A feature kept as one still has the 5-spec cap, so the grill cuts scope. An idea past its brief is never promoted. | A later "Promote to epic" action |
| E4 | **Ideas column.** A New repo's repo session stays in Ideas until its bootstrap merges (work in flight); then the epic leaves for the Epics page. A list epic's idea is never shown in Ideas. Feature sessions and feature ideas stay, labelled with their epic (`flagboard · Toggle a flag`). | A repo idea on the Epics page from the start |
| E5 | **Closed epics sit behind a filter, and purge is unchanged.** Open epics show by default; **Show closed** adds done and dismissed epics until a `purge` removes them. A feature whose idea was purged shows `done`. No new state. | Purge keeping epic ideas; closed epics hidden entirely |
| E6 | **Cue: a count on the menu item.** The item reads `Epics (N)`, where N counts the list epics waiting on the human: one with a `next` feature while nothing of it is in flight (no open session, no idea in `waiting`/`drafting`, no job short of `done`/`discarded`). | A chip in the board header; both |
| E7 | **A promoted idea becomes a spec-less list epic**, as a repo idea is after its bootstrap: `kind: "epic"`, its list in `ideas/I-NNN/epic.md` (`epic: "docs/epics/<slug>.md"` on the idea), and no specs. **Implement \<heading\>** on its Epics card opens the first feature session. `new-idea -From` accepts a `drafting` epic idea, and `factory product` reads the epic's file. The idea skill gets the Shape section and a `submit_brief` field for it. | The same session specs feature 1 too |
| E8 | **Live proof on the local board:** a New idea on `kamabery/ai-factory-hello` that the grill promotes to an epic of 2 small CLI features. Implement feature 1, build it and merge it, walking the Epics page through each state, the menu count and Show closed. Flagboard's closed sessions are a test fixture only. | A new flagboard epic; fixtures only |
| E9 | **List and detail** (Kurt, 2026-12-15, during the proof): the Epics tab is a list, and each epic has a detail page of its own (`#epics/I-NNN`). | One page of cards with every feature on each |
| E10 | **Clear keeps an epic until its last feature is built** (Kurt, 2026-12-15; replaces E5's "purge is unchanged"): `purge` leaves a list epic while any of its feature ideas is on the board. | Purge unchanged: the epic left the page while its last feature was building |
| E11 | **A feature that has not started can be changed or deleted** on the epic's page (Kurt, 2026-12-15; replaces "never edited" in E1). The change is kept on the board and applies at once; the next feature's PR carries it to the document. | Edit the document on GitHub only; a PR of its own per edit |
| E12 | **One table, and a page per feature** (Kurt, 2026-12-15, after PR #54; replaces E9): the Epics tab is a table of features grouped by epic, and a feature's link opens its own page (`#epics/I-NNN/<k>`) with a breadcrumb back. | A list of epics, then a page per epic with every feature's full text: hard to read |

## Proof (local board, 2026-12-15)

Epic I-046, "Language and JSON modes", on `kamabery/ai-factory-hello`: the grill proposed 2 features and Kurt confirmed the
brief. Feature 1 (`--lang`, S-031, I-047, J-056) merged as [PR #7](https://github.com/kamabery/ai-factory-hello/pull/7),
which carried `docs/epics/language-and-json-modes.md` to `main`. Checked on the live page: the states next, in session,
idea, in flight and done; `Epics (1)` while the epic waited on Kurt and `Epics` while feature 1 was in progress; Show closed.

Three bugs found live and fixed:
- The service read the CLI's output in the console's encoding, so `product` garbled accents.
- The page took an idea's `done` (its specs are decided) for a finished feature.
- The Scope check blocked J-056 on the epic document `checkout` had committed (contract, "Build checks").

Proven by tests only, not live: changing or deleting a feature (E11), and Clear keeping an epic (E10). Feature 2 (`--json`)
is left for Kurt to start.

## When an idea is an epic (decided with Kurt, 2026-12-09)

The human never chooses up front: there is one **New idea**, and the grill decides, says so in the brief, and the
human confirms or overrules it there.

- **A feature** is what one session can spec in up to 5 specs that ship together and are judged as one thing
  ("Tags", "Toggle a flag").
- **An epic** is two or more features that should ship, be tested and judged separately, in an order (flagboard's
  four, a MAUI app).
- **New repo** is always an epic (spec 22's `PRODUCT.md`).
- **New idea on an existing repo** starts as a feature. When the grill finds two or more separately shippable
  features, or more than 5 specs' worth, it proposes promoting it: the brief becomes a feature list ("This is an
  epic of 3 features: ..."), appended to the repo's `PRODUCT.md` as new headings, and the idea gets an epic card
  with **Implement \<heading\>** per feature, as a New repo does. A repo can hold several epics over time.
- The human confirms in the brief, or overrules ("keep it as one feature").

To settle in the grill: how an epic's features are told apart from another epic's in one `PRODUCT.md` (a heading
per epic, or a file per epic), and what `factory product` and the grill skill change.

## Scope (as drafted; the decisions above win where they differ)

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
