// Spec 25: the installable app. The page links the manifest, registers a service worker that caches nothing, and
// turns board transitions into one notification each.
import { describe, expect, it, vi } from 'vitest'
import indexHtml from '../../index.html?raw'
import manifestText from '../../public/manifest.webmanifest?raw'
import swText from '../../public/sw.js?raw'
import { alertsFor, registerServiceWorker, showBadge, waitingCount } from '@/lib/pwa'
import { job } from '@/test/server'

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

  it('other moves notify nothing', () => {
    const r = alertsFor(alertsFor(null, [job('J-1', 'backlog')], null).seen, [job('J-1', 'approved')], canary('pass'))
    expect(r.messages).toEqual([])
  })
})

describe('the badge', () => {
  it('counts the jobs waiting on the human: ready and blocked', () => {
    expect(waitingCount([job('J-1', 'ready'), job('J-2', 'blocked'), job('J-3', 'build'), job('J-4', 'done')])).toBe(2)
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
