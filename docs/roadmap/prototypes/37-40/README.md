# Prototypes for specs 37, 39 and 40

Open `option-a.html`, `option-b.html` or `option-c.html` in a browser. Each is one self-contained page with made-up data and
works from first message to merge. The bar at the bottom switches between a busy and a quiet board, and light and dark.

| | A | B | C |
| --- | --- | --- | --- |
| Board | Today's columns without Approved; empty ones shrink to strips | Grouped by whose move it is | Today's columns without Approved, always 280 px wide |
| Idea and job windows | Document and conversation side by side | One scrolling thread | A full page, one step at a time |

Narrowest card, and how far the board scrolls sideways, on the busy board (every column in use), measured with Playwright:

| Window | A | B | C |
| --- | --- | --- | --- |
| 1280 px | 202 px, scrolls 106 px | 233 px, no scroll | 262 px, scrolls 492 px |
| 1500 px | 218 px, no scroll | 279 px, no scroll | 262 px, scrolls 272 px |
| 1920 px | 288 px, no scroll | 290 px, no scroll | 262 px, no scroll |
| 2560 px | 395 px, no scroll | 294 px, no scroll | 262 px, no scroll |

In all three, Confirm brief and Send are visible at 1500 x 900 without scrolling. Phone width stacks A and B; C scrolls sideways.

**Recommended:** A. Without the Approved column (decision U8) it no longer scrolls sideways at 1500 px, and at 1280 px only
when Prototype and Canary both show. It keeps the familiar left-to-right order, and its window keeps the document and the
conversation in view together, at the cost of two scroll areas, side by side instead of stacked as today. B was recommended
before U8; it still has the widest cards at 1280 to 1500 px and puts what needs a decision first.
