import { fireEvent, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { fakeServer, find, job, renderApp, writes } from '@/test/server'

afterEach(() => vi.unstubAllGlobals())

// Spec 32 (contract, "The Epics page"): flagboard's shape, as its closed sessions S-023..S-028 left it.
const product = {
  features: [
    { k: 1, heading: 'Apps list', text: 'x', idea: 'I-041' },
    { k: 2, heading: 'Flag grid', text: 'y', idea: 'I-042' },
    { k: 3, heading: 'Toggle a flag', text: 'Switch it on and off.', idea: null },
  ],
  next: 3, home: null,
}
const board = (gridStatus = 'drafting', gridJob = 'build') => ({
  jobs: [job('J-049', 'done', { idea: 'I-040', kind: 'bootstrap' }), job('J-052', gridJob, { idea: 'I-042' }),
    job('J-053', gridJob === 'done' ? 'done' : 'backlog', { idea: 'I-042' }),
    job('J-054', 'done', { idea: 'I-044' }), job('J-055', 'ready', { idea: 'I-044' })],
  ideas: [
    { id: 'I-040', text: 'flagboard', status: 'drafting', target: 'kamabery/flagboard', kind: 'repo', jobs: ['J-049'],
      features: [{ heading: 'Apps list', idea: 'I-041' }, { heading: 'Flag grid', idea: 'I-042' }] },
    { id: 'I-042', text: 'Flag grid', status: gridStatus, target: 'kamabery/flagboard', from: 'I-040', feature: 'Flag grid', jobs: ['J-052', 'J-053'] },
    { id: 'I-044', text: 'Flagboard UI polish', status: 'drafting', target: 'kamabery/flagboard', jobs: ['J-054', 'J-055'] },
    { id: 'I-030', text: 'recipebox', status: 'done', target: 'kamabery/recipebox', kind: 'repo', jobs: [], features: [] },
  ],
})
const routes = { 'GET /api/ideas/I-040/product': product }
const openTab = async () => fireEvent.click(await find('[data-view="epics"]'))
const at = (hash: string) => history.replaceState(null, '', `/${hash}`)

describe('the epics table', () => {
  it('has a group per open epic, with a row per feature: its state, its specs and their PRs', async () => {
    fakeServer(routes, board())
    const r = renderApp()
    await openTab()
    expect(location.hash).toBe('#epics')
    await find('[data-epic="I-040"] [data-feature="3"]')
    expect(r.$$('#epics thead th').map((x) => x.textContent)).toEqual(['Feature', 'Status', 'Specs'])
    expect(r.$('[data-epic="I-040"]')).toHaveTextContent('1 of 3 done')
    expect(r.$$('[data-epic="I-040"] tr[data-feature]').map((f) => `${f.dataset.feature}:${f.dataset.state}`)).toEqual(['1:done', '2:in flight', '3:next'])
    expect(r.$('[data-feature="2"]')).toHaveTextContent('J-052 building')
    expect(r.$$('[data-feature="2"] [data-spec]').map((x) => `${x.dataset.spec}:${x.dataset.stage}`)).toEqual(['J-052:build', 'J-053:backlog'])
    expect(r.$('#epics')).not.toHaveTextContent('Switch it on and off.')
    expect(r.$('[data-epic="I-030"]')).toBeNull()
    fireEvent.click(r.$('[data-spec="J-052"] button')!)
    await waitFor(() => expect(r.$('#modal')).toHaveTextContent('J-052'))
  })

  it('has the specs of a spec epic as its rows, and opens its idea', async () => {
    fakeServer(routes, board())
    const r = renderApp()
    await openTab()
    await find('[data-epic="I-044"]')
    expect(r.$$('[data-epic="I-044"] [data-spec]').map((x) => `${x.dataset.spec}:${x.dataset.stage}`)).toEqual(['J-054:done', 'J-055:ready'])
    expect(r.$('[data-epic="I-044"]')).toHaveTextContent('1 of 2 done')
    expect(r.$('[data-epic="I-044"] [data-implement]')).toBeNull()
    fireEvent.click(r.$('[data-epic="I-044"] [data-open-idea]')!)
    await waitFor(() => expect(r.$('#modal')).toHaveTextContent('I-044'))
  })

  it('shows closed epics behind Show closed', async () => {
    fakeServer(routes, board())
    renderApp()
    await openTab()
    fireEvent.click(await find('[data-show-closed]'))
    expect(await find('[data-epic="I-030"]')).toHaveTextContent('recipebox')
  })

  it('counts the epics waiting on you on the menu, and marks the group', async () => {
    fakeServer(routes, board('done', 'done'))
    const r = renderApp()
    await waitFor(() => expect(r.$('[data-view="epics"]')).toHaveTextContent('Epics (1)'))
    await openTab()
    expect(await find('[data-epic="I-040"]')).toHaveAttribute('data-wait', 'you')
    expect(r.$('[data-epic="I-040"] [data-implement]')).toHaveTextContent('Implement Toggle a flag')
  })

  it('reads plain Epics while the epic has work in flight', async () => {
    fakeServer(routes, board())
    const r = renderApp()
    await openTab()
    await waitFor(() => expect(r.$('[data-epic="I-040"]')).toHaveTextContent('1 of 3 done'))
    expect(r.$('[data-view="epics"]')).toHaveTextContent(/^Epics$/)
  })
})

describe('the page of one feature', () => {
  it('opens from its link in the table, and the breadcrumb and Back return to it', async () => {
    fakeServer(routes, board())
    const r = renderApp()
    await openTab()
    const link = await find('[data-feature="3"] a')
    expect(link).toHaveTextContent('Toggle a flag')
    fireEvent.click(link)
    const page = await find('[data-feature-page="3"]')
    expect(location.hash).toBe('#epics/I-040/3')
    expect(page).toHaveTextContent('Switch it on and off.')
    expect(r.$$('[data-breadcrumb] li').map((x) => x.textContent)).toEqual(['Epics', 'flagboard', 'Toggle a flag'])
    expect(r.$('tr[data-feature]')).toBeNull()
    fireEvent.click(r.$('[data-breadcrumb] a')!)
    await find('tr[data-feature="3"]')
    expect(location.hash).toBe('#epics')
    history.back()
    await find('[data-feature-page="3"]')
  })

  it('opens from a link, with its specs, whose jobs open; a started one has no Edit', async () => {
    at('#epics/I-040/2')
    fakeServer(routes, board())
    const r = renderApp()
    const page = await find('[data-feature-page="2"]')
    expect(page).toHaveAttribute('data-state', 'in flight')
    expect(r.$$('[data-spec]').map((x) => `${x.dataset.spec}:${x.dataset.stage}`)).toEqual(['J-052:build', 'J-053:backlog'])
    expect(r.$('[data-edit-feature]')).toBeNull()
    expect(r.$('[data-implement]')).toBeNull()
    fireEvent.click(r.$('[data-spec="J-052"] button')!)
    await waitFor(() => expect(r.$('#modal')).toHaveTextContent('J-052'))
  })

  it('implements the next feature from its page', async () => {
    at('#epics/I-040/3')
    const s = fakeServer(routes, board('done', 'done'))
    const r = renderApp()
    fireEvent.click(await find('[data-feature-page="3"] [data-implement]'))
    await waitFor(() => expect(writes(s)).toContainEqual({ method: 'POST', url: '/api/ideas/I-040/implement', body: {} }))
    expect(r.$('[data-dismiss]')).toBeNull()
  })

  it('changes a feature nothing has started, and shows the new text', async () => {
    at('#epics/I-040/3')
    let now = product
    const s = fakeServer({ ...routes, 'GET /api/ideas/I-040/product': () => now, 'POST /api/ideas/I-040/feature': () => {
      now = { ...product, features: [...product.features.slice(0, 2), { k: 3, heading: 'Flip a flag', text: 'One click.', idea: null }] }
      return { ok: true, message: 'feature saved' }
    } }, board())
    const r = renderApp()
    fireEvent.click(await find('[data-edit-feature]'))
    expect(r.$('[data-feature-heading]')).toHaveValue('Toggle a flag')
    fireEvent.change(r.$('[data-feature-heading]')!, { target: { value: 'Flip a flag' } })
    fireEvent.change(r.$('[data-feature-text]')!, { target: { value: 'One click.' } })
    fireEvent.click(r.$('[data-save-feature]')!)
    await waitFor(() => expect(r.$('[data-feature-page="3"]')).toHaveTextContent('One click.'))
    expect(r.$('[data-feature-heading]')).toBeNull()
    expect(writes(s).map((w) => w.body)).toEqual([{ feature: 'Toggle a flag', heading: 'Flip a flag', text: 'One click.' }])
  })

  it('asks twice before it deletes a feature, then goes back to the table', async () => {
    at('#epics/I-040/3')
    const s = fakeServer({ ...routes, 'POST /api/ideas/I-040/feature': { ok: true, message: 'feature deleted' } }, board())
    renderApp()
    fireEvent.click(await find('[data-delete-feature]'))
    expect(writes(s)).toEqual([])
    fireEvent.click(await find('[data-confirm-delete]'))
    await find('[data-epic="I-040"]')
    expect(location.hash).toBe('#epics')
    expect(writes(s).map((w) => w.body)).toEqual([{ feature: 'Toggle a flag', delete: true }])
  })

  it('stays on the page when a delete is refused', async () => {
    at('#epics/I-040/3')
    fakeServer({ ...routes, 'POST /api/ideas/I-040/feature': { ok: false, message: 'S-031 is working on it' } }, board())
    const r = renderApp()
    fireEvent.click(await find('[data-delete-feature]'))
    fireEvent.click(await find('[data-confirm-delete]'))
    await waitFor(() => expect(document.body).toHaveTextContent('S-031 is working on it'))
    expect(r.$('[data-feature-page="3"]')).toBeInTheDocument()
  })

  it('says so when the epic or the feature is gone', async () => {
    at('#epics/I-999/1')
    fakeServer(routes, board())
    const r = renderApp()
    await waitFor(() => expect(r.$('#epics')).toHaveTextContent('I-999 is not on the board'))
    location.hash = '#epics/I-040/9'
    await waitFor(() => expect(r.$('#epics')).toHaveTextContent('flagboard has no feature 9'))
  })

  it('leaves the address clean on another tab', async () => {
    at('#epics/I-040/3')
    fakeServer(routes, board())
    renderApp()
    fireEvent.click(await find('[data-view="board"]'))
    await find('#board')
    expect(location.hash).toBe('')
  })
})

it('labels a feature in Ideas with its epic, and keeps the repo idea off the board', async () => {
  fakeServer(routes, board())
  const r = renderApp()
  expect(await find('[data-idea="I-042"]')).toHaveTextContent('flagboard · Flag grid')
  expect(r.$('[data-idea="I-040"]')).toBeNull()
  expect(await find('[data-idea="I-044"]')).toBeInTheDocument()
})
