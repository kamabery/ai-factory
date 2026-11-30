// Spec 25: the header's Notify control, and notifications and the badge driven by the polled board.
import { fireEvent, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { fakeServer, find, job, renderApp } from '@/test/server'
import type { Board } from '@/lib/types'

afterEach(() => vi.unstubAllGlobals())

function fakeNotification(permission: NotificationPermission) {
  const shown: string[] = []
  function N(title: string) { shown.push(title) }
  const fake = Object.assign(N, {
    permission,
    requestPermission: vi.fn(async (): Promise<NotificationPermission> => { fake.permission = 'granted'; return 'granted' }),
  })
  vi.stubGlobal('Notification', fake)
  return { N: fake, shown }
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
