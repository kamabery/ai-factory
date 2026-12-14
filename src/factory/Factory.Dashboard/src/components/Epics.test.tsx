import { fireEvent, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { fakeServer, find, job, renderApp } from '@/test/server'

afterEach(() => vi.unstubAllGlobals())

// Spec 32 (contract, "The Epics page"): flagboard's shape, as its closed sessions S-023..S-028 left it.
const product = {
  features: [
    { k: 1, heading: 'Apps list', text: 'x', idea: 'I-041' },
    { k: 2, heading: 'Flag grid', text: 'y', idea: 'I-042' },
    { k: 3, heading: 'Toggle a flag', text: 'z', idea: null },
  ],
  next: 3, home: null,
}
const board = (gridStatus = 'drafting', gridJob = 'build') => ({
  jobs: [job('J-049', 'done', { idea: 'I-040', kind: 'bootstrap' }), job('J-052', gridJob, { idea: 'I-042' }), job('J-053', gridJob === 'done' ? 'done' : 'backlog', { idea: 'I-042' }),
    job('J-054', 'done', { idea: 'I-044' }), job('J-055', 'ready', { idea: 'I-044' })],
  ideas: [
    { id: 'I-040', text: 'flagboard', status: 'drafting', target: 'kamabery/flagboard', kind: 'repo', jobs: ['J-049'],
      features: [{ heading: 'Apps list', idea: 'I-041' }, { heading: 'Flag grid', idea: 'I-042' }] },
    { id: 'I-042', text: 'Flag grid', status: gridStatus, target: 'kamabery/flagboard', from: 'I-040', feature: 'Flag grid', jobs: ['J-052', 'J-053'] },
    { id: 'I-044', text: 'Flagboard UI polish', status: 'drafting', target: 'kamabery/flagboard', jobs: ['J-054', 'J-055'] },
    { id: 'I-030', text: 'recipebox', status: 'done', target: 'kamabery/recipebox', kind: 'repo', jobs: [], features: [] },
  ],
})

describe('the Epics page', () => {
  it('lists each feature with its state, nests a multi-spec feature, and lists a spec epic', async () => {
    fakeServer({ 'GET /api/ideas/I-040/product': product }, board())
    renderApp()
    fireEvent.click(await find('[data-view="epics"]'))
    const card = await find('[data-epic="I-040"]')
    expect(card).toHaveTextContent('flagboard')
    await waitFor(() => expect([...card.querySelectorAll<HTMLElement>('[data-feature]')].map((r) => `${r.dataset.feature}:${r.dataset.state}`))
      .toEqual(['1:done', '2:building', '3:next']))
    expect(card.querySelector('[data-feature="2"]')).toHaveTextContent('J-052')
    expect([...card.querySelectorAll<HTMLElement>('[data-feature="2"] [data-spec]')].map((r) => r.dataset.spec)).toEqual(['J-052', 'J-053'])
    const specs = await find('[data-epic="I-044"]')
    expect([...specs.querySelectorAll<HTMLElement>('[data-spec]')].map((r) => `${r.dataset.spec}:${r.dataset.stage}`)).toEqual(['J-054:done', 'J-055:ready'])
    expect(document.querySelector('[data-epic="I-030"]')).toBeNull()
  })

  it('shows done epics behind Show closed', async () => {
    fakeServer({ 'GET /api/ideas/I-040/product': product }, board())
    renderApp()
    fireEvent.click(await find('[data-view="epics"]'))
    fireEvent.click(await find('[data-show-closed]'))
    expect(await find('[data-epic="I-030"]')).toHaveTextContent('done')
  })

  it('counts the epics waiting on you on the menu, and marks the card', async () => {
    fakeServer({ 'GET /api/ideas/I-040/product': product }, board('done', 'done'))
    renderApp()
    await waitFor(async () => expect(await find('[data-view="epics"]')).toHaveTextContent('Epics (1)'))
    fireEvent.click(await find('[data-view="epics"]'))
    expect(await find('[data-epic="I-040"]')).toHaveAttribute('data-wait', 'you')
  })

  it('reads plain Epics while the epic has work in flight', async () => {
    fakeServer({ 'GET /api/ideas/I-040/product': product }, board())
    renderApp()
    fireEvent.click(await find('[data-view="epics"]'))
    await find('[data-epic="I-040"] [data-feature="3"]')
    expect(await find('[data-view="epics"]')).toHaveTextContent(/^Epics$/)
  })

  it('labels a feature in Ideas with its epic, and keeps the repo idea off the board', async () => {
    fakeServer({ 'GET /api/ideas/I-040/product': product }, board())
    const r = renderApp()
    expect(await find('[data-idea="I-042"]')).toHaveTextContent('flagboard · Flag grid')
    expect(r.$('[data-idea="I-040"]')).toBeNull()
    expect(await find('[data-idea="I-044"]')).toBeInTheDocument()
  })
})
