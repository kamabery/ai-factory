import { resetTime } from '@/lib/flags'
import { act, fireEvent, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { config, fakeServer, find, job, renderApp, writes } from '@/test/server'

beforeEach(() => { vi.stubGlobal('confirm', () => true) })
afterEach(() => { vi.unstubAllGlobals(); document.documentElement.removeAttribute('data-theme') })

describe('the board', () => {
  it('puts every card in its column, with its flags, reviews, PR, cost and what it waits on', async () => {
    fakeServer({}, {
      jobs: [
        job('J-1', 'done', { reviews: { security: 'PASS', code: 'PASS', ux: 'PASS', ui: 'CHANGES' }, costUsd: 0.42 }),
        job('J-2', 'ready', { flag: { reason: 'max-rounds', detail: 'ui' }, pr: { number: 7, url: 'https://gh/7' } }),
        job('J-3', 'approved', { kind: 'bootstrap', base: 'J-2', baseMoved: { by: 'J-1' } }),
        job('J-4', 'deploy', { deploy: { status: 'deploying', attempts: 2 } }),
        job('J-5', 'discarded'),
      ],
      ideas: [{ id: 'I-1', text: 'an idea', status: 'drafting', target: 'sim/sandbox', base: 'J-2' }, { id: 'I-2', text: 'gone', status: 'done' }],
    })
    const { $, $$ } = renderApp()
    await find('[data-column="done"] [data-card="J-1"]')
    expect($('[data-card="J-1"] [data-review="ui"]')).toHaveTextContent('ui:CHANGES')
    expect($('[data-card="J-1"] [data-cost]')).toHaveTextContent('$0.42')
    expect($('[data-column="ready"] [data-card="J-2"] [data-flag]')).toHaveTextContent('max-rounds')
    expect($('[data-card="J-2"] a[data-pr]')).toHaveAttribute('href', 'https://gh/7')
    expect($('[data-card="J-3"] [data-wait]')).toHaveTextContent('waiting: J-4 is building')
    expect($('[data-card="J-3"] [data-base]')).toHaveTextContent('on J-2')
    expect($('[data-card="J-3"] [data-base-moved]')).toHaveTextContent('base moved: J-1 merged')
    expect($('[data-card="J-3"] [data-kind="bootstrap"]')).toBeInTheDocument()
    expect($('[data-card="J-4"] .sub')).toHaveTextContent('deploy r1 · 2/5')
    expect($('[data-card="J-5"]')).toBeNull()
    expect($('[data-idea="I-1"]')).toHaveTextContent('/factory:idea I-1')
    expect($('[data-idea="I-2"]')).toBeNull()
    expect($$('[data-node]').map((n) => n.dataset.node)).toEqual(expect.arrayContaining(['deep-reviewer', 'gate']))
    expect($('[data-node="devops"]')).not.toHaveClass('active')
  })

  // Spec 30: a session whose phase is prototype is in the Prototype column, not Ideas.
  it('puts a session making its prototype in the Prototype column', async () => {
    fakeServer({ 'GET /api/sessions': [
      { id: 'S-1', text: 'loans', status: 'idle', idea: 'I-1', target: 'sim/sandbox', phase: { name: 'prototype', files: 2 } },
      { id: 'S-2', text: 'tags', status: 'idle', target: 'sim/sandbox', phase: { name: 'brief' } },
    ] })
    const { $ } = renderApp()
    await find('[data-column="prototype"] [data-session="S-1"]')
    expect($('[data-column="ideas"] [data-session="S-1"]')).toBeNull()
    expect($('[data-column="ideas"] [data-session="S-2"]')).toBeInTheDocument()
    expect($('[data-column="prototype"] h2')).toHaveTextContent(/^Prototype\s*1/)
  })

  // Spec 27: the SRE stage is in Building, and its verdict is a chip beside the reviewers'.
  it('shows a job in sre in Building and the SRE verdict as a chip', async () => {
    fakeServer({}, {
      jobs: [job('J-1', 'sre', { reviews: { security: 'PASS', code: 'PASS', ux: 'PASS', ui: 'PASS' } }), job('J-2', 'ready', { sre: 'PASS' })],
      ideas: [],
    })
    const { $ } = renderApp()
    await find('[data-column="building"] [data-card="J-1"]')
    expect($('[data-card="J-1"] .sub')).toHaveTextContent('sre r1')
    expect($('[data-card="J-1"] [data-sre]')).toBeNull()
    expect($('[data-card="J-2"] [data-sre]')).toHaveTextContent('sre:PASS')
  })

  it('lights a pipeline node with the job its agent runs for', async () => {
    fakeServer({ 'GET /state/events.jsonl': '{"kind":"agent-start","job":"J-1","agent":"builder"}\n' }, { jobs: [job('J-1', 'build')], ideas: [] })
    const { $ } = renderApp()
    await waitFor(() => expect($('[data-node="builder"]')).toHaveClass('active'))
    expect($('[data-node="builder"]')).toHaveTextContent('J-1')
  })

  it('names the run mode in the header, loudly in cloud mode, and says when it is invalid', async () => {
    fakeServer({ 'GET /api/ideate/config': { ...config, mode: 'cloud', provider: 'foundry' } })
    const { $ } = renderApp()
    await waitFor(() => expect($('#mode')).toHaveTextContent('cloud · foundry'))
    expect($('#mode')).toHaveAttribute('data-mode', 'cloud')
    expect($('#mode')?.title).toMatch(/Microsoft Foundry/)
  })

  it('says FACTORY_MODE is invalid when the config has no mode', async () => {
    fakeServer({ 'GET /api/ideate/config': { enabled: false, mode: null } })
    const { $ } = renderApp()
    await waitFor(() => expect($('#mode')).toHaveTextContent('FACTORY_MODE is invalid'))
    expect($('#new-idea-btn')).toBeNull()
  })

  it('toggles the theme and remembers it', async () => {
    vi.stubGlobal('matchMedia', () => ({ matches: false }))
    fakeServer({})
    const { $ } = renderApp()
    fireEvent.click($('#theme')!)
    expect(document.documentElement.dataset.theme).toBe('dark')
    fireEvent.click($('#theme')!)
    expect(document.documentElement.dataset.theme).toBe('light')
    expect(localStorage.getItem('factory-theme')).toBe('light')
  })
})

describe('a job the server is merging (spec 38)', () => {
  it('says Merging… on its card, which cannot be dragged, and its modal offers no second write', async () => {
    fakeServer({ 'GET /api/merging': ['J-1'] }, { jobs: [job('J-1', 'ready'), job('J-2', 'ready')], ideas: [] })
    const { $ } = renderApp()
    await waitFor(() => expect($('[data-card="J-1"] [data-merging]')).toHaveTextContent('Merging…'))
    expect($('[data-card="J-1"]')).toHaveAttribute('draggable', 'false')
    expect($('[data-card="J-2"] [data-merging]')).toBeNull()
    expect($('[data-card="J-2"]')).toHaveAttribute('draggable', 'true')

    fireEvent.click($('[data-card="J-1"]')!)
    await waitFor(() => expect($('#merge-btn')).toHaveTextContent('Merging…'))
    expect($('#merge-btn')).toBeDisabled()
    expect($('#discard-btn')).toBeDisabled()
  })
})

describe('a merge on the board', () => {
  const inDone = '[data-column="done"] [data-card="J-1"]'
  const inReady = '[data-column="ready"] [data-card="J-1"]'

  it('is in Done from the drop on, and goes back to Ready with the reason when it is refused', async () => {
    let answer = (_: object) => {}
    fakeServer({ 'POST /api/jobs/J-1/move': () => new Promise<object>((r) => { answer = r }) }, { jobs: [job('J-1', 'ready')], ideas: [] })
    const { $ } = renderApp()
    fireEvent.click(await find('[data-card="J-1"] [data-merge]'))
    await waitFor(() => expect($(`${inDone} [data-merging]`)).toHaveTextContent('Merging…'), { timeout: 300 })
    expect($(inReady)).toBeNull()
    expect($(`${inDone} [data-ready-bar]`)).toBeNull()

    answer({ ok: false, message: 'merge blocked: the board is busy' })
    await waitFor(() => expect($(`${inReady} [data-flag-detail]`)).toHaveTextContent('merge blocked: the board is busy'))
    expect($(`${inReady} [data-merge]`)).toBeEnabled()
  })

  it('shows what this try was refused for, not an older flag, until the job or its base changes', async () => {
    const state = { jobs: [job('J-1', 'ready', { base: 'J-0', flag: { reason: 'decision', detail: 'An old question?' } }), job('J-0', 'build')], ideas: [] }
    fakeServer({ 'GET /state/board.json': () => state, 'POST /api/jobs/J-1/move': { ok: false, message: 'merge refused: J-0 is not merged' } })
    const { $ } = renderApp()
    fireEvent.click(await find(`${inReady} [data-merge]`))
    await waitFor(() => expect($(`${inReady} [data-flag-detail]`)).toHaveTextContent('merge refused: J-0 is not merged'))
    state.jobs = [state.jobs[0], job('J-0', 'done')]
    await waitFor(() => expect($(`${inReady} [data-flag-detail]`)).toHaveTextContent('An old question?'), { timeout: 3000 })
  })

  it('shows the flag the refused merge left, which says more than the refusal', async () => {
    const state = { jobs: [job('J-1', 'ready')], ideas: [] }
    fakeServer({
      'GET /state/board.json': () => state,
      'POST /api/jobs/J-1/move': () => {
        state.jobs = [job('J-1', 'ready', { updatedAt: '2026-11-01T13:00:00Z', flag: { reason: 'merge-blocked', detail: 'conflicts with main in a.cs' } })]
        return { ok: false, message: 'merge blocked: conflicts with main' }
      },
    })
    const { $ } = renderApp()
    fireEvent.click(await find(`${inReady} [data-merge]`))
    await waitFor(() => expect($(`${inReady} [data-flag-detail]`)).toHaveTextContent('conflicts with main in a.cs'))
  })

  it('does not pass through Ready when a merge someone else started ends', async () => {
    let merging = ['J-1'], told = false, over = false
    fakeServer({
      'GET /api/merging': () => { if (over) { merging = []; told = true } return merging },
      // The board that was read just before the merge ended is the last to say ready.
      'GET /state/board.json': () => ({ jobs: [job('J-1', told ? 'done' : 'ready')], ideas: [] }),
    })
    const { $ } = renderApp()
    await find(`${inDone} [data-merging]`)
    let seenReady = false
    const watch = new MutationObserver(() => { seenReady ||= !!$(inReady) })
    watch.observe(document.body, { childList: true, subtree: true })
    over = true
    await waitFor(() => expect($(`${inDone} [data-merging]`)).toBeNull(), { timeout: 4000 })
    await waitFor(() => expect($(inDone)).not.toBeNull())
    watch.disconnect()
    expect(seenReady).toBe(false)
  })

  it('is in Done for whoever else is looking, too', async () => {
    fakeServer({ 'GET /api/merging': ['J-1'] }, { jobs: [job('J-1', 'ready')], ideas: [] })
    renderApp()
    expect(await find(`${inDone} [data-merging]`)).toHaveTextContent('Merging…')
  })

  it('says that it is tested again when another job merged first', async () => {
    fakeServer({ 'GET /api/merging': ['J-1'] }, { jobs: [job('J-1', 'ready', { baseMoved: { by: 'J-9' } })], ideas: [] })
    renderApp()
    expect(await find(`${inDone} [data-merging]`)).toHaveTextContent('Merging… re-testing first, J-9 merged before it')
  })

  it('shows why a ready card was blocked', async () => {
    fakeServer({}, { jobs: [job('J-1', 'ready', { flag: { reason: 'merge-blocked', detail: 'conflicts with main in a.cs' } })], ideas: [] })
    renderApp()
    expect(await find(`${inReady} [data-flag-detail]`)).toHaveTextContent('conflicts with main in a.cs')
  })
})

describe('dragging a card', () => {
  const drag = (from: HTMLElement, to: HTMLElement) => {
    const dataTransfer = { setData: vi.fn(), effectAllowed: '' }
    fireEvent.dragStart(from, { dataTransfer })
    fireEvent.dragOver(to, { dataTransfer })
    fireEvent.drop(to, { dataTransfer })
  }

  const inBuilding = '[data-column="building"] [data-card="J-1"]'
  const inReady = '[data-column="ready"] [data-card="J-1"]'

  it('to Building keeps the card there while the note is written, and closing without one puts it back', async () => {
    const calls = fakeServer({}, { jobs: [job('J-1', 'ready'), job('J-2', 'build')], ideas: [] })
    const { $ } = renderApp()
    drag(await find(inReady), $('[data-column="building"]')!)
    expect(await find(`${inBuilding} [data-needs-note]`)).toHaveTextContent('Write the rework note')
    expect($(inReady)).toBeNull()
    expect($(`${inBuilding} [data-ready-bar]`)).toBeNull()
    fireEvent.keyDown(document.body, { key: 'Escape' })
    expect(await find(`${inReady} [data-merge]`)).toBeEnabled()
    expect(writes(calls)).toEqual([])
  })

  it('to Building stays there while the rework is sent, last in the queue, and a refusal puts it back and says why', async () => {
    let answer = (_: object) => {}
    fakeServer({ 'POST /api/jobs/J-1/move': () => new Promise<object>((r) => { answer = r }) },
      { jobs: [job('J-1', 'ready'), job('J-2', 'build'), job('J-3', 'approved')], ideas: [] })
    const { $, $$ } = renderApp()
    drag(await find(inReady), $('[data-column="building"]')!)
    fireEvent.change(await find('#rework-note'), { target: { value: 'bigger' } })
    fireEvent.click($('#rework-btn')!)
    expect(await find(`${inBuilding} [data-moving]`)).toHaveTextContent('Reworking…')
    expect($$('[data-column="building"] [data-card]').map((c) => c.dataset.card)).toEqual(['J-3', 'J-1', 'J-2'])
    answer({ ok: false, message: 'rework refused: the board is busy' })
    await waitFor(() => expect($('#toast')).toHaveTextContent('the board is busy'))
    // The note is still there to send again; the card goes back once it is given up.
    expect($('#rework-note')).toHaveValue('bigger')
    fireEvent.keyDown(document.body, { key: 'Escape' })
    expect(await find(`${inReady} [data-flag-detail]`)).toHaveTextContent('rework refused: the board is busy')
  })

  it('to Done merges a ready card, and lights the columns it may land on', async () => {
    const calls = fakeServer({}, { jobs: [job('J-1', 'ready')], ideas: [] })
    const { $ } = renderApp()
    const card = await find('[data-card="J-1"]')
    expect(card).toHaveAttribute('draggable', 'true')
    fireEvent.dragStart(card, { dataTransfer: { setData: vi.fn() } })
    expect($('[data-column="ready"]')).not.toHaveClass('drop-ok')
    expect($('[data-column="done"]')).toHaveClass('drop-ok')
    expect($('[data-column="building"]')).toHaveClass('drop-ok')
    fireEvent.drop($('[data-column="done"]')!)
    await waitFor(() => expect(writes(calls)).toEqual([{ method: 'POST', url: '/api/jobs/J-1/move', body: { to: 'done' } }]))
    await waitFor(() => expect($('#toast')).toHaveTextContent('J-1 → Done'))
  })

  it('a refused move says why; a drop on its own column does nothing', async () => {
    const calls = fakeServer({ 'POST /api/jobs/J-1/move': { ok: false, message: 'merge refused: not ready' } }, { jobs: [job('J-1', 'ready')], ideas: [] })
    const { $ } = renderApp()
    const card = await find('[data-card="J-1"]')
    drag(card, $('[data-column="ready"]')!)
    expect(writes(calls)).toEqual([])
    drag(card, $('[data-column="done"]')!)
    await waitFor(() => expect($('#toast')).toHaveTextContent('merge refused: not ready'))
    expect($('#toast')).toHaveClass('error')
  })

  it('from Ready to Building opens the card for its rework note', async () => {
    const calls = fakeServer({}, { jobs: [job('J-1', 'ready')], ideas: [] })
    const { $ } = renderApp()
    drag(await find('[data-card="J-1"]'), $('[data-column="building"]')!)
    await find('#rework-note')
    expect($('#toast')).toHaveTextContent('Add a rework note, then press Rework')
    expect(writes(calls)).toEqual([])
  })
})

describe('the layout (specs 37, 39, 40)', () => {
  it('shows an approved job at the top of Building, in queue order, with its chip and what it waits on', async () => {
    fakeServer({}, {
      jobs: [
        job('J-1', 'build'),
        job('J-3', 'approved', { approvedAt: '2026-11-01T14:00:00Z' }),
        job('J-2', 'approved', { approvedAt: '2026-11-01T13:00:00Z', kind: 'bootstrap' }),
      ], ideas: [],
    })
    const { $, $$ } = renderApp()
    await find('[data-column="building"] [data-card="J-2"]')
    expect($$('[data-column="building"] [data-card]').map((x) => x.dataset.card)).toEqual(['J-2', 'J-3', 'J-1'])
    expect($('[data-card="J-2"] [data-approved]')).toHaveTextContent('Approved')
    expect($('[data-card="J-2"] [data-wait]')).toHaveTextContent('waiting: J-1 is building')
    expect($('[data-card="J-1"] [data-approved]')).toBeNull()
    expect($('[data-column="approved"]')).toBeNull()
  })

  it('makes an empty column a strip that still names itself, but never Ideas', async () => {
    fakeServer({}, { jobs: [job('J-1', 'done')], ideas: [] })
    const { $, $$ } = renderApp()
    await find('[data-column="done"] [data-card="J-1"]')
    expect($$('[data-strip]').map((x) => x.dataset.column)).toEqual(['building', 'ready'])
    expect($('[data-column="ready"][data-strip]')).toHaveTextContent(/0.*Ready for review/)
    expect($('#board')!.style.getPropertyValue('--cols')).toBe('minmax(220px,420px) 46px 46px minmax(220px,420px)')
  })

  it('explains a column on focus, on hover and on a tap, and Escape closes it', async () => {
    fakeServer({}, { jobs: [job('J-1', 'done')], ideas: [] })
    const { $ } = renderApp()
    const info = await find('[data-column="ready"] [data-info]')
    expect(info).toHaveAccessibleName('About Ready for review')
    fireEvent.focus(info)
    expect($('[role="tooltip"]')).toHaveTextContent('Built and checked. Your move')
    expect(info).toHaveAccessibleDescription(/Your move/)
    fireEvent.keyDown(info, { key: 'Escape' })
    expect($('[role="tooltip"]')).toBeNull()
    fireEvent.mouseEnter(info)
    expect($('[role="tooltip"]')).toBeInTheDocument()
    fireEvent.mouseLeave(info)
    expect($('[role="tooltip"]')).toBeNull()
    // Pressed, it has the focus: a pointer resting elsewhere does not close it.
    act(() => info.focus())
    fireEvent.click(info)
    fireEvent.mouseLeave(info)
    expect($('[role="tooltip"]')).toBeInTheDocument()
    act(() => info.blur())
    expect($('[role="tooltip"]')).toBeNull()
  })

  it('a card says once that every review passed, and names each when one did not', async () => {
    const pass = { security: 'PASS', code: 'PASS', ux: 'PASS', ui: 'PASS' }
    fakeServer({}, { jobs: [job('J-1', 'ready', { reviews: pass, sre: 'PASS' }), job('J-2', 'ready', { reviews: { ...pass, ui: 'CHANGES' } })], ideas: [] })
    const { $, $$ } = renderApp()
    expect(await find('[data-card="J-1"] [data-reviews]')).toHaveTextContent('all 5 reviews passed')
    expect($('[data-card="J-1"] [data-review]')).toBeNull()
    expect($$('[data-card="J-2"] [data-review]')).toHaveLength(4)
  })
})

describe('a Ready for review card', () => {
  const up = { status: 'up', urls: { frontend: 'https://fe' } }

  it('has Open preview, the main button, and Merge, which merges without opening the card', async () => {
    const calls = fakeServer({}, { jobs: [job('J-1', 'ready', { deploy: up, pr: { number: 7, url: 'https://gh/7' } })], ideas: [] })
    const { $, $$ } = renderApp()
    const open = await find('[data-card="J-1"] a[data-launch]')
    expect(open).toHaveTextContent('Open preview')
    expect(open).toHaveAttribute('href', 'https://fe')
    expect(open).toHaveClass('bg-brand')
    expect($$('[data-card="J-1"] a[data-launch]')).toHaveLength(1)
    expect($('[data-card="J-1"] [data-open-pr]')).toBeNull()
    fireEvent.click($('[data-card="J-1"] [data-merge]')!)
    await waitFor(() => expect(writes(calls)).toEqual([{ method: 'POST', url: '/api/jobs/J-1/move', body: { to: 'done' } }]))
    expect($('#modal')).toBeNull()
  })

  it('says whose move it is, and a blocked card says why in words', async () => {
    fakeServer({}, { jobs: [job('J-1', 'ready', { deploy: up }), job('J-2', 'blocked', { flag: { reason: 'max-rounds', detail: 'two reviewers disagree' } }), job('J-3', 'ready')], ideas: [] })
    const { $ } = renderApp()
    expect(await find('[data-card="J-1"] [data-your-move]')).toHaveTextContent('Your move: try it, then merge')
    expect($('[data-card="J-3"] [data-your-move]')).toHaveTextContent('Your move: read the PR, then merge')
    expect($('[data-card="J-2"] [data-flag-detail]')).toHaveTextContent('two reviewers disagree')
    expect($('[data-card="J-2"] [data-your-move]')).toBeNull()
  })

  it('without a preview has Open PR in its place', async () => {
    fakeServer({}, { jobs: [job('J-1', 'ready', { pr: { number: 7, url: 'https://gh/7' } })], ideas: [] })
    const { $ } = renderApp()
    expect(await find('[data-card="J-1"] a[data-open-pr]')).toHaveAttribute('href', 'https://gh/7')
    expect($('[data-card="J-1"] a[data-launch]')).toBeNull()
    expect($('[data-card="J-1"] [data-merge]')).toBeInTheDocument()
  })

  it('stopped on a usage limit it resumes, and has no Merge', async () => {
    fakeServer({}, { jobs: [job('J-1', 'ready', { flag: { reason: 'usage-limit' } })], ideas: [] })
    const { $ } = renderApp()
    await find('[data-card="J-1"] [data-resume]')
    expect($('[data-card="J-1"] [data-merge]')).toBeNull()
  })
})

describe('card actions', () => {
  it('a live preview offers Launch, QA login and Tear down', async () => {
    const calls = fakeServer({
      'GET /api/jobs/J-8/qa-login': { ok: true, message: 'user: qa\npassword: pw' },
      'POST /api/jobs/J-8/destroy': { ok: true, message: 'destroying' },
    }, { jobs: [job('J-8', 'ready', { deploy: { status: 'up', urls: { frontend: 'https://fe' }, destroyAt: '2999-01-01T00:00:00Z' } })], ideas: [] })
    const { $ } = renderApp()
    await find('[data-card="J-8"] [data-preview]')
    expect($('[data-preview]')).toHaveTextContent('preview: up')
    expect($('[data-preview]')?.title).toMatch(/auto-destroys/)
    expect($('a[data-launch]')).toHaveAttribute('href', 'https://fe')
    fireEvent.click($('[data-qa]')!)
    await waitFor(() => expect($('#toast')).toHaveTextContent('user: qa · password: pw'))
    fireEvent.click($('[data-teardown]')!)
    await waitFor(() => expect($('#toast')).toHaveTextContent('J-8: destroying'))
    expect($('#backdrop')).not.toHaveClass('open')
    expect(writes(calls)).toEqual([{ method: 'POST', url: '/api/jobs/J-8/destroy', body: {} }])
  })

  it('a refused QA login says why', async () => {
    fakeServer({ 'GET /api/jobs/J-8/qa-login': 'not json' }, { jobs: [job('J-8', 'ready', { deploy: { status: 'up', urls: null } })], ideas: [] })
    const { $ } = renderApp()
    fireEvent.click(await find('[data-qa]'))
    await waitFor(() => expect($('#toast')).toHaveTextContent('HTTP 200'))
  })

  it('a usage-limited card and its modal say when the limit resets (spec 38)', async () => {
    const resetsAt = '2999-01-01T12:20:00.000Z'
    fakeServer({}, { jobs: [job('J-2', 'blocked', { flag: { reason: 'usage-limit', detail: 'x', resetsAt } }), job('J-3', 'blocked', { flag: { reason: 'usage-limit' } })], ideas: [] })
    const { $ } = renderApp()
    await find('[data-card="J-2"] [data-resets]')
    expect($('[data-card="J-2"] [data-resets]')).toHaveTextContent(`resets ${resetTime(resetsAt)}`)
    expect($('[data-card="J-3"] [data-resets]')).toBeNull()
    fireEvent.click($('[data-card="J-2"]')!)
    expect(await find('[data-flagbox]')).toHaveTextContent('the factory resumes it by itself two minutes later')
  })

  it('a blocked card offers Retry deploy, Rework and Discard; a usage-limited one Resume', async () => {
    const calls = fakeServer({}, {
      jobs: [
        job('J-1', 'blocked', { flag: { reason: 'deploy-failed' }, history: [{ from: 'deploy', to: 'blocked', by: 'orchestrator' }] }),
        job('J-2', 'blocked', { flag: { reason: 'usage-limit' }, history: [{ from: 'review', to: 'blocked', by: 'runner' }] }),
        job('J-3', 'ready', { flag: { reason: 'usage-limit' } }),
      ], ideas: [],
    })
    const { $ } = renderApp()
    fireEvent.click(await find('[data-card="J-1"] [data-redeploy]'))
    await waitFor(() => expect($('#toast')).toHaveTextContent('J-1: retrying deploy'))
    expect($('[data-card="J-2"] [data-redeploy]')).toBeNull()
    fireEvent.click($('[data-card="J-2"] [data-resume]')!)
    fireEvent.click($('[data-card="J-1"] [data-discard]')!)
    expect($('[data-card="J-3"] [data-resume]')).toBeInTheDocument()
    await waitFor(() => expect(writes(calls).map((c) => c.url)).toEqual(['/api/jobs/J-1/redeploy', '/api/jobs/J-2/resume', '/api/jobs/J-1/move']))
    fireEvent.click($('[data-card="J-1"] [data-rework]')!)
    await find('#rework-note')
  })

  it('a failed destroy is a failed chip with Tear down, even past its timer', async () => {
    fakeServer({}, { jobs: [job('J-8', 'ready', { deploy: { status: 'up', destroyAt: '2020-01-01T00:00:00Z', destroyError: 'boom' } })], ideas: [] })
    const { $ } = renderApp()
    await find('[data-preview]')
    expect($('[data-preview]')).toHaveTextContent('preview: destroy failed')
    expect($('[data-preview]')).toHaveClass('failed')
    expect($('[data-preview]')?.title).toBe('boom')
    expect($('[data-teardown]')).toBeInTheDocument()
  })

  it('a done card says how far its evaluation is, and why it failed', async () => {
    fakeServer({}, { jobs: [job('J-1', 'done', { eval: { status: 'pending' } }), job('J-2', 'done', { eval: { status: 'failed', detail: 'no eval.md' } }), job('J-3', 'done')], ideas: [] })
    const { $ } = renderApp()
    await find('[data-card="J-1"]')
    expect($('[data-card="J-1"] [data-eval-state]')).toHaveTextContent('eval pending')
    expect($('[data-card="J-2"] [data-eval-state]')).toHaveTextContent('eval failed')
    expect($('[data-card="J-2"] [data-eval-state]')?.title).toBe('no eval.md')
    expect($('[data-card="J-3"] [data-eval-state]')).toBeNull()
  })

  it('Clear purges and says what it kept until evaluated', async () => {
    let jobs = [job('J-1', 'done'), job('J-2', 'done')]
    fakeServer({
      'GET /state/board.json': () => ({ jobs, ideas: [] }),
      'POST /api/purge': () => { jobs = [jobs[1]]; return { ok: true, message: 'J-1' } },
    })
    const { $ } = renderApp()
    fireEvent.click(await find('#purge-btn'))
    await waitFor(() => expect($('#toast')).toHaveTextContent('Cleared J-1 · J-2 kept until evaluated'))
  })

  it('Clear with nothing to clear says so', async () => {
    fakeServer({ 'POST /api/purge': { ok: true, message: '' } })
    const { $ } = renderApp()
    fireEvent.click(await find('#purge-btn'))
    await waitFor(() => expect($('#toast')).toHaveTextContent('Nothing to clear'))
  })
})

describe('Ideas cards', () => {
  it('Abandon asks once, then abandons; a session card the same', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    const calls = fakeServer({
      'GET /api/sessions': [{ id: 'S-1', text: 'radar', status: 'idle', target: 'sim/sandbox', costUsd: 0.5, bootstrap: 'J-9' }, { id: 'S-2', text: 'busy', status: 'running' }, { id: 'S-3', text: 'broken', status: 'error', idea: 'I-1' },
        { id: 'S-4', text: 'new repo', status: 'idle', bootstrap: 'J-8', idea: 'I-4', phase: { name: 'scaffold', job: 'J-8', stage: 'review', pr: null } },
        { id: 'S-5', text: 'new repo', status: 'idle', bootstrap: 'J-7', idea: 'I-5', phase: { name: 'scaffold', job: 'J-7', stage: 'ready', pr: null } }],
    }, { jobs: [{ id: 'J-9', title: 'boot', stage: 'build', target: 'sim/x', round: 1 }], ideas: [{ id: 'I-1', text: 'in a session', status: 'drafting' }, { id: 'I-2', text: 'waits', status: 'waiting', jobs: ['J-9'] }, { id: 'I-3', text: 'failed', status: 'failed', reason: 'too vague' }] })
    const { $ } = renderApp()
    const btn = await find('[data-idea="I-2"] [data-abandon]')
    expect($('[data-idea="I-1"]')).toBeNull()   // its session's card stands for it
    expect($('[data-idea="I-2"]')).toHaveTextContent('waiting for bootstrap J-9')
    expect($('[data-idea="I-3"]')).toHaveTextContent('too vague')
    expect($('[data-session="S-1"]')).toHaveTextContent('your turn')
    expect($('[data-session="S-2"]')).toHaveTextContent('Claude is working')
    expect($('[data-session="S-2"] [data-abandon]')).toBeNull()
    expect($('[data-session="S-3"] .flag')).toHaveTextContent('error')
    // Beside Abandon: whose move it is, with a moving marker while the factory has it.
    expect($('[data-idea="I-2"] .meta [data-wait="factory"]')).toHaveTextContent('waiting for bootstrap J-9 (building)')
    expect($('[data-idea="I-2"] .meta [data-wait] [data-spinner]')).not.toBeNull()
    expect($('[data-session="S-1"] [data-wait="you"]')).toHaveTextContent('your turn')
    expect($('[data-session="S-1"] [data-spinner]')).toBeNull()
    expect($('[data-session="S-2"] [data-wait="factory"] [data-spinner]')).not.toBeNull()
    expect($('[data-session="S-4"] [data-wait="factory"]')).toHaveTextContent('waiting for bootstrap J-8 (in review)')
    expect($('[data-session="S-4"] [data-wait] + [data-abandon]')).not.toBeNull()
    expect($('[data-session="S-5"] [data-wait="you"]')).toHaveTextContent('Ready: merge the scaffold')
    fireEvent.click(btn)
    expect(btn).toHaveTextContent('Abandon?')
    await act(async () => { vi.advanceTimersByTime(4100) })
    expect(btn).toHaveTextContent('Abandon')
    fireEvent.click(btn)
    fireEvent.click(btn)
    const s = $('[data-session="S-1"] [data-abandon]')!
    fireEvent.click(s)
    fireEvent.click(s)
    await waitFor(() => expect(writes(calls)).toEqual([
      { method: 'POST', url: '/api/ideas/I-2/abandon', body: {} },
      { method: 'POST', url: '/api/sessions/S-1/close', body: { abandon: true } },
    ]))
    expect($('#backdrop')).not.toHaveClass('open')
    vi.useRealTimers()
  })
})

describe('the canary banner', () => {
  it('a failed canary shows its error and log, and Run canary starts one', async () => {
    const calls = fakeServer({
      'GET /state/canary.json': { status: 'failed', error: 'az missing', log: 'canary-4.log' },
      'POST /api/canary': { ok: true, message: 'canary started' },
    }, { jobs: [job('J-1', 'approved')], ideas: [] })
    const { $ } = renderApp()
    const banner = await find('#canary')
    expect(banner).toHaveTextContent('The deploy canary failed. az missing')
    expect($('a[data-canary-log]')).toHaveAttribute('href', '/state/canary-4.log')
    expect($('[data-card="J-1"] [data-wait]')).toHaveTextContent('next')
    fireEvent.click($('[data-run-canary]')!)
    await waitFor(() => expect($('#toast')).toHaveTextContent('canary started'))
    expect(writes(calls)).toEqual([{ method: 'POST', url: '/api/canary', body: {} }])
  })

  it('a running canary, and a pass whose teardown failed, say so', async () => {
    fakeServer({ 'GET /state/canary.json': { status: 'running', startedAt: '2026-11-01T12:00:00Z' } })
    const { $, unmount } = renderApp()
    await waitFor(() => expect($('#canary')).toHaveTextContent('Deploy canary · running · '))
    unmount()
    fakeServer({ 'GET /state/canary.json': { status: 'pass', log: 'c.log', teardown: { status: 'failed', error: '404', failures: 2 } } })
    const r = renderApp()
    await waitFor(() => expect(r.$('#canary')).toHaveTextContent('could not be torn down'))
    expect(r.$('#canary')).not.toHaveTextContent('canary failed')
  })

  it('a running canary shows its version, phase, elapsed of typical minutes and the Actions run', async () => {
    const startedAt = new Date(Date.now() - 7.5 * 60_000).toISOString()
    fakeServer({
      'GET /state/canary.json': { status: 'running', startedAt, version: '0.4.2', phase: 'deploy', deploy: { done: 1, total: 3 }, run: 'https://gh/run/1' },
      'GET /api/canary': { due: false, reasons: [], typicalMinutes: 16 },
    })
    const { $ } = renderApp()
    await waitFor(() => expect($('#canary')).toHaveTextContent('Deploy canary (0.4.2) · deploying 2/3 · 7 of ~16 min'))
    expect($('#canary a[data-canary-run]')).toHaveAttribute('href', 'https://gh/run/1')
  })

  it('names each phase', async () => {
    for (const [phase, text] of [['scaffold', 'scaffolding'], ['smoke', 'smoke check'], ['signin', 'sign-in check'], ['telemetry', 'proving telemetry'], ['deploy', 'deploying']]) {
      fakeServer({ 'GET /state/canary.json': { status: 'running', startedAt: new Date().toISOString(), phase } })
      const r = renderApp()
      await waitFor(() => expect(r.$('#canary')).toHaveTextContent(`Deploy canary · ${text} · 0 of ~15 min`))
      expect(r.$('#canary a[data-canary-run]')).toBeNull()
      r.unmount()
    }
  })

  it('a pass shows no banner', async () => {
    fakeServer({ 'GET /state/canary.json': { status: 'pass' } }, { jobs: [job('J-1', 'backlog')], ideas: [] })
    const { $ } = renderApp()
    await find('[data-card="J-1"]')
    expect($('#canary')).toBeNull()
  })
})

describe('the canary due chip', () => {
  it('says why a canary is due and how long it takes, and is quiet when none is', async () => {
    fakeServer({ 'GET /api/canary': { due: true, reasons: ['templates changed since pass #32', 'factory 0.4.1 → 0.4.2'], typicalMinutes: 17 } })
    const { unmount } = renderApp()
    const chip = await find('#canary-due')
    expect(chip).toHaveTextContent('canary due: templates changed since pass #32; factory 0.4.1 → 0.4.2')
    expect(chip).toHaveTextContent('(~17 min)')
    unmount()
    fakeServer({ 'GET /api/canary': { due: false, reasons: [], typicalMinutes: 15 } }, { jobs: [job('J-1', 'backlog')], ideas: [] })
    const r = renderApp()
    await find('[data-card="J-1"]')
    expect(r.$('#canary-due')).toBeNull()
  })

  it('is not asked for while deploys are off', async () => {
    const calls = fakeServer({ 'GET /api/ideate/config': { ...config, deploys: false }, 'GET /api/canary': { due: true, reasons: ['no pass on record'], typicalMinutes: 15 } },
      { jobs: [job('J-1', 'backlog')], ideas: [] })
    const { $ } = renderApp()
    await find('[data-card="J-1"]')
    await new Promise((r) => setTimeout(r, 50))
    expect($('#canary-due')).toBeNull()
    expect(calls.some((c) => c.url === '/api/canary' && c.method === 'GET')).toBe(false)
  })
})

// Spec 43: the loop towards the intent.
describe('a job in the loop', () => {
  it('shows its pass from the second one on, and a decision for the human as the question, wherever it waits', async () => {
    fakeServer({ 'GET /api/ideate/config': { ...config, maxPasses: 5 } }, { jobs: [
      job('J-1', 'build', { round: 1 }), job('J-2', 'review', { round: 3 }),
      job('J-3', 'ready', { flag: { reason: 'decision', detail: 'Should a guest see prices?' } }),
      job('J-4', 'blocked', { flag: { reason: 'decision', detail: 'Keep the export?' } }),
    ], ideas: [] })
    const { $ } = renderApp()
    await waitFor(() => expect($('[data-card="J-2"] [data-pass]')).toHaveTextContent('pass 3 of 5'))
    expect($('[data-card="J-1"] [data-pass]')).toBeNull()
    expect($('[data-card="J-3"] [data-flag-detail]')).toHaveTextContent('Should a guest see prices?')
    expect($('[data-card="J-4"] [data-flag-detail]')).toHaveTextContent('Keep the export?')
  })
})
