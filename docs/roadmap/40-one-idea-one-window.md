# 40: One idea, one card, one window

**Status:** roadmap item, drafted 2026-12-23, not grilled, not started. **Branch:** `feature/40-one-idea-one-window`.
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

## Scope (proposed, to settle in the grill)

- **One card.** An idea keeps one card and one id on it from the first message until its specs are approved. Which id,
  given that `I-NNN` exists only once the brief is confirmed, is a grill question.
- **One window.** Everything about the idea opens there: stepper, chat, brief, prototype and specs. `IdeaModal` goes, and
  a spec not yet approved is read and edited here, not in the job window.
- **The stepper for every idea,** Brief → Prototype (when there is one) → Scaffold (new repos) → Specs → Build. A finished
  phase can be opened again to read.
- **Ask for changes until a spec is approved.** "Not yet" does not end the conversation.
- **One set of decisions,** with the same names and effects on the card and in the window.

## Questions for the grill

- When does a session close, if not when every spec is decided? The host's stop and the republish skill look at open
  sessions, so sessions left open for days must not get in their way.
- Is this a dashboard change only, or do sessions and ideas become one record in the contract? Proposed: keep both records
  and join them in the dashboard, unless reopening a session needs more.
- Ideas with no session: `factory idea` in the CLI, and a job added with `new-job`. Do they get the window without a
  chat, or a way to start one?
- Does the card leave Ideas once every spec is approved, and where is the conversation read after that?
- Epics: a feature session started from the Epics page, and an idea with several specs.

## With 37

37 decides the layout (card width, one place to scroll, buttons in sight); this decides what is in the window and how it
moves from phase to phase. The prototypes cover both, so Kurt picks once: 37's options for the session show this flow from
first message to approved specs. Grill them together. One build or two is settled there.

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
