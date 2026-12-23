# Prototypes for specs 37, 39 and 40

Open `option-a.html`, `option-b.html` or `option-c.html` in a browser. Each is one self-contained page with made-up data and
works from first message to merge. The bar at the bottom switches between a busy and a quiet board, and light and dark.

| | A | B | C |
| --- | --- | --- | --- |
| Board | Today's columns; empty ones shrink to strips | Grouped by whose move it is | Today's columns, always 280 px wide |
| Idea and job windows | Document and conversation side by side | One scrolling thread | A full page, one step at a time |

Narrowest card, and how far the board scrolls sideways, on the busy board (every column in use), measured with Playwright:

| Window | A | B | C |
| --- | --- | --- | --- |
| 1280 px | 202 px, scrolls 336 px | 233 px, no scroll | 262 px, scrolls 784 px |
| 1500 px | 202 px, scrolls 116 px | 279 px, no scroll | 262 px, scrolls 564 px |
| 1920 px | 243 px, no scroll | 290 px, no scroll | 262 px, scrolls 144 px |
| 2560 px | 335 px, no scroll | 294 px, no scroll | 262 px, no scroll |

In all three, Confirm brief and Send are visible at 1500 x 900 without scrolling. Phone width stacks A and B; C scrolls sideways.

**Recommended:** B's board with A's windows. B is the only board that shows everything without sideways scrolling at 1280 to
1920 px, and it puts what needs a decision first. Its cost is the familiar left-to-right order. A's window keeps the document
and the conversation in view together, at the cost of two scroll areas, side by side instead of stacked as today.
