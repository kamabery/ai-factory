import { fireEvent, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { fakeServer, find, job, renderApp, writes } from '@/test/server'

afterEach(() => vi.unstubAllGlobals())

const item = (name: string, extra = {}) => ({ name, lookFor: `look for ${name}`, app: null, on: true, by: null, reason: null, at: null, standard: true, ...extra })
const list = () => ({
  items: [
    item('async', { on: false }), item('query-cost'),
    item('link-bar', { standard: false, by: 'J-070', reason: 'A person found it.' }),
    item('money', { standard: false, by: 'human', reason: 'It rounds.', app: 'sim/shop' }),
    item('tax', { standard: false, by: 'human', app: 'sim/books' }),
  ],
  proposals: [
    { id: 'C-1', change: 'reword', name: 'query-cost', lookFor: 'A query per row of a list that grows', reason: 'Noise.', by: 'J-071', at: 't' },
    { id: 'C-2', change: 'remove', name: 'link-bar', lookFor: null, reason: 'Covered.', by: 'J-074', at: 't' },
  ],
})

async function openTab(routes = {}) {
  const calls = fakeServer({ 'GET /api/checklist': list(), ...routes }, { jobs: [job('J-1', 'done', { target: 'sim/new' })], ideas: [] })
  const r = renderApp()
  fireEvent.click(await find('#views [data-view="checklist"]'))
  await find('[data-item="async"]')
  return { ...r, calls }
}
const row = (n: string) => document.querySelector<HTMLElement>(`[data-item="${n}"]`)!
const within = (n: string, sel: string) => row(n).querySelector<HTMLElement>(sel)

describe('the Checklist tab', () => {
  it('counts what waits for you in the menu, on every page', async () => {
    fakeServer({ 'GET /api/checklist': list() })
    const { $ } = renderApp()
    await waitFor(() => expect($('[data-view="checklist"]')).toHaveTextContent('Checklist (2)'))
  })

  it('lists every item: on or off, for which app, who added it and why', async () => {
    const { $$ } = await openTab()
    expect($$('[data-item]').map((e) => e.dataset.item)).toEqual(['async', 'query-cost', 'link-bar', 'money', 'tax'])
    expect(within('async', '[role="switch"]')).not.toBeChecked()
    expect(within('query-cost', '[role="switch"]')).toBeChecked()
    expect(row('link-bar')).toHaveTextContent('J-070: A person found it.')
    expect(row('money')).toHaveTextContent('only shop')
    expect(row('money')).toHaveTextContent('You: It rounds.')
    expect(within('async', '[data-remove]')).toBeNull()
    expect(within('money', '[data-remove]')).not.toBeNull()
  })

  it("a filter shows what one app's review gets", async () => {
    const { $, $$ } = await openTab()
    fireEvent.change($('[data-filter]')!, { target: { value: 'sim/shop' } })
    expect($$('[data-item]').map((e) => e.dataset.item)).toEqual(['async', 'query-cost', 'link-bar', 'money'])
  })

  it('a proposal shows the old line and the new one, and you accept or reject it', async () => {
    const { $, calls } = await openTab()
    expect($('[data-proposal="C-1"]')).toHaveTextContent('look for query-cost')
    expect($('[data-proposal="C-1"]')).toHaveTextContent('A query per row of a list that grows')
    expect($('[data-proposal="C-1"]')).toHaveTextContent('J-071: Noise.')
    fireEvent.click($('[data-proposal="C-1"] [data-accept]')!)
    fireEvent.click($('[data-proposal="C-2"] [data-reject]')!)
    await waitFor(() => expect(writes(calls)).toEqual([
      { method: 'POST', url: '/api/checklist', body: { action: 'accept', id: 'C-1' } },
      { method: 'POST', url: '/api/checklist', body: { action: 'reject', id: 'C-2' } },
    ]))
  })

  it('with nothing waiting there is no such section and no count', async () => {
    const { $ } = await openTab({ 'GET /api/checklist': { ...list(), proposals: [] } })
    expect($('[data-waiting]')).toBeNull()
    expect($('[data-view="checklist"]')?.textContent).toBe('Checklist')
  })

  it('an item is switched, removed and reworded', async () => {
    const { calls } = await openTab()
    fireEvent.click(within('async', '[role="switch"]')!)
    fireEvent.click(within('money', '[data-remove]')!)
    fireEvent.click(within('query-cost', '[data-edit]')!)
    const look = await find('[data-item="query-cost"] [name="text"]')
    expect(look).toHaveValue('look for query-cost')
    expect(look).toHaveFocus()
    fireEvent.change(look, { target: { value: 'new line' } })
    fireEvent.submit(look.closest('form')!)
    await waitFor(() => expect(within('query-cost', 'form')).toBeNull())
    expect(within('query-cost', '[data-edit]')).toHaveFocus()
    expect(writes(calls).map((w) => w.body)).toEqual([
      { action: 'on', name: 'async' }, { action: 'remove', name: 'money' },
      { action: 'reword', name: 'query-cost', text: 'new line', reason: '' },
    ])
  })

  it('an item is added for one app; a refusal keeps what was typed and says why; Esc closes only its own form', async () => {
    let ok = false
    const { $, calls } = await openTab({ 'POST /api/checklist': () => (ok ? { ok: true, message: '' } : { ok: false, message: 'checklist refused: async is already on the checklist' }) })
    fireEvent.click($('[data-add]')!)
    const form = await find('[data-add-form]')
    const field = (n: string) => form.querySelector<HTMLInputElement>(`[name="${n}"]`)!
    expect([...field('app').querySelectorAll('option')].map((o) => o.value)).toEqual(['', 'sim/books', 'sim/new', 'sim/shop'])
    fireEvent.change(field('name'), { target: { value: 'async' } })
    fireEvent.change(field('text'), { target: { value: 'x' } })
    fireEvent.change(field('app'), { target: { value: 'sim/new' } })
    fireEvent.change(field('reason'), { target: { value: 'why' } })
    fireEvent.submit(form)
    await waitFor(() => expect(form.querySelector('[role="alert"]')?.textContent).toBe('async is already on the checklist'))
    expect(field('text')).toHaveValue('x')
    fireEvent.click(within('query-cost', '[data-edit]')!)
    fireEvent.keyDown(await find('[data-item="query-cost"] [name="text"]'), { key: 'Escape' })
    expect(within('query-cost', 'form')).toBeNull()
    expect(field('text')).toHaveValue('x')
    ok = true
    fireEvent.submit(form)
    await waitFor(() => expect($('[data-add-form]')).toBeNull())
    expect(writes(calls).at(-1)!.body).toEqual({ action: 'add', name: 'async', text: 'x', app: 'sim/new', reason: 'why' })
  })

  it('a poll that fails keeps the list and what is being typed; with nothing yet it says so', async () => {
    let down = false
    await openTab({ 'GET /api/checklist': () => (down ? undefined : list()) })
    fireEvent.click(within('query-cost', '[data-edit]')!)
    const look = await find('[data-item="query-cost"] [name="text"]')
    fireEvent.change(look, { target: { value: 'half typed' } })
    down = true
    await new Promise((r) => setTimeout(r, 3500))
    expect(within('query-cost', '[name="text"]')).toHaveValue('half typed')
  }, 10_000)

  it('a list that cannot be read says so, and does not look empty', async () => {
    fakeServer({ 'GET /api/checklist': undefined })
    const { $ } = renderApp()
    fireEvent.click(await find('#views [data-view="checklist"]'))
    await waitFor(() => expect($('#checklist')).toHaveTextContent('The checklist cannot be read'))
    expect($('[data-add]')).toBeNull()
  })

  it('removing the last item of the filtered app shows every item again', async () => {
    let gone = false
    const { $, $$ } = await openTab({
      'GET /api/checklist': () => ({ ...list(), items: list().items.filter((i) => !gone || i.name !== 'money') }),
      'POST /api/checklist': () => { gone = true; return { ok: true, message: '' } },
    })
    fireEvent.change($('[data-filter]')!, { target: { value: 'sim/shop' } })
    fireEvent.click(within('money', '[data-remove]')!)
    await waitFor(() => expect($$('[data-item]').map((e) => e.dataset.item)).toEqual(['async', 'query-cost', 'link-bar', 'tax']))
    expect($('[data-filter]')).toHaveValue('')
  })

  it('a refused switch says why', async () => {
    const { $ } = await openTab({ 'POST /api/checklist': { ok: false, message: 'the board is busy' } })
    fireEvent.click(within('async', '[role="switch"]')!)
    await waitFor(() => expect($('#toast')).toHaveTextContent('the board is busy'))
  })
})

describe('the deep review on a card and in the job window', () => {
  const reviews = { security: 'PASS', code: 'PASS', ux: 'PASS', ui: 'PASS' }
  it('says what it asked for, or that it did not finish, and why', async () => {
    fakeServer({}, { jobs: [
      job('J-1', 'ready', { reviews, deepReview: { status: 'done', round: 1, verdict: 'PASS' } }),
      job('J-2', 'build', { round: 2, deepReview: { status: 'done', round: 1, verdict: 'CHANGES' } }),
      job('J-3', 'ready', { reviews, deepReview: { status: 'unfinished', round: 1, verdict: null, detail: 'Reached maximum budget ($3)' } }),
    ], ideas: [] })
    const { $ } = renderApp()
    await find('[data-card="J-1"]')
    expect($('[data-card="J-1"] [data-reviews]')).toHaveTextContent('all 5 reviews passed')
    expect($('[data-card="J-1"] [data-deep]')).toBeNull()
    expect($('[data-card="J-2"] [data-deep]')).toHaveTextContent('deep:CHANGES')
    expect($('[data-card="J-3"] [data-reviews]')).toHaveTextContent('all 4 reviews passed')
    expect($('[data-card="J-3"] [data-deep]')).toHaveTextContent('deep review did not finish')
    expect($('[data-card="J-3"] [data-deep]')).toHaveAttribute('title', 'Reached maximum budget ($3)')
    fireEvent.click($('[data-card="J-3"]')!)
    expect(await find('[data-review-fact="deep"]')).toHaveTextContent('deep: did not finish: Reached maximum budget ($3)')
  })

  it('says that it is running, and marks nothing on the card yet', async () => {
    fakeServer({}, { jobs: [job('J-1', 'review', { reviews, deepReview: { status: 'running', round: 1, verdict: null, detail: null } })], ideas: [] })
    const { $ } = renderApp()
    fireEvent.click(await find('[data-card="J-1"]'))
    expect(await find('[data-review-fact="deep"]')).toHaveTextContent(/^deep: running$/)
    expect($('[data-card="J-1"] [data-deep]')).toBeNull()
  })
})
