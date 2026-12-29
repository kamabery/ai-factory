import { fireEvent, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { fakeServer, find, job, renderApp, writes, type Routes } from '@/test/server'
import type { Board } from '@/lib/types'

beforeEach(() => vi.stubGlobal('confirm', () => true))
afterEach(() => vi.unstubAllGlobals())

const summary = { id: 'S-1', target: 'sim/sandbox', text: 'Tag books', status: 'idle', idea: null, costUsd: 0.1 }

/** A session whose session.json is `s` (a function of the writes so far, to follow them). */
function session(s: (n: number) => object, extra: Routes = {}, board?: Board) {
  let n = 0
  const calls = fakeServer({
    'GET /api/sessions': [summary],
    'GET /state/sessions/S-1/session.json': () => s(n),
    'GET /state/sessions/S-1/chat.json': { messages: [{ role: 'user', content: 'prompt' }, { role: 'assistant', content: [{ type: 'text', text: 'Hello! Who is this for?' }] }] },
    'GET /state/sessions/S-1/stream.jsonl': '',
    ...Object.fromEntries(['reply', 'brief', 'write-specs', 'close', 'specs/1', 'specs/2'].map((a) => [`POST /api/sessions/S-1/${a}`, () => { n++; return { ok: true, message: a === 'brief' ? 'I-9 saved' : a.startsWith('specs') ? `J-${n}` : 'ok' } }])),
    ...extra,
  }, board)
  return calls
}
const openSession = async () => { fireEvent.click(await find('[data-session="S-1"]')); return find('[data-act]') }

describe('an idea session', () => {
  it('asks its questions and sends the answers', async () => {
    const calls = session(() => ({ ...summary, model: 'opus', pending: { id: 'q', name: 'ask_questions', input: { questions: [
      { question: 'Who uses it?', header: 'Users', options: [{ label: 'Just me', description: 'one' }, { label: 'A team' }] },
      { question: 'Which?', header: 'Pick', multiSelect: true, options: [{ label: 'a' }, { label: 'b' }] },
    ] } } }))
    const { $ } = renderApp()
    await openSession()
    await waitFor(() => expect($('[data-log]')).toHaveTextContent('Hello! Who is this for?'))
    expect($('[data-log]')).toHaveTextContent('Tag books')
    expect($('.sub-meta')).toHaveTextContent('S-1 · idle · target sim/sandbox · opus · $0.100')
    const q0 = (await find('[data-question="0"]'))
    fireEvent.click(q0.querySelector('[data-option="A team"]')!)
    fireEvent.click(q0.querySelector('[data-option="Just me"]')!)
    expect(q0.querySelector('[data-option="Just me"]')).toHaveClass('on')
    expect(q0.querySelector('[data-option="A team"]')).not.toHaveClass('on')
    const q1 = $('[data-question="1"]')!
    fireEvent.click(q1.querySelector('[data-option="a"]')!)
    fireEvent.click(q1.querySelector('[data-option="b"]')!)
    fireEvent.click(q1.querySelector('[data-option="b"]')!)
    fireEvent.change(q1.querySelector('[data-other]')!, { target: { value: 'c' } })
    fireEvent.click($('#s-send-answers')!)
    await waitFor(() => expect(writes(calls)).toEqual([{ method: 'POST', url: '/api/sessions/S-1/reply', body: { text: 'Who uses it?\n→ Just me\n\nWhich?\n→ a; c' } }]))
  })

  it('confirms the brief, or sends a correction', async () => {
    const calls = session(() => ({ ...summary, pending: { id: 'b', name: 'submit_brief', input: { markdown: '# Brief: Tag books' } } }))
    const { $ } = renderApp()
    await openSession()
    await waitFor(() => expect($('[data-brief]')).toHaveTextContent('Tag books'))
    fireEvent.click($('#s-send')!)   // nothing typed: nothing sent
    expect($('#s-msg')).toHaveAttribute('placeholder', 'Say what is wrong or missing')
    fireEvent.change($('#s-msg')!, { target: { value: 'tags are per user' } })
    fireEvent.click($('#s-send')!)
    expect($('#s-msg')).toHaveValue('')
    fireEvent.click($('[data-bar] #s-confirm-brief')!)
    await waitFor(() => expect($('#toast')).toHaveTextContent('Brief saved as I-9'))
    expect(writes(calls).map((c) => [c.url, c.body])).toEqual([['/api/sessions/S-1/reply', { text: 'tags are per user' }], ['/api/sessions/S-1/brief', undefined]])
  })

  it('a New repo session confirms its product, and its stepper is Grill → Scaffold → Review → Merged', async () => {
    const product = '# Product: Todo\n\n## Features\n### Add a todo\nType it in.\n'
    const calls = session(() => ({ ...summary, kind: 'repo', newTarget: true, pending: { id: 'p', name: 'submit_product', input: { markdown: product } } }),
      { 'GET /api/sessions/S-1': { ...summary, kind: 'repo', newTarget: true, phase: { name: 'grill' } } })
    const { $ } = renderApp()
    await openSession()
    await waitFor(() => expect($('[data-brief]')).toHaveTextContent('Add a todo'))
    expect($('[data-stepper]')).toHaveTextContent('GrillScaffoldReviewMerged')
    expect($('[data-waiting]')).toHaveTextContent('Confirm the product below.')
    fireEvent.click($('#s-confirm-brief')!)
    await waitFor(() => expect($('#toast')).toHaveTextContent('Product saved as I-9'))
    expect(writes(calls).map((c) => c.url)).toEqual(['/api/sessions/S-1/brief'])
  })

  it('a new target: confirms the proposed scaffold with the repo it names', async () => {
    const calls = session(() => ({ ...summary, target: undefined, pending: { id: 'p', name: 'propose_scaffold', input: { repo: 'recipes', name: 'recipes', resource: 'Recipe', db: 'sqlite', ui: 'react', events: false, auth: true } } }))
    const { $ } = renderApp()
    await openSession()
    await waitFor(() => expect($('#sc-repo')).toHaveValue('recipes'))
    expect($('.sub-meta')).toHaveTextContent('target pending')
    expect($('[data-scaffold]')).toHaveTextContent('sim/')
    expect($('#sc-auth')).toBeChecked()
    fireEvent.change($('#sc-repo')!, { target: { value: 'recipes-box' } })
    fireEvent.change($('#sc-db')!, { target: { value: 'postgres' } })
    fireEvent.change($('#sc-ui')!, { target: { value: 'blazor' } })
    fireEvent.change($('#sc-name')!, { target: { value: 'box' } })
    fireEvent.change($('#sc-resource')!, { target: { value: 'Card' } })
    fireEvent.click($('#sc-events')!)
    fireEvent.click($('#s-confirm-scaffold')!)
    await waitFor(() => expect(writes(calls)).toHaveLength(1))
    expect(writes(calls)[0].body).toEqual({
      text: 'Scaffold confirmed: repo recipes-box, name box, resource Card, data store postgres, front end blazor, with events.',
      scaffold: { repo: 'recipes-box', name: 'box', resource: 'Card', db: 'postgres', ui: 'blazor', events: true, auth: true },
    })
  })

  it('a new target: offers db none and appservice-free hosting, as the scaffold check does', async () => {
    const calls = session(() => ({ ...summary, target: undefined, pending: { id: 'p', name: 'propose_scaffold', input: { repo: 'flagboard', name: 'flagboard', resource: 'Flag', db: 'none', ui: 'react', events: false, auth: true } } }))
    const { $ } = renderApp()
    await openSession()
    await waitFor(() => expect($('#sc-repo')).toHaveValue('flagboard'))
    expect([...($('#sc-db') as HTMLSelectElement).options].map((o) => o.value)).toEqual(['sqlite', 'sqlserver', 'postgres', 'none'])
    expect($('#sc-db')).toHaveValue('none')
    expect([...($('#sc-hosting') as HTMLSelectElement).options].map((o) => o.value)).toEqual(['containerapps', 'appservice-free'])
    expect($('#sc-hosting')).toHaveValue('containerapps')
    fireEvent.change($('#sc-hosting')!, { target: { value: 'appservice-free' } })
    fireEvent.click($('#s-confirm-scaffold')!)
    await waitFor(() => expect(writes(calls)).toHaveLength(1))
    expect(writes(calls)[0].body).toEqual({
      text: 'Scaffold confirmed: repo flagboard, name flagboard, resource Flag, data store none, front end react, no events, hosting appservice-free.',
      scaffold: { repo: 'flagboard', name: 'flagboard', resource: 'Flag', db: 'none', ui: 'react', events: false, auth: true, hosting: 'appservice-free' },
    })
  })

  // Spec 40, U1: Not yet keeps the conversation open; the server closes the session once every spec is approved or rejected.
  it('decides each spec, edits one, keeps a Not yet open to change, and closes with the last approval', async () => {
    const specs = (n: number) => [
      { k: 1, title: 'Tag a book', decision: n >= 1 ? 'approved' : undefined, job: n >= 1 ? 'J-2' : undefined },
      { k: 2, title: 'Filter by tag', decision: n >= 3 ? 'approved' : n >= 2 ? 'backlog' : undefined, job: n >= 2 ? 'J-3' : undefined },
    ]
    const calls = session((n) => ({ ...summary, idea: 'I-9', status: n >= 3 ? 'closed' : 'idle', specs: specs(n) }), {
      'GET /state/ideas/I-9/spec-1.md': '# Spec: Tag a book',
      'GET /state/ideas/I-9/spec-2.md': '# Spec: Filter by tag',
    })
    const { $ } = renderApp()
    await openSession()
    await waitFor(() => expect($('[data-spec="1"] [data-spec-md]')).toHaveTextContent('Spec: Tag a book'))
    fireEvent.click($('[data-spec="1"] [data-edit]')!)
    await waitFor(() => expect($('[data-spec="1"] textarea')).toHaveValue('# Spec: Tag a book'))
    fireEvent.change($('[data-spec="1"] textarea')!, { target: { value: '# Spec: Tag a book, edited' } })
    fireEvent.click($('[data-spec="1"] [data-save]')!)
    await waitFor(() => expect($('#toast')).toHaveTextContent('Spec 1 saved'))
    fireEvent.click($('[data-spec="1"] [data-decide="approved"]')!)
    await waitFor(() => expect($('[data-spec="1"]')).toHaveTextContent('approved J-2'))
    fireEvent.click($('[data-spec="2"] [data-decide="backlog"]')!)
    await waitFor(() => expect($('[data-spec="2"]')).toHaveTextContent('not yet J-3'))
    expect($('#toast')).toHaveTextContent('Spec 2 waits: change it here with Claude, or approve it later')
    expect($('#backdrop')).toHaveClass('open')
    expect($('#s-msg')).toBeEnabled()
    expect([...$('[data-spec="2"]')!.querySelectorAll<HTMLElement>('[data-decide]')].map((b) => b.dataset.decide)).toEqual(['approved', 'rejected'])
    expect($('[data-spec="2"] [data-edit]')).toBeEnabled()
    fireEvent.click($('[data-spec="2"] [data-decide="approved"]')!)
    await waitFor(() => expect($('#backdrop')).not.toHaveClass('open'))
    expect($('#toast')).toHaveTextContent('I-9 done: J-2, J-3 approved')
    expect(writes(calls).map((c) => [c.method, c.url, c.body])).toEqual([
      ['PUT', '/api/sessions/S-1/specs/1', '# Spec: Tag a book, edited'],
      ['POST', '/api/sessions/S-1/specs/1', { decision: 'approved' }],
      ['POST', '/api/sessions/S-1/specs/2', { decision: 'backlog' }],
      ['POST', '/api/sessions/S-1/specs/2', { decision: 'approved' }],
    ])
  })

  it('every spec rejected closes the session as failed', async () => {
    const calls = session((n) => ({ ...summary, idea: 'I-9', status: n >= 1 ? 'closed' : 'idle', specs: [{ k: 1, title: 'One', decision: n >= 1 ? 'rejected' : undefined }] }))
    const { $ } = renderApp()
    await openSession()
    fireEvent.click(await find('[data-spec="1"] [data-decide="rejected"]'))
    await waitFor(() => expect($('#toast')).toHaveTextContent('I-9 closed: every spec rejected'))
    expect(writes(calls)).toEqual([{ method: 'POST', url: '/api/sessions/S-1/specs/1', body: { decision: 'rejected' } }])
  })

  it('a new-repo session shows its phase as a stepper, with no Approve or Write specs button', async () => {
    const boot = { ...summary, target: 'sim/shelf', newTarget: true, idea: 'I-9', bootstrap: 'J-1' }
    session(() => boot, {
      'GET /api/sessions/S-1': { ...boot, phase: { name: 'scaffold', job: 'J-1', stage: 'review', pr: null } },
      'GET /state/jobs/J-1/spec.md': '# Bootstrap',
    }, { jobs: [job('J-1', 'review', { kind: 'bootstrap' })], ideas: [{ id: 'I-9', text: 'x', status: 'waiting' }] })
    const { $, $$ } = renderApp()
    await openSession()
    await waitFor(() => expect($('[data-step="scaffold"]')).toHaveAttribute('data-state', 'now'))
    expect($$('[data-step]').map((e) => `${e.textContent}:${e.dataset.state}`)).toEqual(['Brief:done', 'Scaffold (J-1):now', 'Specs:todo', 'Build:todo'])
    expect($('[data-waiting]')).toHaveTextContent('J-1 is scaffolding shelf (in review). Nothing to do until it is ready for review.')
    await waitFor(() => expect($('[data-boot-spec]')).toHaveTextContent('Bootstrap'))
    expect($('#s-approve-boot')).toBeNull()
    expect($('#s-write-specs')).toBeNull()
    expect($('#s-merge-boot')).toBeNull()
  })

  it('a scaffold that is merging from the board offers no second Merge', async () => {
    const boot = { ...summary, target: 'sim/shelf', newTarget: true, idea: 'I-9', bootstrap: 'J-1' }
    session(() => boot, {
      'GET /api/sessions/S-1': { ...boot, phase: { name: 'scaffold', job: 'J-1', stage: 'ready', pr: null } },
      'GET /api/merging': ['J-1'],
    }, { jobs: [job('J-1', 'ready', { kind: 'bootstrap' })], ideas: [] })
    const { $ } = renderApp()
    await openSession()
    await waitFor(() => expect($('#s-merge-boot')).toHaveTextContent('Merging…'))
    expect($('#s-merge-boot')).toBeDisabled()
  })

  it('a ready scaffold offers its PR and Merge, which is the usual move to Done', async () => {
    const boot = { ...summary, target: 'sim/shelf', newTarget: true, idea: 'I-9', bootstrap: 'J-1' }
    const calls = session(() => boot, {
      'GET /api/sessions/S-1': { ...boot, phase: { name: 'scaffold', job: 'J-1', stage: 'ready', pr: { number: 4, url: 'https://gh/pr/4' } } },
      'POST /api/jobs/J-1/move': { ok: true, message: 'merged' },
    }, { jobs: [job('J-1', 'ready', { kind: 'bootstrap', pr: { number: 4, url: 'https://gh/pr/4' } })], ideas: [] })
    const { $ } = renderApp()
    await openSession()
    await waitFor(() => expect($('[data-waiting]')).toHaveTextContent('J-1 is ready for review: merge the shelf scaffold.'))
    expect($('#s-boot-pr')).toHaveAttribute('href', 'https://gh/pr/4')
    expect($('[data-phase-info]')).toHaveTextContent('next PR sync')
    fireEvent.click($('#s-merge-boot')!)
    await waitFor(() => expect(writes(calls)).toEqual([{ method: 'POST', url: '/api/jobs/J-1/move', body: { to: 'done' } }]))
  })

  it('a new-repo session stays open once every spec is decided, showing the build', async () => {
    const boot = { ...summary, target: 'sim/shelf', newTarget: true, idea: 'I-9', bootstrap: 'J-1' }
    const specs = (n: number) => [{ k: 1, title: 'Shelve a book', decision: n >= 1 ? 'approved' : undefined, job: n >= 1 ? 'J-2' : undefined }]
    let n = 0
    const calls = session((m) => { n = m; return { ...boot, specs: specs(m), status: m >= 1 ? 'closed' : 'idle' } }, {
      'GET /api/sessions/S-1': () => (n >= 1
        ? { ...boot, phase: { name: 'build', jobs: [{ id: 'J-2', title: 'Shelve a book', stage: 'build', pr: null, deploy: null }] } }
        : { ...boot, phase: { name: 'specs' } }),
      'GET /state/ideas/I-9/spec-1.md': '# Spec: Shelve a book',
    })
    const { $ } = renderApp()
    await openSession()
    fireEvent.click(await find('[data-spec="1"] [data-decide="approved"]'))
    await waitFor(() => expect($('[data-step="build"]')).toHaveAttribute('data-state', 'now'))
    await waitFor(() => expect($('[data-build-job="J-2"]')).toHaveTextContent('J-2 Shelve a book building'))
    expect($('#backdrop')).toHaveClass('open')
    expect(writes(calls).map((c) => c.url)).toEqual(['/api/sessions/S-1/specs/1'])
  })

  it('an existing-repo session has the stepper too, with nothing to scaffold', async () => {
    session(() => ({ ...summary }), { 'GET /api/sessions/S-1': { ...summary, phase: { name: 'brief' } } })
    const { $ } = renderApp()
    await openSession()
    await waitFor(() => expect($('[data-stepper]')).toHaveTextContent('BriefSpecsBuild'))
    expect($('[data-phase-info]')).toBeNull()
  })

  // Spec 40: a finished phase can be opened again to read, during the session and after it has closed.
  it('a finished phase opens again to read, and Back returns to what is waiting', async () => {
    session(() => ({ ...summary, status: 'closed', idea: 'I-9', specs: [{ k: 1, title: 'Tag a book', decision: 'approved', job: 'J-5' }, { k: 2, title: 'Dropped', decision: 'rejected' }] }), {
      'GET /api/sessions/S-1': { ...summary, phase: { name: 'build', jobs: [{ id: 'J-5', title: 'Tag a book', stage: 'build' }] } },
      'GET /state/ideas/I-9/brief.md': '# Brief: Tag books', 'GET /state/ideas/I-9/spec-1.md': '# Spec: Tag a book' })
    const { $, $$ } = renderApp()
    await openSession()
    fireEvent.click(await find('[data-step="brief"] button'))
    await waitFor(() => expect($('[data-act] [data-brief]')).toHaveTextContent('Brief: Tag books'))
    expect($('[data-build]')).toBeNull()
    fireEvent.click($('[data-step="specs"] button')!)
    await waitFor(() => expect($('[data-spec="1"] [data-spec-md]')).toHaveTextContent('Spec: Tag a book'))
    expect($('[data-spec="1"]')).toHaveTextContent('approved J-5')
    expect($('[data-spec="2"]')).toHaveTextContent('rejected')
    expect($$('[data-decide]')).toHaveLength(0)
    expect($('[data-step="build"] button')).toBeNull()   // where it is: nothing to go back to
    fireEvent.click($('#s-back')!)
    expect(await find('[data-build-job="J-5"]')).toBeInTheDocument()
  })

  it('a turn in error retries; a running turn shows the live stream; a closed session says so', async () => {
    const calls = session(() => ({ ...summary, status: 'error', error: 'model refused' }))
    const r = renderApp()
    await openSession()
    await waitFor(() => expect(r.$('.flagbox')).toHaveTextContent('model refused'))
    fireEvent.click(r.$('#s-retry')!)
    await waitFor(() => expect(writes(calls)).toEqual([{ method: 'POST', url: '/api/sessions/S-1/reply', body: { text: '' } }]))
    r.unmount()

    session(() => ({ ...summary, status: 'running' }), { 'GET /state/sessions/S-1/stream.jsonl': '{"type":"text","text":"Thinking about it"}\n' })
    const r2 = renderApp()
    await openSession()
    await waitFor(() => expect(r2.$('[data-act]')).toHaveTextContent('Claude is working…'))
    expect(r2.$('.msg.live')).toHaveTextContent('Thinking about it')
    expect(r2.$('#session-abandon-btn')).toBeNull()
    expect(r2.$('#s-msg')).toBeDisabled()
    r2.unmount()

    session(() => ({ ...summary, status: 'closed' }))
    const r3 = renderApp()
    await openSession()
    await waitFor(() => expect(r3.$('[data-act]')).toHaveTextContent('This session is closed.'))
    expect(r3.$('#s-msg')).toBeNull()
  })

  it('a running turn says what Claude is writing, how much and for how long', async () => {
    const ts = new Date(Date.now() - 125_000).toISOString()
    const stream = [{ type: 'start', ts }, { type: 'progress', doing: 'write_prototype', chars: 12_400 }].map((x) => JSON.stringify(x)).join('\n')
    session(() => ({ ...summary, status: 'running' }), { 'GET /state/sessions/S-1/stream.jsonl': stream })
    const { $ } = renderApp()
    await openSession()
    await waitFor(() => expect($('[data-working]')).toHaveTextContent(/Claude is writing the prototype: 12 KB so far.*2m \d+s/))
  })

  it('Close session closes it as failed, and Abandon abandons it', async () => {
    const calls = session(() => ({ ...summary, base: 'J-4', newTarget: true }))
    const { $ } = renderApp()
    await openSession()
    await waitFor(() => expect($('.sub-meta')).toHaveTextContent('(new) · base factory/J-4'))
    fireEvent.click($('#s-close')!)
    await waitFor(() => expect($('#toast')).toHaveTextContent('S-1 closed'))
    expect(writes(calls)).toEqual([{ method: 'POST', url: '/api/sessions/S-1/close', body: { failed: true, reason: 'closed in session before every spec was decided' } }])
    await openSession()
    fireEvent.click(await find('#session-abandon-btn'))
    await waitFor(() => expect(writes(calls).at(-1)).toEqual({ method: 'POST', url: '/api/sessions/S-1/close', body: { abandon: true } }))
  })

  it('a refused reply says why', async () => {
    session(() => ({ ...summary }), { 'POST /api/sessions/S-1/reply': { ok: false, message: 'a turn is running' } })
    const { $ } = renderApp()
    await openSession()
    fireEvent.change(await find('#s-msg'), { target: { value: 'hi' } })
    fireEvent.click($('#s-send')!)
    await waitFor(() => expect($('#toast')).toHaveTextContent('a turn is running'))
  })
})

describe('session notices', () => {
  const boot = { id: 'S-1', target: 'sim/shelf', text: 'A shelf', status: 'idle', idea: 'I-9', bootstrap: 'J-1', newTarget: true }

  it('a card says where its session is', async () => {
    fakeServer({ 'GET /api/sessions': [{ ...boot, phase: { name: 'scaffold', job: 'J-1', stage: 'ready', pr: null } }] })
    renderApp()
    await waitFor(async () => expect(await find('[data-session="S-1"] [data-session-state]')).toHaveTextContent('Ready: merge the scaffold'))
  })

  it('a notice recorded after the page loaded shows once, as a toast and a browser notification; older ones do not', async () => {
    const shown = vi.fn()
    vi.stubGlobal('Notification', Object.assign(function (this: unknown, title: string, o: { body: string }) { shown(title, o.body) }, { permission: 'granted', requestPermission: vi.fn() }))
    const future = new Date(Date.now() + 60_000).toISOString()
    let notices: Record<string, string> = { 'scaffold-ready': '2020-01-01T00:00:00Z' }
    fakeServer({ 'GET /api/sessions': () => [{ ...boot, notices, phase: { name: 'specs' } }] })
    const { $ } = renderApp()
    await find('[data-session="S-1"]')
    await new Promise((r) => setTimeout(r, 50))
    expect(shown).not.toHaveBeenCalled()
    notices = { ...notices, 'specs-ready': future }
    await waitFor(() => expect(shown).toHaveBeenCalledWith('Factory', 'Specs for I-9 are ready to approve'), { timeout: 4000 })
    expect($('#toast')).toHaveTextContent('Specs for I-9 are ready to approve')
    await new Promise((r) => setTimeout(r, 1700))
    expect(shown).toHaveBeenCalledTimes(1)
  })

  it('the scaffold notice names the job and the repo, with no notification unless granted', async () => {
    vi.stubGlobal('Notification', Object.assign(vi.fn(), { permission: 'default', requestPermission: vi.fn() }))
    const future = new Date(Date.now() + 60_000).toISOString()
    fakeServer({ 'GET /api/sessions': [{ ...boot, notices: { 'scaffold-ready': future }, phase: { name: 'scaffold', job: 'J-1', stage: 'ready', pr: null } }] })
    const { $ } = renderApp()
    await waitFor(() => expect($('#toast')).toHaveTextContent('J-1 is ready for review: merge the shelf scaffold'))
    expect(Notification).not.toHaveBeenCalled()
  })
})

describe('New idea', () => {
  it('lists the repos after Add new, A to Z without regard to case, offers unmerged jobs as a base, and starts a session', async () => {
    const calls = fakeServer({
      'GET /api/repos': ['sim/sandbox', 'sim/Zed', 'sim/other'],
      'POST /api/sessions': { ok: true, message: 'S-7' },
      'GET /state/sessions/S-7/session.json': { ...summary, id: 'S-7' },
    }, { jobs: [job('J-1', 'ready', { pr: { number: 1, url: 'u' } }), job('J-2', 'done', { pr: { number: 2, url: 'u' } }), job('J-3', 'backlog')], ideas: [] })
    const { $, $$ } = renderApp()
    fireEvent.click(await find('#new-idea-btn'))
    await waitFor(() => expect($$('#s-target option').map((o) => o.getAttribute('value'))).toEqual(['+new', 'sim/other', 'sim/sandbox', 'sim/Zed', '+other']))
    expect($('#s-base-row')).not.toBeVisible()
    fireEvent.change($('#s-target')!, { target: { value: 'sim/sandbox' } })
    expect($('#s-base-row')).toBeVisible()
    expect($$('#s-base option').map((o) => o.textContent)).toEqual(['main', 'J-1: job J-1 (unmerged, ready)'])
    fireEvent.change($('#s-base')!, { target: { value: 'J-1' } })
    fireEvent.change($('#s-text')!, { target: { value: ' tag list ' } })
    fireEvent.click($('#s-start')!)
    await waitFor(() => expect($('.sub-meta')).toHaveTextContent('S-7'))
    expect(writes(calls)).toEqual([{ method: 'POST', url: '/api/sessions', body: { target: 'sim/sandbox', text: 'tag list', base: 'J-1' } }])
  })

  it('picking New repo says the bootstrap scaffolds it with its features, and asks once for notifications', async () => {
    const ask = vi.fn(async () => 'granted')
    const N = Object.assign(vi.fn(), { permission: 'default', requestPermission: ask })
    vi.stubGlobal('Notification', N)
    fakeServer({ 'GET /api/repos': ['sim/sandbox'], 'POST /api/sessions': { ok: false, message: 'stopped' } })
    const { $ } = renderApp()
    // Never on load.
    fireEvent.click(await find('#new-idea-btn'))
    await waitFor(() => expect($('#s-new-note')).toHaveTextContent('a bootstrap job scaffolds it with them as docs/PRODUCT.md. You start each feature on the Epics page once you merge it.'))
    expect(ask).not.toHaveBeenCalled()
    fireEvent.change($('#s-target')!, { target: { value: 'sim/sandbox' } })
    expect($('#s-new-note')).toBeNull()
    fireEvent.change($('#s-target')!, { target: { value: '+new' } })
    expect(ask).toHaveBeenCalledTimes(1)
    N.permission = 'granted'
    fireEvent.change($('#s-target')!, { target: { value: 'sim/sandbox' } })
    fireEvent.change($('#s-target')!, { target: { value: '+new' } })
    fireEvent.change($('#s-text')!, { target: { value: 'a shelf' } })
    fireEvent.click($('#s-start')!)
    await waitFor(() => expect($('#toast')).toHaveTextContent('stopped'))
    expect(ask).toHaveBeenCalledTimes(1)
  })

  it('starting a new repo straight away also asks, once, if it was never asked', async () => {
    const ask = vi.fn(async () => 'denied')
    vi.stubGlobal('Notification', Object.assign(vi.fn(), { permission: 'default', requestPermission: ask }))
    fakeServer({ 'GET /api/repos': [], 'POST /api/sessions': { ok: false, message: 'stopped' } })
    const { $ } = renderApp()
    fireEvent.click(await find('#new-idea-btn'))
    fireEvent.change(await find('#s-text'), { target: { value: 'a shelf' } })
    fireEvent.click($('#s-start')!)
    await waitFor(() => expect(ask).toHaveBeenCalledTimes(1))
  })

  it('Add new needs no repo; Other takes one; a refusal says why', async () => {
    const calls = fakeServer({ 'GET /api/repos': { ok: false, message: 'GitHub App not installed' }, 'POST /api/sessions': { ok: false, message: 'stopped' } })
    const { $ } = renderApp()
    fireEvent.click(await find('#new-idea-btn'))
    await waitFor(() => expect($('#s-repos-note')).toHaveTextContent('GitHub App not installed'))
    fireEvent.change($('#s-text')!, { target: { value: 'a recipe box' } })
    fireEvent.click($('#s-start')!)
    await waitFor(() => expect($('#toast')).toHaveTextContent('stopped'))
    fireEvent.change($('#s-target')!, { target: { value: '+other' } })
    expect($('#s-other')).toBeVisible()
    fireEvent.change($('#s-other')!, { target: { value: 'me/mine' } })
    fireEvent.click($('#s-start')!)
    await waitFor(() => expect(writes(calls).map((c) => c.body)).toEqual([{ new: true, text: 'a recipe box' }, { target: 'me/mine', text: 'a recipe box' }]))
  })
})

// Spec 30: the prototype opens in a window of its own. Spec 40, U9: Open prototype is the bar's main button.
describe('a prototype', () => {
  const shown = { ...summary, idea: 'I-9', pending: { id: 'p', name: 'submit_prototype', input: { summary: 'A loans list and a lend form.' } } }
  const withPhase = { 'GET /api/sessions/S-1': { ...summary, idea: 'I-9', phase: { name: 'prototype', files: 3 } } }

  it('opens the prototype in its own window, not in the modal, and Approve approves it', async () => {
    const calls = session(() => shown, { ...withPhase, 'POST /api/sessions/S-1/prototype/approve': { ok: true, message: 'prototype approved' } })
    const { $ } = renderApp()
    await openSession()
    const link = await find('#modal [data-open-prototype]')
    expect(link).toHaveAttribute('href', '/api/ideas/I-9/prototype/index.html')
    expect(link).toHaveAttribute('target', '_blank')
    expect(link).toHaveAttribute('rel', 'noopener noreferrer')
    expect($('iframe')).toBeNull()
    expect($('[data-prototype-summary]')).toHaveTextContent('A loans list and a lend form.')
    expect($('#s-approve-prototype')).not.toHaveClass('bg-brand')
    fireEvent.click($('#s-approve-prototype')!)
    await waitFor(() => expect($('#toast')).toHaveTextContent('Prototype approved. The card is in Ideas now'))
    expect(writes(calls).map((c) => c.url)).toEqual(['/api/sessions/S-1/prototype/approve'])
  })

  it('a message sends what to change', async () => {
    const calls = session(() => shown, withPhase)
    const { $ } = renderApp()
    await openSession()
    await waitFor(() => expect($('#s-msg')).toHaveAttribute('placeholder', 'Say what should change'))
    fireEvent.change($('#s-msg')!, { target: { value: 'a bigger table' } })
    fireEvent.click($('#s-send')!)
    await waitFor(() => expect(writes(calls)).toEqual([{ method: 'POST', url: '/api/sessions/S-1/reply', body: { text: 'a bigger table' } }]))
  })

  // Only submit_prototype offers Approve; the human can ask for it in the message box.
  it('offers no Approve for a written prototype the turn did not submit', async () => {
    session(() => ({ ...summary, idea: 'I-9' }), withPhase)
    const { $ } = renderApp()
    await openSession()
    await find('#modal [data-open-prototype]')
    expect($('#s-approve-prototype')).toBeNull()
    expect($('#s-msg')).toBeInTheDocument()
  })

  it('offers no prototype to open before it has a file', async () => {
    session(() => ({ ...summary, idea: 'I-9' }), { 'GET /api/sessions/S-1': { ...summary, idea: 'I-9', phase: { name: 'prototype', files: 0 } } })
    const { $ } = renderApp()
    await openSession()
    await waitFor(() => expect($('[data-log]')).toHaveTextContent('Hello!'))
    expect($('[data-open-prototype]')).toBeNull()
  })

  it('approves a submitted prototype from its card, without opening the window', async () => {
    let pending: string | null = 'submit_prototype'
    const now = () => ({ ...summary, idea: 'I-9', pending, phase: { name: 'prototype', files: 3 } })
    const calls = session(() => shown, { 'GET /api/sessions': () => [now()], 'POST /api/sessions/S-1/prototype/approve': () => { pending = null; return { ok: true, message: 'prototype approved' } } })
    const { $ } = renderApp()
    const button = await find('[data-session="S-1"] [data-approve-prototype]')
    expect(button).toHaveTextContent('Approve prototype')
    expect(button).not.toHaveClass('bg-brand')
    fireEvent.click(button)
    await waitFor(() => expect($('#toast')).toHaveTextContent('Prototype approved. The card is in Ideas now'))
    expect(writes(calls).map((c) => c.url)).toEqual(['/api/sessions/S-1/prototype/approve'])
    expect($('#modal')).toBeNull()
    // Approved, or never submitted: it can be opened, not approved.
    await waitFor(() => expect($('[data-approve-prototype]')).toBeNull())
    expect($('[data-session="S-1"] [data-open-prototype]')).toBeInTheDocument()
  })

  it('a refused approval on the card says why', async () => {
    session(() => shown, { 'GET /api/sessions': [{ ...summary, idea: 'I-9', pending: 'submit_prototype', phase: { name: 'prototype', files: 3 } }],
      'POST /api/sessions/S-1/prototype/approve': { ok: false, message: 'a turn is running' } })
    const { $ } = renderApp()
    fireEvent.click(await find('[data-approve-prototype]'))
    await waitFor(() => expect($('#toast')).toHaveTextContent('a turn is running'))
    expect($('[data-approve-prototype]')).toBeEnabled()
  })

  it('hides Open prototype, on the card and in the window, while Claude changes it', async () => {
    let status = 'running'
    const now = () => ({ ...summary, idea: 'I-9', status, phase: { name: 'prototype', files: 3 } })
    session(() => now(), { 'GET /api/sessions': () => [now()], 'GET /api/sessions/S-1': () => now() })
    const { $, $$ } = renderApp()
    await openSession()
    await find('[data-working]')
    await waitFor(() => expect($('#session-abandon-btn')).toBeNull())
    expect($$('[data-open-prototype]')).toHaveLength(0)
    status = 'idle'
    await waitFor(() => expect($$('[data-open-prototype]')).toHaveLength(2), { timeout: 4000 })
    expect($('#modal [data-bar]')).toContainElement($('#prototype-btn'))
  })

  it('puts Open prototype on the card, as its main button, and first in the bar of the modal', async () => {
    session(() => ({ ...summary, idea: 'I-9' }), { ...withPhase, 'GET /api/sessions': [{ ...summary, idea: 'I-9', phase: { name: 'prototype', files: 3 } }] })
    const { $ } = renderApp()
    expect(await find('[data-column="prototype"] [data-session]')).toBeInTheDocument()
    const onCard = $('[data-column="prototype"] a[data-open-prototype]')
    expect(onCard).toHaveAttribute('href', '/api/ideas/I-9/prototype/index.html')
    expect(onCard).toHaveClass('bg-brand')
    await openSession()
    const link = await find('#modal #prototype-btn')
    expect($('#modal [data-bar]')).toContainElement(link)
    expect(link).toHaveTextContent('Open prototype')
    expect(link).toHaveClass('bg-brand')
  })
})
