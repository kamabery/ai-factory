// Spec 25: the header's Notify control, and notifications and the badge driven by the polled board.
import { focusManager } from '@tanstack/react-query'
import { fireEvent, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { fakeServer, find, job, renderApp } from '@/test/server'
import type { Board } from '@/lib/types'

afterEach(() => {
  focusManager.setFocused(undefined)
  vi.useRealTimers()
  vi.unstubAllGlobals()
})

function fakeNotification(permission: NotificationPermission) {
  const shown: string[] = []
  const options: { tag?: string; renotify?: boolean }[] = []
  function N(title: string, o: { tag?: string; renotify?: boolean }) { shown.push(title); options.push(o) }
  const fake = Object.assign(N, {
    permission,
    requestPermission: vi.fn(async (): Promise<NotificationPermission> => { fake.permission = 'granted'; return 'granted' }),
  })
  vi.stubGlobal('Notification', fake)
  return { N: fake, shown, options }
}

describe('the Notify control', () => {
  it('is shown while permission has not been asked, and asks only when clicked', async () => {
    const { N } = fakeNotification('default')
    fakeServer({})
    const r = renderApp()
    const button = await find('#notify')
    expect(N.requestPermission).not.toHaveBeenCalled()
    fireEvent.click(button)
    await waitFor(() => expect(N.requestPermission).toHaveBeenCalledTimes(1))
    await waitFor(() => expect(r.$('#notify')).toBeNull())
  })

  it.each(['granted', 'denied'] as const)('is not shown once permission is %s', async (p) => {
    fakeNotification(p)
    fakeServer({})
    const r = renderApp()
    await find('#mode')
    expect(r.$('#notify')).toBeNull()
  })

  it('is not shown where the browser has no notifications', async () => {
    fakeServer({})
    const r = renderApp()
    await find('#mode')
    expect(r.$('#notify')).toBeNull()
  })
})

describe('notifications and the badge from the board', () => {
  it('notifies a job reaching ready once, and badges the waiting count', async () => {
    const { shown } = fakeNotification('granted')
    const setAppBadge = vi.fn(async () => {})
    vi.stubGlobal('navigator', Object.assign(Object.create(navigator), { setAppBadge, clearAppBadge: vi.fn(async () => {}) }))
    let board: Board = { jobs: [job('J-7', 'gate'), job('J-8', 'blocked')], ideas: [] }
    fakeServer({ 'GET /state/board.json': () => board })
    renderApp()
    await waitFor(() => expect(setAppBadge).toHaveBeenCalledWith(1))
    board = { jobs: [job('J-7', 'ready'), job('J-8', 'blocked')], ideas: [] }
    await waitFor(() => expect(shown).toEqual(['J-7 is ready for review']), { timeout: 4000 })
    await waitFor(() => expect(setAppBadge).toHaveBeenCalledWith(2), { timeout: 4000 })
    await new Promise((res) => setTimeout(res, 1700))
    expect(shown).toEqual(['J-7 is ready for review'])
  }, 10_000)

  const issue = (id: string, status: string) => ({ id, kind: 'template', app: null, title: id, what: '', by: 'human', jobs: [], status, said: [], proposal: status === 'proposed' ? { fix: 'f', changes: [], size: 'Small', person: null } : null })
  const brief = (pending: string | null) => ({ id: 'S-1', text: 'an idea', status: pending ? 'idle' : 'running', pending, phase: { name: 'brief' } })

  it('a proposed fix and a brief notify and are in the badge; what waited at the first read is only in the badge', async () => {
    const { shown } = fakeNotification('granted')
    const setAppBadge = vi.fn(async () => {})
    vi.stubGlobal('navigator', Object.assign(Object.create(navigator), { setAppBadge, clearAppBadge: vi.fn(async () => {}) }))
    let issues = [issue('ISS-1', 'proposed'), issue('ISS-2', 'writing')]
    let sessions = [brief(null)]
    fakeServer({ 'GET /api/issues': () => ({ issues }), 'GET /api/sessions': () => sessions })
    const r = renderApp()
    await waitFor(() => expect(setAppBadge).toHaveBeenLastCalledWith(1))
    expect(shown).toEqual([])
    issues = [issue('ISS-1', 'proposed'), issue('ISS-2', 'proposed')]
    await r.client.invalidateQueries({ queryKey: ['issues'] })
    await waitFor(() => expect(shown).toEqual(['ISS-2 has a proposed fix to approve']))
    sessions = [brief('submit_brief')]
    await waitFor(() => expect(shown).toEqual(['ISS-2 has a proposed fix to approve', 'The brief in S-1 is ready for you']), { timeout: 4000 })
    await waitFor(() => expect(setAppBadge).toHaveBeenLastCalledWith(3))
  }, 10_000)

  it('a brief that waited before the page loaded is not notified', async () => {
    const { shown } = fakeNotification('granted')
    fakeServer({ 'GET /api/sessions': [brief('submit_brief')] })
    renderApp()
    await find('[data-session="S-1"]')
    await new Promise((res) => setTimeout(res, 1700))
    expect(shown).toEqual([])
  }, 10_000)

  it('a proposal written again pops up again, though its first notification is still in the notification centre', async () => {
    const { shown, options } = fakeNotification('granted')
    let issues = [issue('ISS-1', 'writing')]
    fakeServer({ 'GET /api/issues': () => ({ issues }) })
    const r = renderApp()
    await waitFor(() => expect(r.client.getQueryData(['issues'])).toBeDefined())
    for (const status of ['proposed', 'writing', 'proposed']) {
      issues = [issue('ISS-1', status)]
      await r.client.invalidateQueries({ queryKey: ['issues'] })
      await new Promise((res) => setTimeout(res, 20))
    }
    await waitFor(() => expect(shown).toHaveLength(2))
    expect(options.every((o) => o.tag && o.renotify)).toBe(true)
  })

  it('a first sessions read that fails is no baseline: a brief that waited already is not notified', async () => {
    const { shown } = fakeNotification('granted')
    let reads = 0
    fakeServer({ 'GET /api/sessions': () => (++reads === 1 ? 'not json' : [brief('submit_brief')]) })
    renderApp()
    await waitFor(() => expect(document.querySelector('[data-session="S-1"]')).not.toBeNull(), { timeout: 4000 })
    await new Promise((res) => setTimeout(res, 100))
    expect(shown).toEqual([])
  }, 10_000)

  it('a browser that refuses to show one (Chrome on Android) keeps the page', async () => {
    vi.stubGlobal('Notification', Object.assign(function () { throw new TypeError('Illegal constructor') }, { permission: 'granted' }))
    let issues = [issue('ISS-1', 'writing')]
    fakeServer({ 'GET /api/issues': () => ({ issues }) })
    const r = renderApp()
    await waitFor(() => expect(r.client.getQueryData(['issues'])).toBeDefined())
    issues = [issue('ISS-1', 'proposed')]
    await r.client.invalidateQueries({ queryKey: ['issues'] })
    await new Promise((res) => setTimeout(res, 50))
    expect(r.$('#views')).not.toBeNull()
  })

  it('still notifies while the window is minimised or covered', async () => {
    const { shown } = fakeNotification('granted')
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let board: Board = { jobs: [job('J-7', 'gate')], ideas: [] }
    let issues = [issue('ISS-1', 'writing')]
    let sessions = [brief(null)]
    fakeServer({ 'GET /state/board.json': () => board, 'GET /api/issues': () => ({ issues }), 'GET /api/sessions': () => sessions })
    const r = renderApp()
    await find('[data-card="J-7"]')
    await find('[data-session="S-1"]')
    await waitFor(() => expect(r.client.getQueryData(['issues'])).toBeDefined())
    focusManager.setFocused(false)
    board = { jobs: [job('J-7', 'ready')], ideas: [] }
    issues = [issue('ISS-1', 'proposed')]
    sessions = [brief('submit_brief')]
    await vi.advanceTimersByTimeAsync(31_000)
    await waitFor(() => expect([...shown].sort()).toEqual(['ISS-1 has a proposed fix to approve', 'J-7 is ready for review', 'The brief in S-1 is ready for you']))
  }, 10_000)

  it('shows nothing without permission', async () => {
    const { shown } = fakeNotification('default')
    let board: Board = { jobs: [job('J-7', 'gate')], ideas: [] }
    fakeServer({ 'GET /state/board.json': () => board })
    renderApp()
    await find('[data-card="J-7"]')
    board = { jobs: [job('J-7', 'ready')], ideas: [] }
    await new Promise((res) => setTimeout(res, 1700))
    expect(shown).toEqual([])
  }, 10_000)
})
