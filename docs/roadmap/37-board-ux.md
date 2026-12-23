# 37: Wider cards, one place to scroll, and a UI that follows the action

**Status:** roadmap item, grilled 2026-12-23 with 39 and 40 (decisions U1-U7 in [40](40-one-idea-one-window.md)), prototypes next. **Branch:** `feature/37-40-board-and-idea-window`.
**Depends on:** 30 (the frontend-design skill, and its prototype rules). Proven on the local board first, then the cloud
board (README, "Both boards at the end"). Designed together with [40](40-one-idea-one-window.md), which makes the session,
brief and specs one flow in the same window: the session prototypes here show that flow.

## Why

Kurt, 2026-12-21, while proving spec 30: "the card widths are too narrow and the multi-scroll box is confusing".
Measured that day on the live board (Playwright, 7 columns):

| Window | Card width |
| --- | --- |
| 1280 px | 162 px |
| 1500 px | 181 px |
| 1920 px | 241 px |
| 2560 px | 333 px |

- **Cards.** Every column gets an equal share of the window (`repeat(7, minmax(180px, 1fr))` in `Board.tsx`), and spec
  30's Prototype column made the share smaller. An empty column takes as much room as a full one: at 1500 px, five of
  the seven were empty while Done wrapped titles onto three lines and the review chips onto three.
- **Scrolling.** The session modal scrolls in two places, one above the other: the chat, and the form under it (at most
  60% of the height). At 1500 x 900 with a brief open, the chat showed 252 of 2841 px and the form 392 of 1939 px.
  Neither has enough room, **Confirm brief** and **Send correction** are out of sight below the brief, and nothing on
  the screen says there are two scroll areas.

- **Following the action.** Kurt, 2026-12-22: when an action's work moves from the Epics page to the board, the UI should
  follow it: go to the board and open the card. Today **Implement** on the Epics page opens the session over that page
  (`RepoActions.tsx`), so closing it leaves the human on Epics while the work is on the board.

## Prototypes first: several options, then Kurt picks

No code until a prototype is approved. The factory's own UI is changed by a human session, not by `/factory`, so the
session makes the prototypes itself, by spec 30's rules: the frontend-design skill, self-contained HTML, a light and a
dark palette, each opened in its own window.

- **At least three options that differ in layout**, not in colour or spacing, each showing both the board and the
  session modal. Starting points, not limits:
  - **Board:** empty columns collapse to a narrow strip; or a fixed comfortable card width with sideways scrolling; or
    columns grouped by whose move it is (yours, the factory's, finished).
  - **Session:** one scrolling conversation with the brief or questions in it and the buttons pinned at the bottom; or
    chat and document side by side; or a full page in place of the modal.
- **The same realistic data in each:** a full Done column, a long title, a blocked card with its reasons, a session with
  a long chat and a whole brief, a questions form, and specs to decide.
- **A comparison** at 1280, 1500, 1920 and 2560 px wide and at phone width, with a recommendation. Kurt picks one, or
  mixes parts of several, and the build follows it.

## Scope (to settle in the grill)

- **Which screens.** The board and the session modal for certain. The job modal (its Files and Output tabs, and lists
  that scroll inside the body) has the same habit: include it?
- **The target width.** The narrowest card that is still comfortable, and the window sizes that must meet it.
- **Collapsed columns, if chosen.** A Ready card must still drop on Building (sent back) and Done, and every column's name and count
  must stay readable.
- **What a card shows.** Whether four or five `PASS` chips become one when every review passed.
- **Long waits.** How a card shows that it is merging. The server fix, so the board no longer freezes meanwhile, is
  [38](38-first-run-gaps.md)'s.
- **Follow the action.** An action on the Epics page whose work continues on the board switches to the board and opens
  that card. Implement (its new session's card) for certain; the grill lists the others (starting an epic, approving a
  spec from its row) and says what closing the card returns to. It changes no layout, so it needs no prototype and can be
  built before the rest of this spec.
- **Contract first:** "Board columns and stages" and "Dashboard", where the layout is described.

## Out of scope

Stages, transitions and what the server decides; the Epics, Evaluations and Lessons pages, unless the grill adds them.

## Done when

- Kurt has compared the options and approved one, and the approved prototype is kept with this spec.
- No card is narrower than the agreed width at the agreed window sizes, checked in Playwright.
- The session screen has one obvious place to scroll at a time, and its buttons are visible without scrolling, checked
  in Playwright with a long chat and a long brief.
- Implement on the Epics page lands on the board with the new session's card open, and closing it leaves the human on the
  board, checked in Playwright.
- Drag and drop, the keyboard, phone width, and light and dark still work.
- Vitest and the whole Playwright suite pass, each new check seen red first.
