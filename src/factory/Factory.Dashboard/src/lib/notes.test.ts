import { describe, expect, it } from 'vitest'
import { openNotes, withNotes } from './notes'

describe('openNotes', () => {
  it('takes each bullet of ## Notes whole, and nothing from the other sections', () => {
    const review = 'Verdict: PASS\r\n\r\n## Findings\nNone.\n- not this\n\n## Notes\n<!-- one bullet each -->\n### Differences\n- The toggle is below the list.\n  Move it up.\n* The chip is beside the title.\n\nprose\n\n## Checked\n- Matches: the header'
    expect(openNotes(review)).toEqual(['The toggle is below the list. Move it up.', 'The chip is beside the title.'])
  })
  it.each([null, '', 'Verdict: PASS', '## Notes\nNone.', '## Notes\n- None.\n- none'])('has none in %j', (text) => expect(openNotes(text)).toEqual([]))
})

describe('withNotes', () => {
  it("adds the ticked notes under the human's own words, with who raised each", () => {
    expect(withNotes('Fix undo', [{ role: 'ui', text: 'Move the toggle' }])).toBe('Fix undo\n\nAlso fix these notes from the reviews:\n- [ui] Move the toggle')
  })
  it('leaves the note alone with none ticked', () => expect(withNotes('Fix undo', [])).toBe('Fix undo'))
})
