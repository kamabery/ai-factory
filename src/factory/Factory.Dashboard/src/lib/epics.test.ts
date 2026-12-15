import { describe, expect, it } from 'vitest'
import { job } from '@/test/server'
import { epicName, epics, featureLabel, featureState, ideasColumn, ideaSpecs, waitingOnYou } from './epics'
import type { Board, Idea, Product, SessionSummary } from './types'

// Spec 32 (contract, "Epics are off the board", "The Epics page"): flagboard's shape, from its closed sessions.
const repo: Idea = { id: 'I-040', text: 'flagboard', status: 'drafting', target: 'kamabery/flagboard', kind: 'repo', jobs: ['J-049'],
  features: [{ heading: 'Apps list', idea: 'I-041' }, { heading: 'Flag grid', idea: 'I-042' }] }
const apps: Idea = { id: 'I-041', text: 'Apps list', status: 'done', target: 'kamabery/flagboard', from: 'I-040', feature: 'Apps list', jobs: ['J-050', 'J-051'] }
const grid: Idea = { id: 'I-042', text: 'Flag grid', status: 'drafting', target: 'kamabery/flagboard', from: 'I-040', feature: 'Flag grid', jobs: ['J-052'] }
const polish: Idea = { id: 'I-044', text: 'Flagboard UI polish', status: 'drafting', target: 'kamabery/flagboard', jobs: ['J-054', 'J-055'] }
const board = (over: Partial<Board> = {}): Board => ({
  ideas: [repo, apps, grid, polish],
  jobs: [job('J-049', 'done', { idea: 'I-040', kind: 'bootstrap' }), job('J-050', 'done', { idea: 'I-041' }), job('J-051', 'done', { idea: 'I-041' }),
    job('J-052', 'build', { idea: 'I-042' }), job('J-054', 'done', { idea: 'I-044' }), job('J-055', 'ready', { idea: 'I-044' })],
  ...over,
})
const product = (next: number | null): Product => ({
  features: [
    { k: 1, heading: 'Apps list', text: 'x', idea: 'I-041' },
    { k: 2, heading: 'Flag grid', text: 'y', idea: 'I-042' },
    { k: 3, heading: 'Toggle a flag', text: 'z', idea: null },
    { k: 4, heading: 'History', text: 'w', idea: null },
  ],
  next, home: null,
})
const session = (over: Partial<SessionSummary>): SessionSummary => ({ id: 'S-1', text: 't', status: 'idle', target: 'kamabery/flagboard', ...over }) as SessionSummary

describe('the Ideas column', () => {
  it('drops a drafting list epic and a merged repo session, and keeps features, spec epics and work in flight', () => {
    const repoSession = session({ id: 'S-023', kind: 'repo', idea: 'I-040', phase: { name: 'merged' } })
    const scaffolding = session({ id: 'S-030', kind: 'repo', idea: 'I-050', phase: { name: 'scaffold', job: 'J-060', stage: 'build', pr: null } })
    const feature = session({ id: 'S-026', from: 'I-040', feature: 'Toggle a flag' })
    const epicIdea: Idea = { id: 'I-046', text: 'Goodbye modes', status: 'drafting', target: 'o/hello', kind: 'epic', jobs: [] }
    const waiting: Idea = { id: 'I-050', text: 'pantry', status: 'waiting', target: 'o/pantry', kind: 'repo', jobs: ['J-060'] }

    const col = ideasColumn(board({ ideas: [repo, apps, grid, polish, epicIdea, waiting] }), [repoSession, scaffolding, feature])

    expect(col.sessions.map((x) => x.id)).toEqual(['S-030', 'S-026'])
    expect(col.ideas.map((i) => i.id)).toEqual(['I-042', 'I-044'])
  })

  it('names a feature by its epic: the repo for a repo idea, the text for an epic idea', () => {
    const epicIdea: Idea = { id: 'I-046', text: 'Goodbye modes', status: 'drafting', target: 'o/hello', kind: 'epic', jobs: [] }
    const b = board({ ideas: [repo, epicIdea] })

    expect(featureLabel(b, 'I-040', 'Toggle a flag', 'Toggle a flag')).toBe('flagboard · Toggle a flag')
    expect(featureLabel(b, 'I-046', 'Bye flag', 'Bye flag')).toBe('Goodbye modes · Bye flag')
    expect(featureLabel(b, 'I-099', 'Gone', 'Gone')).toBe('Gone')
    expect(featureLabel(b, undefined, undefined, 'Plain')).toBe('Plain')
    expect(epicName(repo)).toBe('flagboard')
  })
})

describe('the Epics page', () => {
  it('lists open epics, and closed ones only when asked; a multi-spec feature is not an epic of its own', () => {
    const doneRepo: Idea = { ...repo, id: 'I-030', status: 'done', features: [] }
    const doneSpecs: Idea = { ...polish, id: 'I-031', status: 'done', jobs: ['J-050', 'J-051'] }
    const b = board({ ideas: [repo, apps, grid, polish, doneRepo, doneSpecs] })

    expect(epics(b, false).map((i) => i.id)).toEqual(['I-040', 'I-044'])
    expect(epics(b, true).map((i) => i.id)).toEqual(['I-030', 'I-031'])
  })

  // An idea goes done when its specs are decided, not when they are built.
  it('keeps an epic open while a done idea still has a job in flight', () => {
    const lastStarted = board({ ideas: [{ ...repo, status: 'done' }, { ...grid, status: 'done' }, { ...polish, status: 'done' }] })

    expect(epics(lastStarted, false).map((i) => i.id)).toEqual(['I-040', 'I-044'])
    expect(epics(lastStarted, true)).toEqual([])
  })

  it('counts a purged spec as cleared, and never the bootstrap', () => {
    const b = board({ jobs: [job('J-055', 'ready', { idea: 'I-044' })] })

    expect(ideaSpecs(b, polish).map((x) => `${x.id}:${x.stage}`)).toEqual(['J-054:cleared', 'J-055:ready'])
    expect(epics(b, false).map((i) => i.id)).toContain('I-044')
    expect(ideaSpecs(board(), repo)).toEqual([])
  })

  it('works out each feature state from the board and the sessions', () => {
    const p = product(3)
    const state = (k: number, bb: Board = board(), sessions: SessionSummary[] = []) => featureState(p.features[k - 1], p.next, 'I-040', bb, sessions)
    const gridIs = (status: string, stage: string) => board({ ideas: [repo, { ...grid, status }], jobs: [job('J-052', stage, { idea: 'I-042' })] })

    expect(state(1)).toEqual({ state: 'done' })
    expect(state(1, board({ ideas: [repo, grid] }))).toEqual({ state: 'done' })
    expect(state(2)).toEqual({ state: 'in flight', ref: 'J-052', stage: 'build' })
    expect(state(2, gridIs('done', 'build'))).toEqual({ state: 'in flight', ref: 'J-052', stage: 'build' })
    expect(state(2, gridIs('done', 'done'))).toEqual({ state: 'done' })
    expect(state(2, gridIs('done', 'discarded'))).toEqual({ state: 'discarded' })
    expect(state(2, gridIs('drafting', 'backlog'))).toEqual({ state: 'idea', ref: 'I-042' })
    expect(state(2, gridIs('abandoned', 'discarded'))).toEqual({ state: 'abandoned' })
    expect(state(3)).toEqual({ state: 'next' })
    expect(state(4)).toEqual({ state: 'not started' })
    expect(state(4, board(), [session({ id: 'S-028', from: 'I-040', feature: 'history' })])).toEqual({ state: 'in session', ref: 'S-028' })
  })

  it('is waiting on you when a next feature is ready and nothing of the epic is in flight', () => {
    const idle = board({ ideas: [repo, apps, { ...grid, status: 'done' }], jobs: [job('J-052', 'done', { idea: 'I-042' })] })

    expect(waitingOnYou(repo, product(3), idle, [])).toBe(true)
    expect(waitingOnYou(repo, product(null), idle, [])).toBe(false)
    expect(waitingOnYou(repo, product(3), idle, [session({ from: 'I-040', feature: 'Toggle a flag' })])).toBe(false)
    expect(waitingOnYou(repo, product(3), board(), [])).toBe(false)
    expect(waitingOnYou(repo, product(3), board({ ideas: [repo, { ...grid, status: 'done' }] }), [])).toBe(false)
    expect(waitingOnYou({ ...repo, status: 'done' }, product(3), idle, [])).toBe(false)
  })
})
