import { fireEvent, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { fakeServer, find, job, renderApp, writes } from '@/test/server'

afterEach(() => vi.unstubAllGlobals())

const deploying = (id: string) => job(id, 'deploy', { deploy: { status: 'canary', attempts: 0 } })

describe('a card whose deploy runs the canary (spec 41)', () => {
  it('stays in Building with a Canary chip, its progress and why it runs, and shows no preview', async () => {
    fakeServer({
      'GET /state/canary.json': { status: 'running', startedAt: new Date().toISOString(), phase: 'deploy', deploy: { done: 0, total: 3 }, job: 'J-1', why: "a new app's first deploy" },
      'GET /api/canary': { due: false, reasons: [], typicalMinutes: 12 },
    }, { jobs: [deploying('J-1'), deploying('J-2'), job('J-3', 'deploy', { deploy: { status: 'applying', attempts: 1 } })], ideas: [] })
    const r = renderApp()
    const card = await find('[data-column="building"] [data-card="J-1"]')
    expect(r.$$('[data-column]').map((c) => c.dataset.column)).toEqual(['ideas', 'building', 'ready', 'done'])
    await waitFor(() => expect(card.querySelector('[data-canary-bar]')).toHaveTextContent('Canarydeploying 1/3 · 0 of ~12 min'))
    expect(card.querySelector('[data-canary-why]')).toHaveTextContent("a new app's first deploy")
    expect(card.querySelector('[data-preview]')).toBeNull()
    // Another job that needs one takes the running canary's result.
    expect(r.$('[data-card="J-2"] [data-canary-why]')).toHaveTextContent("waiting for J-1's canary")
    expect(r.$('[data-card="J-3"] [data-canary-bar]')).toBeNull()
    expect(r.$('#canary')).toHaveTextContent('0 of ~12 min · for J-1')
  })

  it('says it is starting until canary.json follows', async () => {
    fakeServer({ 'GET /state/canary.json': { status: 'pass', job: 'J-9', why: 'old' } }, { jobs: [deploying('J-1')], ideas: [] })
    renderApp()
    expect(await find('[data-card="J-1"] [data-canary-bar]')).toHaveTextContent(/^Canarystarting$/)
  })

  it('a job the canary blocked has its error, its Log and Retry deploy', async () => {
    const calls = fakeServer({}, { jobs: [job('J-1', 'blocked', {
      flag: { reason: 'canary-failed', detail: 'az missing', log: 'canary-4.log' }, history: [{ ts: '2026-11-01T12:01:00Z', from: 'deploy', to: 'blocked', by: 'orchestrator' }],
    })], ideas: [] })
    const r = renderApp()
    expect(await find('[data-card="J-1"] [data-flag-detail]')).toHaveTextContent('az missing')
    expect(r.$('[data-card="J-1"] a[data-canary-log]')).toHaveAttribute('href', '/state/canary-4.log')
    fireEvent.click(r.$('[data-card="J-1"] [data-redeploy]')!)
    await waitFor(() => expect(writes(calls)).toContainEqual({ method: 'POST', url: '/api/jobs/J-1/redeploy', body: {} }))
    fireEvent.click(r.$('[data-card="J-1"] .title')!)
    expect(await find('[data-flagbox]')).toHaveTextContent('not this job')
  })

  it('a card an older factory left in canary is an approved one', async () => {
    fakeServer({}, { jobs: [job('J-1', 'canary')], ideas: [] })
    const r = renderApp()
    await find('[data-column="building"] [data-card="J-1"] [data-approved]')
    expect(r.$('[data-card="J-1"] [data-wait]')).toHaveTextContent('next')
  })

  it('the due chip says which deploy runs it', async () => {
    fakeServer({ 'GET /api/canary': { due: true, reasons: ['no pass on record'], typicalMinutes: 15 } })
    renderApp()
    expect(await find('#canary-due')).toHaveTextContent("canary due: no pass on record · the next new app's first deploy runs it (~15 min)")
  })
})
