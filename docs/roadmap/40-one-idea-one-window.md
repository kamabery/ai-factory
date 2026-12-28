# 40: One idea, one card, one window

**Status:** option A chosen; U8 to U10 on the board built 2026-12-23 (PR 1), the session window (37's layout: document beside conversation) built 2026-12-23 on `feature/40-idea-and-job-windows`; then what a running turn is writing, Approve prototype on the card and the move to the Epics page (2026-12-23); both merged (PRs #67, #68). U1 to U4, the job window and reading a finished phase again built 2026-12-28 on `feature/40-job-window`, not merged. Left after the merge: one real idea taken through it on the live board.
**Depends on:** 21 (the session stepper), 30 (the Prototype phase). Designed together with [37](37-board-ux.md), which
redesigns the same window (see "With 37"). Proven on the local board first, then the cloud board (README, "Both boards
at the end").

## Why

Kurt, 2026-12-23: "the flow from session, to brief, to spec is disjointed and should be combined into a single
experience."

What the dashboard does today:

- **The card changes identity.** One piece of work is a session card (`S-NNN`), then an idea card (`I-NNN`), with
  spec rows (`J-NNN`) inside it.
- **Three windows.** `SessionModal` has the chat, `IdeaModal` the brief and the specs, `JobModal` the spec editor. On one
  idea card the title opens the idea and a spec's row opens the job.
- **The conversation gets lost.** When every spec is decided the session closes. A spec left as **Not yet** waits on the
  idea card, which has no chat and no link to the session, so Claude can no longer be asked to change it there.
- **The same decision looks different in each place.** The session offers Approve, Not yet, Reject and Edit; the card's
  row offers Approve and Edit.
- **Only new repos get the stepper.** Spec 21 left existing repos out, so their sessions never say which phase they are in.

**A bug in it.** The contract ("Dashboard API") says a card for an idea that a session created reopens the session panel.
`IdeaCard` always opens `IdeaModal`. If this spec waits long, that can be fixed alone first.

## Decisions (Kurt, 2026-12-23, with 37 and 39)

| # | Decision | Not chosen |
| --- | --- | --- |
| U1 | **The conversation ends when every spec is approved or rejected.** "Not yet" keeps it open; afterwards it can be read. | Never; when the human closes it |
| U2 | **The card leaves Ideas once every spec is approved.** Each job links back to its idea's window. | It stays until its jobs are done |
| U3 | **An idea with no session gets a way to start one,** which already knows the brief and specs. | Specs only |
| U4 | **The job window is redesigned too,** to the same pattern. | The idea window only |
| U5 | **39 is built with 37 and 40,** and shown in the same prototypes. | 39 on its own later |
| U6 | **Judged at 1920 px wide, and at 1280 to 1500 px.** Phone width must still work, but does not decide. | 2560 px |
| U7 | **Two PRs:** the board (37's layout and 39), then the windows (40 and 37's scrolling). | One PR |
| U8 | **No Approved column.** The `approved` stage stays as the queue; the board shows its jobs at the top of Building, with an **Approved** chip and what they wait for. A Ready card dragged onto Building is sent back with a note, as onto Approved today. Measured: 96 of 122 stays in the column lasted under 30 s. | The column; showing it only while a job waits |
| U9 | **Open prototype is the main button of the Prototype step,** in the action bar and on the card. Approve prototype is the secondary button beside it. | A small button inside the page |
| U10 | **A Ready for review card has two buttons: Open preview, the main one, and Merge.** Dragging it to Done still merges. The job window keeps its Merge, Open preview and Open PR. A card without a preview has Open PR in its place. | Approving only by drag; Merge only in the window |
| U11 | **Option A, board and windows** (`prototypes/37-40/option-a.html`). | B, whose move; C, fixed width and a full page |

An open, idle session does not stop the host or a republish: `HostBusy` looks only for a running turn. So U1 needs no change there.

## Scope

- **One card.** An idea keeps one card and one id on it from the first message until its specs are approved. Which id,
  given that `I-NNN` exists only once the brief is confirmed, is a grill question.
- **One window.** Everything about the idea opens there: stepper, chat, brief, prototype and specs. `IdeaModal` goes, and
  a spec not yet approved is read and edited here, not in the job window.
- **The stepper for every idea,** Brief → Prototype (when there is one) → Scaffold (new repos) → Specs → Build. A finished
  phase can be opened again to read.
- **Ask for changes until a spec is approved.** "Not yet" does not end the conversation.
- **One set of decisions,** with the same names and effects on the card and in the window.

## Still open, to settle while building

- Is this a dashboard change only, or do sessions and ideas become one record in the contract? Settled 2026-12-28: both
  records stay. `GET /api/ideas/<I>/session` joins them, and `POST` on it starts a session for an idea without one.
- `IdeaModal` stays, only for an idea with no conversation (from the CLI, or closed early); it offers **Talk to Claude**.
- Epics: a feature session started from the Epics page, and an idea with several specs.

## With 37

37 decides the layout (card width, one place to scroll, buttons in sight); this decides what is in the window and how it
moves from phase to phase. The prototypes cover both, so Kurt picks once: 37's options for the session show this flow from
first message to approved specs. They were grilled together (the decisions above).

## Out of scope

The grill's questions and the spec-writer's prompts; the job window once a spec is approved; the stages after Approved.

## Done when

- Kurt has approved a prototype of the whole flow.
- For an existing repo and for a new one, an idea goes from first message to approved specs on one card and in one window,
  checked in Playwright.
- A spec left as Not yet can still be changed by asking Claude, from the same window, after a reload.
- The contract describes the one window, and no card opens a window the contract does not name.
- Vitest and the whole Playwright suite pass, each new check seen red first.
- One real idea is taken through it on the live local board.
