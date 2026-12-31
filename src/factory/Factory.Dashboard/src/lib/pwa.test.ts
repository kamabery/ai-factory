// Spec 25: the installable app. The page links the manifest, registers a service worker that caches nothing, and
// turns board transitions into one notification each.
import { describe, expect, it, vi } from 'vitest'
import indexHtml from '../../index.html?raw'
import manifestText from '../../public/manifest.webmanifest?raw'
import swText from '../../public/sw.js?raw'
import { alertsFor, issueAsks, newAsks, pollsHidden, registerServiceWorker, sessionAsks, sessionWaits, showBadge, waitingCount } from '@/lib/pwa'
import type { Issue } from '@/lib/issues'
import type { SessionSummary } from '@/lib/types'
import { job } from '@/test/server'

const issue = (id: string, status: Issue['status'], extra: Partial<Issue> = {}) => ({ id, kind: 'template', status, proposal: null, ...extra }) as Issue
const proposal = { fix: 'f', changes: [], size: 'Small', person: null }
const session = (id: string, extra: Partial<SessionSummary> = {}): SessionSummary => ({ id, text: 'x', status: 'idle', phase: { name: 'brief' }, ...extra })

describe('the manifest and the service worker', () => {
  it('the page links the manifest', () => {
    expect(indexHtml).toContain('<link rel="manifest" href="/manifest.webmanifest" />')
  })

  it('the manifest names an installable standalone app with 192 and 512 px icons', () => {
    const m = JSON.parse(manifestText)
    expect(m.name).toBe('AI Factory')
    expect(m.display).toBe('standalone')
    expect(m.start_url).toBe('/')
    expect(m.icons.map((i: { src: string; sizes: string; type: string }) => [i.src, i.sizes, i.type])).toEqual([
      ['/icon-192.png', '192x192', 'image/png'],
      ['/icon-512.png', '512x512', 'image/png'],
    ])
  })

  it('the service worker caches nothing', () => {
    expect(swText).not.toMatch(/caches\.|respondWith/)
  })

  it('registers /sw.js where service workers exist, and does nothing where they do not', () => {
    const register = vi.fn(async () => ({}))
    registerServiceWorker({ serviceWorker: { register } } as unknown as Navigator)
    expect(register).toHaveBeenCalledWith('/sw.js')
    expect(() => registerServiceWorker({} as Navigator)).not.toThrow()
  })
})

describe('notifications', () => {
  const canary = (status: string) => ({ status })

  it('the first read of the board is the baseline: nothing is notified', () => {
    const r = alertsFor(null, [job('J-1', 'ready'), job('J-2', 'blocked')], canary('failed'))
    expect(r.messages).toEqual([])
  })

  it('a job reaching ready, a job reaching blocked, and a failed canary each notify once', () => {
    let r = alertsFor(null, [job('J-1', 'build'), job('J-2', 'deploy')], canary('running'))
    r = alertsFor(r.seen, [job('J-1', 'ready'), job('J-2', 'blocked')], canary('failed'))
    expect(r.messages).toEqual(['J-1 is ready for review', 'J-2 is blocked', 'The canary failed'])
    r = alertsFor(r.seen, [job('J-1', 'ready'), job('J-2', 'blocked')], canary('failed'))
    expect(r.messages).toEqual([])
  })

  it('a new job that lands straight in ready after the first read notifies', () => {
    const r = alertsFor(alertsFor(null, [], null).seen, [job('J-9', 'ready')], null)
    expect(r.messages).toEqual(['J-9 is ready for review'])
  })

  it('a canary run that fails between two reads, never seen running, notifies once', () => {
    // Live, 2026-11-30: the sign-in smoke failed in seconds (no Playwright), so no read saw the run as running.
    let r = alertsFor(null, [], { status: 'pass', startedAt: 't1' })
    r = alertsFor(r.seen, [], { status: 'failed', startedAt: 't2' })
    expect(r.messages).toEqual(['The canary failed'])
    r = alertsFor(r.seen, [], { status: 'failed', startedAt: 't2' })
    expect(r.messages).toEqual([])
    r = alertsFor(r.seen, [], { status: 'failed', startedAt: 't3' })
    expect(r.messages).toEqual(['The canary failed'])
  })

  it('a failed canary first read after the board baseline is stale news: nothing', () => {
    const r = alertsFor(alertsFor(null, [], null).seen, [], { status: 'failed', startedAt: 't1' })
    expect(r.messages).toEqual([])
  })

  it('a board read that failed and came back empty repeats nothing', () => {
    let r = alertsFor(null, [job('J-1', 'ready')], null)
    r = alertsFor(r.seen, [], null)
    expect(alertsFor(r.seen, [job('J-1', 'ready')], null).messages).toEqual([])
  })

  it('only a board on this machine is read while hidden: a cloud one has to be able to sleep', () => {
    expect(['localhost', '127.0.0.1', 'board.example.azurecontainerapps.io'].map(pollsHidden)).toEqual([true, true, false])
  })

  it('other moves notify nothing', () => {
    const r = alertsFor(alertsFor(null, [job('J-1', 'backlog')], null).seen, [job('J-1', 'approved')], canary('pass'))
    expect(r.messages).toEqual([])
  })
})

describe('what an issue or a session asks', () => {
  it('an issue asks for an approval, for a person, or for an answer', () => {
    expect(issueAsks([
      issue('ISS-1', 'proposed', { proposal }), issue('ISS-2', 'proposed', { proposal, kind: 'factory' }), issue('ISS-3', 'proposed', { proposal: { ...proposal, person: 'in .claude' } }),
      issue('ISS-4', 'proposed', { proposal: { ...proposal, close: 'fixed' } }), issue('ISS-5', 'asking'), issue('ISS-6', 'open'), issue('ISS-7', 'writing'), issue('ISS-8', 'fixing'),
    ])).toEqual({
      'ISS-1': 'ISS-1 has a proposed fix to approve', 'ISS-2': 'ISS-2 has a proposal for you', 'ISS-3': 'ISS-3 has a proposal for you',
      'ISS-4': 'ISS-4 has a proposal for you', 'ISS-5': 'ISS-5 has a question for you', 'ISS-6': null, 'ISS-7': null, 'ISS-8': null,
    })
  })

  it('a session asks with a brief, a product or a prototype, once its turn has ended', () => {
    expect(sessionAsks([
      session('S-1', { pending: 'submit_brief' }), session('S-2', { pending: 'submit_product' }), session('S-3', { pending: 'submit_prototype' }),
      session('S-4', { pending: 'ask_questions' }), session('S-5'), session('S-6', { pending: 'submit_brief', status: 'running' }),
    ])).toEqual({
      'S-1': 'The brief in S-1 is ready for you', 'S-2': 'The product in S-2 is ready for you', 'S-3': 'The prototype in S-3 is ready for you',
      'S-4': null, 'S-5': null, 'S-6': null,
    })
  })

  it('the first read is the baseline, and each ask is said once until it is asked again', () => {
    let r = newAsks(null, { a: 'a asks' })
    expect(r.messages).toEqual([])
    r = newAsks(r.seen, { a: 'a asks', b: 'b asks' })
    expect(r.messages).toEqual(['b asks'])
    r = newAsks(r.seen, { a: null, b: 'b asks' })
    expect(r.messages).toEqual([])
    r = newAsks(r.seen, { a: 'a asks', b: 'b asks' })
    expect(r.messages).toEqual(['a asks'])
  })

  it('a read that failed and came back empty repeats nothing', () => {
    const r = newAsks(newAsks(null, { a: 'a asks' }).seen, {})
    expect(newAsks(r.seen, { a: 'a asks' }).messages).toEqual([])
  })
})

describe('the badge', () => {
  it('counts the jobs waiting on the human: ready and blocked', () => {
    expect(waitingCount([job('J-1', 'ready'), job('J-2', 'blocked'), job('J-3', 'build'), job('J-4', 'done')], [], [])).toBe(2)
  })

  it('counts the issues on Your move', () => {
    expect(waitingCount([], [issue('ISS-1', 'proposed', { proposal }), issue('ISS-2', 'asking'), issue('ISS-3', 'open'), issue('ISS-4', 'writing'), issue('ISS-5', 'fixing')], [])).toBe(2)
  })

  it('counts the sessions whose turn is the human\'s, and not a scaffold or an epic', () => {
    const yours = [session('S-1'), session('S-2', { pending: 'submit_brief' }), session('S-3', { phase: { name: 'specs', undecided: 2 } }), session('S-4', { phase: { name: 'prototype' } })]
    const not = [session('S-5', { status: 'running' }), session('S-6', { phase: { name: 'scaffold', stage: 'ready' } }), session('S-7', { phase: { name: 'review' } }), session('S-8', { phase: { name: 'merged' } })]
    expect(yours.map(sessionWaits)).toEqual([true, true, true, true])
    expect(not.map(sessionWaits)).toEqual([false, false, false, false])
    expect(waitingCount([job('J-1', 'ready')], [], [...yours, ...not])).toBe(5)
  })

  it('is set to the count, cleared at 0, and skipped where there are no badges', () => {
    const setAppBadge = vi.fn(async () => {})
    const clearAppBadge = vi.fn(async () => {})
    const nav = { setAppBadge, clearAppBadge } as unknown as Navigator
    showBadge(3, nav)
    showBadge(0, nav)
    expect(setAppBadge).toHaveBeenCalledWith(3)
    expect(clearAppBadge).toHaveBeenCalledTimes(1)
    expect(() => showBadge(2, {} as Navigator)).not.toThrow()
  })
})
