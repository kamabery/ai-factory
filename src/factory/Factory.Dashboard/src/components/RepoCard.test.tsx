import { fireEvent, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { fakeServer, find, job, renderApp, writes } from '@/test/server'
import type { Board } from '@/lib/types'

afterEach(() => { vi.unstubAllGlobals(); history.replaceState(null, '', '/') })

const product = (next: number | null, ideas: (string | null)[] = [null, null]) => ({
  features: [
    { k: 1, heading: 'Add a todo', text: 'Type it in.', idea: ideas[0] },
    { k: 2, heading: 'Share a list', text: 'With a friend.', idea: ideas[1] },
  ],
  next, home: '- Home: redirect: /todos',
})

const repoSession = (phase: object) => ({
  id: 'S-1', kind: 'repo', idea: 'I-1', bootstrap: 'J-1', text: 'a todo app', target: 'sim/todo', status: 'idle', newTarget: true, phase,
})

const board = (ideaStatus = 'drafting') => ({
  jobs: [job('J-1', ideaStatus === 'drafting' ? 'done' : 'build', { idea: 'I-1', kind: 'bootstrap' })],
  ideas: [{ id: 'I-1', text: 'a todo app', status: ideaStatus, target: 'sim/todo', kind: 'repo', features: [], jobs: ['J-1'] }],
})

// Spec 22: a New repo idea's card in Ideas runs Grill → Scaffold → Review; spec 32: once merged it leaves Ideas, and
// its group under Epics starts each feature.
describe('the repo card', () => {
  it('is marked New repo and shows its steps with the current one lit', async () => {
    fakeServer({ 'GET /api/sessions': [repoSession({ name: 'scaffold', job: 'J-1', stage: 'build', pr: null })] }, board('waiting'))
    const r = renderApp()
    const card = await find('[data-session="S-1"]')
    expect(card.querySelector('[data-repo-chip]')).toHaveTextContent('New repo')
    expect([...card.querySelectorAll('[data-repo-step]')].map((s) => `${s.textContent}:${(s as HTMLElement).dataset.state}`))
      .toEqual(['Grill:done', 'Scaffold:now', 'Review:todo', 'Merged:todo'])
    expect(r.$('[data-implement]')).toBeNull()
  })

  // Spec 30 (P1 found it): a repo session making its prototype lights Prototype, in the Prototype column, and keeps the
  // step once the idea's prototype is approved.
  it('shows Prototype among its steps, lit, while it makes the prototype', async () => {
    fakeServer({ 'GET /api/sessions': [repoSession({ name: 'prototype', files: 0 })] }, board('waiting'))
    renderApp()
    const card = await find('[data-column="prototype"] [data-session="S-1"]')
    const steps = (c: Element) => [...c.querySelectorAll('[data-repo-step]')].map((s) => `${s.textContent}:${(s as HTMLElement).dataset.state}`)
    expect(steps(card)).toEqual(['Grill:done', 'Prototype:now', 'Scaffold:todo', 'Review:todo', 'Merged:todo'])
  })

  it('keeps Prototype done once the idea has an approved prototype', async () => {
    const b = board('waiting')
    Object.assign(b.ideas[0], { prototype: 'approved' })
    fakeServer({ 'GET /api/sessions': [repoSession({ name: 'scaffold', job: 'J-1', stage: 'build', pr: null })] }, b)
    renderApp()
    const card = await find('[data-session="S-1"]')
    expect([...card.querySelectorAll('[data-repo-step]')].map((s) => `${s.textContent}:${(s as HTMLElement).dataset.state}`))
      .toEqual(['Grill:done', 'Prototype:done', 'Scaffold:now', 'Review:todo', 'Merged:todo'])
  })

  it('leaves Ideas once merged, with no Implement there', async () => {
    fakeServer({ 'GET /api/sessions': [repoSession({ name: 'merged' })], 'GET /api/ideas/I-1/product': product(1) }, board())
    const r = renderApp()
    await find('[data-column="ideas"]')
    await waitFor(() => expect(r.$('[data-session="S-1"]')).toBeNull())
    expect(r.$('[data-idea="I-1"]')).toBeNull()
  })

  // Spec 40: Kurt approved taskgantt's prototype, its last setup step, and its card was gone without a word.
  const moving = (b = board(), other: object[] = []) => {
    let phase: object = { name: 'prototype', files: 3 }
    const state = { ideas: b.ideas }
    fakeServer({
      'GET /api/sessions': () => [repoSession(phase), ...other],
      'GET /state/board.json': () => ({ ...b, ideas: state.ideas }),
      'GET /api/ideas/I-1/product': product(1),
    }, b)
    return { finish: () => { phase = { name: 'merged' } }, state }
  }

  it('leaving the board for Epics takes the human there and says so', async () => {
    const { finish } = moving()
    const r = renderApp()
    await find('[data-column="prototype"] [data-session="S-1"]')
    expect(r.$('#toast')).toHaveTextContent(/^$/)
    finish()
    await waitFor(() => expect(r.$('#epics [data-epic="I-1"]')).toBeInTheDocument(), { timeout: 4000 })
    expect(location.hash).toBe('#epics')
    expect(r.$('#toast')).toHaveTextContent('todo is on the Epics page now. Implement its first feature there.')
    expect(r.$('#toast')).toHaveAttribute('data-sticky')
    // Once: going back to the board stays there.
    fireEvent.click(await find('[data-view="board"]'))
    await new Promise((done) => setTimeout(done, 1800))
    expect(location.hash).toBe('')
  })

  it('leaving the board while another card is open only says so', async () => {
    const { finish } = moving(board(), [{ id: 'S-2', text: 'Something else', target: 'sim/x', status: 'idle', phase: { name: 'brief' } }])
    const r = renderApp()
    fireEvent.click(await find('[data-session="S-2"]'))
    await find('#modal')
    finish()
    await waitFor(() => expect(r.$('#toast')).toHaveTextContent('todo is on the Epics page now'), { timeout: 4000 })
    expect(location.hash).toBe('')
    expect(r.$('#modal')).toBeInTheDocument()
  })

  it('a brief confirmed as an epic is announced too; epics there at load are not, nor after an outage', async () => {
    const b = board()
    const { finish, state } = moving(b)
    finish()
    const r = renderApp()
    await waitFor(() => expect(r.$('[data-view="epics"]')).toHaveTextContent('Epics (1)'))
    const before = state.ideas
    state.ideas = []
    await waitFor(() => expect(r.$('[data-view="epics"]')).toHaveTextContent(/^Epics$/), { timeout: 4000 })
    state.ideas = before
    await waitFor(() => expect(r.$('[data-view="epics"]')).toHaveTextContent('Epics (1)'), { timeout: 4000 })
    expect(location.hash).toBe('')
    state.ideas = [...before, { id: 'I-9', text: 'Sharing', status: 'drafting', target: 'sim/todo', kind: 'epic', features: [], jobs: [] }]
    await waitFor(() => expect(r.$('#toast')).toHaveTextContent('Sharing is on the Epics page now'), { timeout: 4000 })
    expect(location.hash).toBe('#epics')
  })

  it('a failed read of the sessions announces nothing', async () => {
    let down = false
    fakeServer({ 'GET /api/sessions': () => (down ? '' : [repoSession({ name: 'prototype', files: 3 })]), 'GET /api/ideas/I-1/product': product(1) }, board())
    const r = renderApp()
    await find('[data-column="prototype"] [data-session="S-1"]')
    down = true
    await waitFor(() => expect(r.$('[data-session="S-1"]')).toBeNull(), { timeout: 4000 })
    expect(r.$('#toast')).toHaveTextContent(/^$/)
    expect(location.hash).toBe('')
  })

  it('opens its approved prototype from the Epics page', async () => {
    const b = board()
    Object.assign(b.ideas[0], { prototype: 'approved' })
    fakeServer({ 'GET /api/ideas/I-1/product': product(1) }, b)
    renderApp()
    fireEvent.click(await find('[data-view="epics"]'))
    const open = await find('[data-epic="I-1"] [data-open-prototype]')
    expect(open).toHaveTextContent('Open prototype')
    expect(open).toHaveAttribute('href', '/api/ideas/I-1/prototype/index.html')
  })

  it('on the Epics table offers Implement first feature, which opens the feature session', async () => {
    const calls = fakeServer({
      'GET /api/sessions': [repoSession({ name: 'merged' })],
      'GET /api/ideas/I-1/product': product(1),
      'POST /api/ideas/I-1/implement': { ok: true, message: 'S-2' },
      'GET /state/sessions/S-2/session.json': { id: 'S-2', text: 'Add a todo', status: 'running', target: 'sim/todo', from: 'I-1', feature: 'Add a todo' },
    }, board())
    renderApp()
    fireEvent.click(await find('[data-view="epics"]'))
    const button = await find('[data-epic="I-1"] [data-implement]')
    expect(button).toHaveTextContent('Implement first feature')
    expect(button).toHaveAttribute('data-cta')
    expect(button).toHaveClass('w-full', 'bg-brand')
    fireEvent.click(button)
    await waitFor(() => expect(writes(calls)).toContainEqual({ method: 'POST', url: '/api/ideas/I-1/implement', body: {} }))
    await waitFor(() => expect(document.querySelector('#modal')).toHaveTextContent('S-2'))
    // Spec 37: the feature's card is on the board, so the dashboard goes there and opens it.
    expect(await find('[data-column="ideas"]')).toBeInTheDocument()
    expect(location.hash).toBe('')
  })

  it('names a later feature, and Dismiss closes the repo idea', async () => {
    const calls = fakeServer({ 'GET /api/ideas/I-1/product': product(2, ['I-2', null]) }, board())
    renderApp()
    fireEvent.click(await find('[data-view="epics"]'))
    expect(await find('[data-epic="I-1"] [data-implement]')).toHaveTextContent('Implement Share a list')
    fireEvent.click(await find('[data-epic="I-1"] [data-dismiss]'))
    await waitFor(() => expect(writes(calls)).toContainEqual({ method: 'POST', url: '/api/ideas/I-1/dismiss', body: {} }))
  })

  it('shows the open feature session in place of Implement, on its row too', async () => {
    fakeServer({
      'GET /api/sessions': [{ id: 'S-2', from: 'I-1', feature: 'Add a todo', text: 'Add a todo', target: 'sim/todo', status: 'idle', phase: { name: 'brief' } }],
      'GET /api/ideas/I-1/product': product(1),
    }, board())
    const r = renderApp()
    fireEvent.click(await find('[data-view="epics"]'))
    const open = await find('[data-epic="I-1"] [data-feature-open]')
    expect(open).toHaveTextContent('S-2 is working on Add a todo')
    expect(open).toHaveClass('w-full', 'bg-brand')
    expect(r.$('[data-epic="I-1"] [data-implement]')).toBeNull()
    expect(await find('[data-epic="I-1"] [data-feature="1"]')).toHaveAttribute('data-state', 'in session')
  })

  // Spec 40, U1: Not yet keeps the session open; the next feature can start all the same, as before it.
  it('offers the next feature while the last one has only Not yet specs, and not while one is undecided', async () => {
    const b: Board = board()
    b.ideas.push({ id: 'I-2', text: 'Add a todo', status: 'drafting', target: 'sim/todo', from: 'I-1', feature: 'Add a todo' })
    b.jobs.push(job('J-9', 'backlog', { idea: 'I-2' }))
    let undecided = 2
    fakeServer({
      'GET /api/sessions': () => [{ id: 'S-2', idea: 'I-2', from: 'I-1', feature: 'Add a todo', text: 'Add a todo', target: 'sim/todo', status: 'idle', phase: { name: 'specs', undecided } }],
      'GET /api/ideas/I-1/product': product(2, ['I-2', null]),
    }, b)
    const r = renderApp()
    fireEvent.click(await find('[data-view="epics"]'))
    expect(await find('[data-epic="I-1"] [data-feature-open]')).toHaveTextContent('S-2 is working on Add a todo')
    undecided = 1
    await waitFor(() => expect(r.$('[data-epic="I-1"] [data-implement]')).toHaveTextContent('Implement Share a list'), { timeout: 5000 })
    expect(r.$('[data-epic="I-1"] [data-feature-open]')).toBeNull()
  })

  it('says why when PRODUCT.md cannot be read, and offers Dismiss only', async () => {
    fakeServer({ 'GET /api/ideas/I-1/product': { ok: false, message: 'product refused: docs/PRODUCT.md on main has no feature to start' } }, board())
    const r = renderApp()
    fireEvent.click(await find('[data-view="epics"]'))
    expect(await find('[data-epic="I-1"] [data-product-error]')).toHaveTextContent('docs/PRODUCT.md on main has no feature to start')
    expect(r.$('[data-epic="I-1"] [data-implement]')).toBeNull()
    expect(r.$('[data-epic="I-1"] [data-dismiss]')).toBeInTheDocument()
  })
})
