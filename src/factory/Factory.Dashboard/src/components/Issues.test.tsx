import { cleanup, fireEvent, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { Issue } from '@/lib/issues'
import { fakeServer, find, job, renderApp, writes, type Routes } from '@/test/server'

afterEach(() => vi.unstubAllGlobals())

const issue = (id: string, kind: Issue['kind'], extra: Partial<Issue> = {}): Issue => ({
  id, kind, app: null, title: `title ${id}`, what: `what ${id}`, cause: `cause ${id}`, belongs: `belongs ${id}`, from: null, by: 'J-1', jobs: [{ job: 'J-1', note: 'met' }],
  status: 'open', openedAt: 't', again: false, job: null, fix: null, also: null, said: [], ask: null, proposal: null, try: null, ...extra,
})
const three = [{ job: 'J-1', note: 'met' }, { job: 'J-2', note: 'met again' }, { job: 'J-3', note: 'met too' }]
const proposal = { fix: 'Order them', changes: ['depends_on', 'a test'], size: 'Small', cost: 'Nothing a month', person: null }
const list = () => [
  issue('ISS-1', 'template', { jobs: three }), issue('ISS-2', 'factory', { serious: 'a merge with no gate' }), issue('ISS-3', 'outside', { jobs: three }),
  issue('ISS-4', 'app', { app: 'sim/shop', by: 'human', jobs: [], cause: null, belongs: null }), issue('ISS-5', 'unsure', { by: 'human', jobs: [] }),
  issue('ISS-6', 'template', { status: 'proposed', proposal }), issue('ISS-7', 'app', { app: 'sim/shop', by: 'human', status: 'asking', ask: 'Which page?\nI read the list.' }),
  issue('ISS-8', 'template', { status: 'fixing', job: 'J-81' }), issue('ISS-9', 'template', { status: 'fixed', fix: 'https://github.com/o/r/pull/35' }),
  issue('ISS-10', 'factory', { status: 'dismissed', fix: 'as designed' }), issue('ISS-11', 'template', { status: 'writing' }),
]

async function openTab(issues = list(), routes: Routes = {}, jobs = [job('J-1', 'done', { target: 'sim/new' })]) {
  const calls = fakeServer({ 'GET /api/issues': { issues, last: 11 }, ...routes }, { jobs, ideas: [] })
  const r = renderApp()
  fireEvent.click(await find('#views [data-view="issues"]'))
  await find('[data-issue]')
  const act = (id: string, sel: string) => fireEvent.click(document.querySelector<HTMLElement>(`[data-issue="${id}"] ${sel}`)!)
  const show = (id: string) => act(id, '[data-toggle]')
  const type = (sel: string, value: string) => fireEvent.change(r.$(sel)!, { target: { value } })
  return { ...r, calls, act, show, type, ids: () => r.$$('[data-issue]').map((e) => e.dataset.issue), row: (id: string) => r.$(`[data-issue="${id}"]`)! }
}

describe('the Issues tab', () => {
  it('counts in the menu what the Open tab counts', async () => {
    fakeServer({ 'GET /api/issues': { issues: list(), last: 11 } })
    const { $ } = renderApp()
    await waitFor(() => expect($('[data-view="issues"]')).toHaveTextContent('Issues (5)'))
    fireEvent.click($('[data-view="issues"]')!)
    expect($('[data-status="open"]')).toHaveTextContent('Open 5')
    cleanup()
    // One more that hit a single job: open, so it counts.
    fakeServer({ 'GET /api/issues': { issues: [...list(), issue('ISS-12', 'factory')], last: 12 } })
    const again = renderApp()
    await waitFor(() => expect(again.$('[data-view="issues"]')).toHaveTextContent('Issues (6)'))
  })

  it('lists the open ones in sections, and the others by status', async () => {
    const { $, $$, ids } = await openTab()
    expect($$('#issues section').map((s) => [s.querySelector('h2')!.textContent, ...[...s.querySelectorAll<HTMLElement>('[data-issue]')].map((e) => e.dataset.issue)])).toEqual([
      ['Issues in your apps', 'ISS-4'], ['Other problems you reported', 'ISS-5'], ['Serious', 'ISS-2'], ['Keeps coming back', 'ISS-1'], ['Outside our control', 'ISS-3'],
    ])
    for (const [status, expected] of [['proposed', ['ISS-6', 'ISS-7']], ['fixing', ['ISS-8', 'ISS-11']], ['fixed', ['ISS-9']], ['dismissed', ['ISS-10']]] as const) {
      fireEvent.click($(`[data-status="${status}"]`)!)
      expect(ids()).toEqual(expected)
      expect($(`[data-status="${status}"]`)).toHaveTextContent(String(expected.length))
    }
    fireEvent.change($('[data-kind-filter]')!, { target: { value: 'template' } })
    expect($('#issues')).toHaveTextContent('Nothing here.')
  })

  it('says why one is serious, and finds it by that', async () => {
    const { show, row, type, ids } = await openTab()
    show('ISS-2')
    expect(row('ISS-2')).toHaveTextContent('Serious because' + 'a merge with no gate')
    type('[data-filter]', 'no gate')
    expect(ids()).toEqual(['ISS-2'])
  })

  it('one the templates got from an app of yours is with yours', async () => {
    const { $$ } = await openTab([issue('ISS-1', 'template', { by: 'ISS-4' })])
    expect($$('#issues section h2').map((h) => h.textContent)).toEqual(['Other problems you reported'])
  })

  it('the filter finds an issue by its id, its job or its words, on whichever tab it is', async () => {
    const { $, ids, type, act, show } = await openTab(list(), { 'POST /api/issues': { ok: true, message: 'J-82' } })
    const counts = () => ['open', 'proposed', 'fixing', 'fixed', 'dismissed'].map((s) => $(`[data-status="${s}"]`)!.textContent!.match(/\d+$/)![0]).join(' ')
    expect(counts()).toBe('5 2 2 1 1')
    type('[data-filter]', ' iss-4 ')
    expect(ids()).toEqual(['ISS-4'])
    type('[data-filter]', 'J-2')
    expect(ids()).toEqual(['ISS-1', 'ISS-3'])
    // Every word, in any order.
    type('[data-filter]', 'cause again')
    expect(ids()).toEqual(['ISS-1', 'ISS-3'])
    // The tabs count what matches, so one that is elsewhere is found.
    type('[data-filter]', 'depends_on')
    expect($('#issues')).toHaveTextContent('Nothing here.')
    expect(counts()).toBe('0 1 0 0 0')
    fireEvent.click($('[data-status="proposed"]')!)
    expect(ids()).toEqual(['ISS-6'])
    fireEvent.change($('[data-kind-filter]')!, { target: { value: 'app' } })
    expect(counts()).toBe('0 0 0 0 0')
    fireEvent.change($('[data-kind-filter]')!, { target: { value: '' } })
    // An action that moves on to another tab must not hide the issue behind the filter.
    show('ISS-6')
    act('ISS-6', '[data-do="approve"]')
    await waitFor(() => expect($('[data-filter]')).toHaveValue(''))
  })

  it.each([
    ['propose', 'ISS-1', 'open', 'writing', 'fixing'], ['say', 'ISS-6', 'proposed', 'writing', 'fixing'], ['reject', 'ISS-6', 'proposed', 'open', 'open'],
  ] as const)('after %s the page goes where the issue went, still unfolded', async (action, id, from, status, to) => {
    const issues = list()
    const { $, show, act, type, row } = await openTab(issues)
    fireEvent.click($(`[data-status="${from}"]`)!)
    show(id)
    issues.find((i) => i.id === id)!.status = status
    act(id, `[data-do="${action}"]`)
    if (action === 'say') {
      type(`[data-issue="${id}"] input`, 'Smaller')
      act(id, '[data-send]')
    }
    await waitFor(() => expect($(`[data-status="${to}"]`)).toHaveAttribute('aria-pressed', 'true'))
    expect(row(id).querySelector('[data-toggle]')).toHaveAttribute('aria-expanded', 'true')
    if (status === 'writing') expect(row(id)).toHaveTextContent('Writing a proposal')
    // Folded, it stays where it is.
    show(id)
    expect($(`[data-status="${to}"]`)).toHaveAttribute('aria-pressed', 'true')
  })

  it('closing one yourself leaves you in the list you were working down', async () => {
    const issues = list()
    const { $, ids, show, act, type } = await openTab(issues)
    show('ISS-2')
    act('ISS-2', '[data-do="dismiss"]')
    type('[data-issue="ISS-2"] input', 'As designed')
    issues.find((i) => i.id === 'ISS-2')!.status = 'dismissed'
    act('ISS-2', '[data-send]')
    await waitFor(() => expect(ids()).not.toContain('ISS-2'))
    expect($('[data-status="open"]')).toHaveAttribute('aria-pressed', 'true')
  })

  it.each([['ISS-2', 'open'], ['ISS-6', 'proposed']] as const)('%s, closed from %s by a merged PR, is followed to Fixed', async (id, from) => {
    const issues = list()
    const { $, show, row, client } = await openTab(issues)
    fireEvent.click($(`[data-status="${from}"]`)!)
    show(id)
    issues.find((i) => i.id === id)!.status = 'fixed'
    await client.invalidateQueries()
    await waitFor(() => expect($('[data-status="fixed"]')).toHaveAttribute('aria-pressed', 'true'))
    expect(row(id).querySelector('[data-toggle]')).toHaveAttribute('aria-expanded', 'true')
  })

  it('accepting a suggestion to close leaves you on Your move', async () => {
    const issues = list()
    Object.assign(issues[5], { proposal: { ...proposal, changes: [], close: 'fixed', shows: 'line 40' } })
    const { $, ids, show, act } = await openTab(issues)
    fireEvent.click($('[data-status="proposed"]')!)
    show('ISS-6')
    issues[5].status = 'fixed'
    act('ISS-6', '[data-do="accept"]')
    await waitFor(() => expect(ids()).toEqual(['ISS-7']))
    expect($('[data-status="proposed"]')).toHaveAttribute('aria-pressed', 'true')
  })

  it('one its job closed is followed to Fixed', async () => {
    const issues = list()
    const { $, show, row, client } = await openTab(issues)
    show('ISS-2')
    // Unfolded on Open, it is proposed, approved, then merged, while the page stays open.
    for (const [status, tab] of [['proposed', 'proposed'], ['fixing', 'fixing'], ['fixed', 'fixed']] as const) {
      issues.find((i) => i.id === 'ISS-2')!.status = status
      await client.invalidateQueries()
      await waitFor(() => expect($(`[data-status="${tab}"]`)).toHaveAttribute('aria-pressed', 'true'))
      expect(row('ISS-2').querySelector('[data-toggle]')).toHaveAttribute('aria-expanded', 'true')
    }
  })

  it('the filter reads all an issue shows, and the ids that were joined into it', async () => {
    const { ids, type } = await openTab([
      issue('ISS-1', 'template', { from: 'J-61' }), issue('ISS-2', 'template', { was: [{ id: 'ISS-12' }] }), issue('ISS-3', 'template', { try: { attempts: 3, running: false, detail: 'over its cap' } }), issue('ISS-4', 'template', { proposal }),
    ])
    for (const [text, id] of [['J-61', 'ISS-1'], ['iss-12', 'ISS-2'], ['cap', 'ISS-3'], ['month', 'ISS-4']]) {
      type('[data-filter]', text)
      expect(ids()).toEqual([id])
    }
  })

  it('the filter keeps what was typed in an open form', async () => {
    const { $, show, type, row } = await openTab()
    fireEvent.click($('[data-status="proposed"]')!)
    show('ISS-7')
    type('[data-issue="ISS-7"] input', 'The list page')
    type('[data-filter]', 'depends_on')
    expect(row('ISS-7')).not.toBeVisible()
    type('[data-filter]', 'nothing has this')
    expect($('#issues')).toHaveTextContent('Nothing here.')
    type('[data-filter]', '')
    expect(row('ISS-7')).toBeVisible()
    expect(row('ISS-7').querySelector('input')).toHaveValue('The list page')
  })

  it('joining one opens the other, whatever the filter and its tab', async () => {
    const { $, show, act, type, row } = await openTab()
    type('[data-filter]', 'ISS-1 J-2')
    show('ISS-1')
    act('ISS-1', '[data-do="join"]')
    type('[data-issue="ISS-1"] select', 'ISS-6')
    act('ISS-1', '[data-send]')
    await waitFor(() => expect($('[data-status="proposed"]')).toHaveAttribute('aria-pressed', 'true'))
    expect(row('ISS-6')).toBeVisible()
    expect(row('ISS-6').querySelector('[data-toggle]')).toHaveAttribute('aria-expanded', 'true')
  })

  it('a filter typed while a command runs stays', async () => {
    const { $, show, act, type } = await openTab(list(), { 'POST /api/issues': { ok: true, message: 'J-82' } })
    fireEvent.click($('[data-status="proposed"]')!)
    show('ISS-6')
    act('ISS-6', '[data-do="approve"]')
    type('[data-filter]', 'page')
    await waitFor(() => expect($('#toast')).toHaveTextContent('J-82'))
    expect($('[data-filter]')).toHaveValue('page')
    expect($('[data-status="proposed"]')).toHaveAttribute('aria-pressed', 'true')
  })

  it('an open one says what happens, why, and which jobs met it; asking for a fix is one command', async () => {
    const { calls, show, act, row } = await openTab()
    show('ISS-1')
    for (const text of ['what ISS-1', 'cause ISS-1', 'belongs ISS-1', 'J-2 met again']) expect(row('ISS-1')).toHaveTextContent(text)
    act('ISS-1', '[data-do="propose"]')
    await waitFor(() => expect(writes(calls)).toEqual([{ method: 'POST', url: '/api/issues', body: { action: 'propose', id: 'ISS-1' } }]))
    show('ISS-4')
    expect(row('ISS-4')).toHaveTextContent('Not known yet')
    show('ISS-3')
    expect(row('ISS-3').querySelector('[data-do="propose"]')).toBeNull()
    fireEvent.click(document.querySelector('[data-status="fixing"]')!)
    show('ISS-11')
    expect(row('ISS-11')).toHaveTextContent('You can leave this page')
  })

  it('a proposal waits for you: approve it, ask for changes, or not now', async () => {
    const { $, calls, show, act, type, row } = await openTab(list(), { 'POST /api/issues': { ok: true, message: 'J-82' } })
    fireEvent.click($('[data-status="proposed"]')!)
    show('ISS-6')
    for (const text of ['Order them', 'depends_on', 'a test', 'Small', 'Hosting costNothing a month']) expect(row('ISS-6')).toHaveTextContent(text)
    act('ISS-6', '[data-do="say"]')
    type('[data-issue="ISS-6"] input', 'Smaller')
    act('ISS-6', '[data-send]')
    await waitFor(() => expect(row('ISS-6').querySelector('input')).toBeNull())
    act('ISS-6', '[data-do="reject"]')
    await waitFor(() => expect(row('ISS-6').querySelector('[data-do="approve"]')).toBeEnabled())
    act('ISS-6', '[data-do="approve"]')
    await waitFor(() => expect($('#toast')).toHaveTextContent('J-82 is in the build queue'))
    expect(writes(calls).map((c) => c.body)).toEqual([{ action: 'say', id: 'ISS-6', text: 'Smaller' }, { action: 'reject', id: 'ISS-6' }, { action: 'approve', id: 'ISS-6' }])
  })

  it('a question is answered in place, and a refusal keeps what was typed', async () => {
    const { $, show, act, type, row } = await openTab(list(), { 'POST /api/issues': { ok: false, message: 'issue refused: busy' } })
    fireEvent.click($('[data-status="proposed"]')!)
    show('ISS-7')
    expect(row('ISS-7')).toHaveTextContent('Which page?')
    type('[data-issue="ISS-7"] input', 'The list')
    act('ISS-7', '[data-send]')
    await waitFor(() => expect(row('ISS-7').querySelector('[role="alert"]')).toHaveTextContent('busy'))
    expect(row('ISS-7').querySelector('input')).toHaveValue('The list')
  })

  it('Esc throws away neither the question nor what you wrote', async () => {
    const { $, calls, show, type, row } = await openTab()
    fireEvent.click($('[data-add]')!)
    type('[data-add-issue] textarea', 'It jumps')
    fireEvent.keyDown($('[data-add-issue] textarea')!, { key: 'Escape' })
    expect($('[data-add-issue] textarea')).toHaveValue('It jumps')
    type('[data-add-issue] textarea', '')
    fireEvent.keyDown($('[data-add-issue] textarea')!, { key: 'Escape' })
    expect($('[data-add-issue]')).toBeNull()
    fireEvent.click($('[data-status="proposed"]')!)
    show('ISS-7')
    type('[data-issue="ISS-7"] input', 'The li')
    fireEvent.keyDown(row('ISS-7').querySelector('input')!, { key: 'Escape' })
    expect(row('ISS-7').querySelector('input')).toHaveValue('The li')
    expect(writes(calls)).toEqual([])
  })

  it("the factory's own gets a proposal, for a person to make", async () => {
    const writeText = vi.fn((_: string) => Promise.resolve())
    Object.assign(navigator, { clipboard: { writeText } })
    const { $, calls, show, act, row } = await openTab([issue('ISS-2', 'factory', { cause: null }), issue('ISS-6', 'factory', { status: 'proposed', proposal })])
    show('ISS-2')
    expect(row('ISS-2')).toHaveTextContent('Propose a fix finds it')
    act('ISS-2', '[data-do="propose"]')
    await waitFor(() => expect(writes(calls).map((c) => c.body)).toEqual([{ action: 'propose', id: 'ISS-2' }]))
    fireEvent.click($('[data-status="proposed"]')!)
    show('ISS-6')
    expect(row('ISS-6')).toHaveTextContent('No job may change the factory')
    expect(row('ISS-6').querySelector('[data-do="approve"]')).toBeNull()
    act('ISS-6', '[data-do="copy"]')
    await waitFor(() => expect(writeText).toHaveBeenLastCalledWith(expect.stringContaining('Order them')))
  })

  it.each([
    ['fixed', 'Looks fixed already', { action: 'fixed', id: 'ISS-6', text: 'PR #35 orders it' }],
    ['dismissed', 'Not a problem to fix', { action: 'dismiss', id: 'ISS-6', reason: 'PR #35 orders it' }],
  ] as const)('a suggestion that it is %s says what shows it, and one click takes it', async (close, title, body) => {
    const { $, calls, show, act, row } = await openTab([issue('ISS-6', 'factory', { status: 'proposed', proposal: { fix: 'PR #35 orders it', changes: [], size: '', person: null, close, shows: 'line 40 has it' } }), issue('ISS-1', 'template')])
    fireEvent.click($('[data-status="proposed"]')!)
    show('ISS-6')
    for (const text of [title, 'PR #35 orders it', 'line 40 has it', 'Ask for changes', 'Not now']) expect(row('ISS-6')).toHaveTextContent(text)
    for (const other of ['approve', 'copy']) expect(row('ISS-6').querySelector(`[data-do="${other}"]`)).toBeNull()
    act('ISS-6', '[data-do="accept"]')
    await waitFor(() => expect(writes(calls).map((c) => c.body)).toEqual([body]))
  })

  it('a proposal says what it could not check, in the tab and in the prompt', async () => {
    const writeText = vi.fn((_: string) => Promise.resolve())
    Object.assign(navigator, { clipboard: { writeText } })
    const { $, show, act, row } = await openTab([issue('ISS-1', 'template'), issue('ISS-6', 'factory', { status: 'proposed', proposal: { ...proposal, unchecked: ['That it compiles'] } }), issue('ISS-7', 'template', { status: 'proposed', proposal })])
    fireEvent.click($('[data-status="proposed"]')!)
    show('ISS-6')
    expect(row('ISS-6').querySelector('[data-unchecked]')).toHaveTextContent('Not checkedThat it compiles')
    act('ISS-6', '[data-do="copy"]')
    await waitFor(() => expect(writeText).toHaveBeenLastCalledWith(expect.stringContaining('Not checked:\n- That it compiles')))
    show('ISS-7')
    expect(row('ISS-7').querySelector('[data-unchecked]')).toBeNull()
  })

  it.each([
    ['build', 'J-81 is building it', false], ['approved', 'J-81 is in the build queue', false], ['blocked', 'J-81 stopped', true], ['ready', 'J-81 is ready for review', true], [null, 'J-81 is not on the board', false], ['done', 'J-81 was merged', false],
  ] as const)('while its job is in %s only the job closes it', async (stage, text, abort) => {
    const { $, calls, show, act, row } = await openTab(list(), { 'POST /api/jobs/J-81/move': { ok: true, message: '' } }, stage ? [job('J-81', stage)] : [])
    fireEvent.click($('[data-status="fixing"]')!)
    show('ISS-8')
    expect(row('ISS-8')).toHaveTextContent(text)
    for (const gone of ['fixed', 'dismiss']) expect(row('ISS-8').querySelector(`[data-do="${gone}"]`)).toBeNull()
    expect(!!row('ISS-8').querySelector('[data-do="job"]')).toBe(!!stage && stage !== 'done')
    expect(!!row('ISS-8').querySelector('[data-do="abort"]')).toBe(abort)
    if (!abort) return
    // A discard takes seconds: a second click must not send another, which would be refused.
    act('ISS-8', '[data-do="abort"]')
    expect(row('ISS-8').querySelector('[data-do="abort"]')).toBeDisabled()
    act('ISS-8', '[data-do="abort"]')
    await waitFor(() => expect(writes(calls)).toEqual([{ method: 'POST', url: '/api/jobs/J-81/move', body: { to: 'discarded' } }]))
  })

  it('a job that stopped in Ready is not called ready for review', async () => {
    const { $, show, row } = await openTab(list(), {}, [job('J-81', 'ready', { flag: { reason: 'gate-failed', detail: 'test=1' } })])
    fireEvent.click($('[data-status="fixing"]')!)
    show('ISS-8')
    expect(row('ISS-8')).toHaveTextContent('J-81 stopped: a gate command exited non-zero')
    expect(row('ISS-8')).toHaveTextContent('test=1')
    expect(row('ISS-8')).not.toHaveTextContent('ready for review')
  })

  it('an approved fix reads the board again before the list, so its new job is there', async () => {
    const { $, calls, show, act } = await openTab(list(), { 'POST /api/issues': { ok: true, message: 'J-82' } })
    fireEvent.click($('[data-status="proposed"]')!)
    show('ISS-6')
    act('ISS-6', '[data-do="approve"]')
    await waitFor(() => expect($('#toast')).toHaveTextContent('J-82'))
    const after = calls.slice(calls.findIndex((c) => c.method === 'POST') + 1).map((c) => c.url)
    expect(after.indexOf('/state/board.json')).toBeGreaterThanOrEqual(0)
    expect(after.indexOf('/state/board.json')).toBeLessThan(after.indexOf('/api/issues'))
  })

  it("the factory's own, and a fix no job may make, are copied as a prompt", async () => {
    const writeText = vi.fn((_: string) => Promise.resolve())
    Object.assign(navigator, { clipboard: { writeText } })
    const { $, show, act, row } = await openTab([issue('ISS-2', 'factory'), issue('ISS-6', 'template', { status: 'proposed', proposal: { ...proposal, person: 'it is in .claude/' } })])
    show('ISS-2')
    act('ISS-2', '[data-do="copy"]')
    await waitFor(() => expect($('#toast')).toHaveTextContent('Prompt copied'))
    expect(writeText).toHaveBeenLastCalledWith(expect.stringMatching(/in the factory \(ISS-2\)[\s\S]*cause ISS-2[\s\S]*Write "Fixes ISS-2" in the PR/))
    fireEvent.click($('[data-status="proposed"]')!)
    show('ISS-6')
    expect(row('ISS-6')).toHaveTextContent('it is in .claude/')
    expect(row('ISS-6').querySelector('[data-do="approve"]')).toBeNull()
    act('ISS-6', '[data-do="copy"]')
    await waitFor(() => expect(writeText).toHaveBeenLastCalledWith(expect.stringContaining('Order them')))
  })

  it('closes by hand with what or why, joins two of a kind, and opens one again', async () => {
    const { $, calls, show, act, type, row } = await openTab([...list(), issue('ISS-12', 'template')])
    show('ISS-1')
    act('ISS-1', '[data-do="fixed"]')
    act('ISS-1', '[data-send]')
    expect(writes(calls)).toEqual([])
    type('[data-issue="ISS-1"] input', 'PR 3')
    act('ISS-1', '[data-send]')
    await waitFor(() => expect(row('ISS-1').querySelector('input')).toBeNull())
    act('ISS-1', '[data-do="dismiss"]')
    type('[data-issue="ISS-1"] input', 'as designed')
    act('ISS-1', '[data-send]')
    await waitFor(() => expect(row('ISS-1').querySelector('input')).toBeNull())
    show('ISS-12')
    act('ISS-12', '[data-do="join"]')
    // Of its kind, and not a closed one.
    expect([...row('ISS-12').querySelectorAll('option')].map((o) => o.value)).toEqual(['ISS-1', 'ISS-6', 'ISS-8', 'ISS-11'])
    act('ISS-12', '[data-send]')
    await waitFor(() => expect(writes(calls)).toHaveLength(3))
    fireEvent.click($('[data-status="fixed"]')!)
    show('ISS-9')
    expect(row('ISS-9').querySelector('a')).toHaveAttribute('href', 'https://github.com/o/r/pull/35')
    act('ISS-9', '[data-do="reopen"]')
    await waitFor(() => expect(writes(calls).map((c) => c.body)).toEqual([
      { action: 'fixed', id: 'ISS-1', text: 'PR 3' }, { action: 'dismiss', id: 'ISS-1', reason: 'as designed' },
      { action: 'join', id: 'ISS-12', into: 'ISS-1' }, { action: 'reopen', id: 'ISS-9' },
    ]))
  })

  it('says what became of a proposal that failed, and that a fixed one came back', async () => {
    const { show, row } = await openTab([issue('ISS-1', 'template', { again: true, also: 'ISS-9', from: 'J-68', try: { attempts: 2, running: false, detail: 'no proposal.md' } })])
    expect(row('ISS-1')).toHaveTextContent('Came back')
    show('ISS-1')
    for (const text of ['no proposal.md', 'J-68', 'ISS-9 was added']) expect(row('ISS-1')).toHaveTextContent(text)
  })

  it("you add one: an app's names its app, from the evaluations too, since Clear takes jobs off the board", async () => {
    const { $, $$, calls, type } = await openTab(list(), { 'GET /api/evals': [{ job: 'J-9', rating: 'good', target: 'sim/old' }, { job: 'J-8', rating: 'good', target: 'sim/templates' }],
      'POST /api/issues': { ok: true, message: 'ISS-12' } })
    fireEvent.click($('[data-add]')!)
    expect($('[data-add-issue]')).toHaveTextContent('it is a bug: send it back with Rework')
    await waitFor(() => expect($$('[data-add-issue] [name="app"] option').map((o) => (o as HTMLOptionElement).value)).toEqual(['', 'sim/new', 'sim/old', 'sim/shop']))
    type('[data-add-issue] textarea', 'It jumps')
    fireEvent.submit($('[data-add-issue]')!)
    expect($('[data-add-issue] [role="alert"]')).toHaveTextContent('Pick the app')
    type('[data-add-issue] [name="app"]', 'sim/old')
    fireEvent.submit($('[data-add-issue]')!)
    await waitFor(() => expect($('[data-add-issue]')).toBeNull())
    fireEvent.click($('[data-add]')!)
    type('[data-add-issue] [name="kind"]', 'template')
    type('[data-add-issue] [name="job"]', 'J-9')
    type('[data-add-issue] textarea', 'It fails')
    fireEvent.submit($('[data-add-issue]')!)
    await waitFor(() => expect(writes(calls).map((c) => c.body)).toEqual([
      { action: 'add', kind: 'app', text: 'It jumps', app: 'sim/old', job: '' }, { action: 'add', kind: 'template', text: 'It fails', app: '', job: 'J-9' },
    ]))
  })

  it('a list that cannot be read says so, and one with nothing in it says where they come from', async () => {
    fakeServer({ 'GET /api/issues': { issues: [], last: 0 } })
    const { $, unmount } = renderApp()
    fireEvent.click(await find('#views [data-view="issues"]'))
    await waitFor(() => expect($('#issues')).toHaveTextContent('No open issues'))
    unmount()
    fakeServer({})
    renderApp()
    fireEvent.click(await find('#views [data-view="issues"]'))
    await waitFor(() => expect($('#issues [role="alert"]')).toHaveTextContent('cannot be read'), { timeout: 5000 })
  }, 10_000)
})

describe('human feedback', () => {
  const evals = [{ job: 'J-1', title: 'Sort', rating: 'good', target: 'sim/shop' }]
  const open = async (routes: Routes = {}) => {
    const calls = fakeServer({ 'GET /api/evals': evals, 'GET /api/issues': { issues: [issue('ISS-3', 'app', { app: 'sim/shop', by: 'human' })], last: 3 },
      'GET /state/evals/J-1.feedback.md': 'Rating: poor\n\nIt jumps\n', 'PUT /api/evals/J-1/feedback': { ok: true, message: 'feedback saved' }, ...routes })
    const r = renderApp()
    fireEvent.click(await find('[data-view="evals"]'))
    fireEvent.click(await find('[data-eval="J-1"]'))
    await find('[data-also]')
    return { ...r, calls }
  }

  it('is added to the issues when ticked, once, and Show it opens that one', async () => {
    const { $, calls } = await open({ 'POST /api/issues': { ok: true, message: 'ISS-3' } })
    fireEvent.click($('[data-also]')!)
    fireEvent.click($('[data-save-feedback]')!)
    await waitFor(() => expect($('[data-show-issue]')).not.toBeNull())
    expect(writes(calls)[1].body).toEqual({ action: 'add', kind: 'app', text: 'It jumps', app: 'sim/shop', job: 'J-1' })
    expect($('[data-also]')).not.toBeChecked()
    fireEvent.click($('[data-show-issue]')!)
    await waitFor(() => expect($('[data-issue="ISS-3"] [data-toggle]')).toHaveAttribute('aria-expanded', 'true'))
  })

  it('that says nothing is no issue, and one that is refused stays ticked', async () => {
    const { $, calls } = await open({ 'POST /api/issues': { ok: false, message: 'issue refused: locked' } })
    fireEvent.click($('[data-also]')!)
    fireEvent.change($('[data-feedback] textarea')!, { target: { value: ' ' } })
    fireEvent.click($('[data-save-feedback]')!)
    expect($('#toast')).toHaveTextContent('Say what is wrong')
    expect(writes(calls)).toEqual([])
    fireEvent.change($('[data-feedback] textarea')!, { target: { value: 'It jumps' } })
    fireEvent.click($('[data-save-feedback]')!)
    await waitFor(() => expect($('#toast')).toHaveTextContent('locked'))
    expect($('[data-also]')).toBeChecked()
  })
})
