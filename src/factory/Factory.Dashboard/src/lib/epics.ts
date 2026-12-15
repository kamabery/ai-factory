// Epics (spec 32; contract, "Ideas", "Epics"; "Epics are off the board"; "The Epics page"). All of it is read from the
// board, the open sessions and each list epic's `product`: an epic has no state of its own.
import { leaf } from './board'
import { stageText } from './session'
import type { Board, Idea, Job, Product, SessionSummary } from './types'

type Feature = Product['features'][number]

/** A spec of an idea: its job, or `cleared` once `purge` removed the job. */
export type Spec = { id: string; stage: string; job?: Job }

export type FeatureState =
  | { state: 'not started' | 'next' | 'done' | 'discarded' | 'abandoned' | 'failed' }
  | { state: 'in session' | 'idea'; ref: string }
  | { state: 'in flight'; ref: string; stage: string }

const DONE = ['done', 'cleared']
const unfinished = (s: Spec) => !DONE.includes(s.stage) && s.stage !== 'discarded'
const same = (a?: string | null, b?: string | null) => (a ?? '').trim().toLowerCase() === (b ?? '').trim().toLowerCase()

/** A list epic: an idea with a feature list, a New repo idea or an epic idea. */
export const isListEpic = (i: Idea) => i.kind === 'repo' || i.kind === 'epic'

/** A list epic's name is its repo's for a repo idea; any other epic's is its idea's text. */
export const epicName = (i: Idea) => (i.kind === 'repo' ? leaf(i.target) : i.text)

/** An idea's specs; a bootstrap, the first job of an idea with a scaffold, is not one. */
export const ideaSpecs = (board: Board, i: Idea): Spec[] =>
  (i.jobs ?? []).flatMap((id, n) => {
    const job = board.jobs.find((j) => j.id === id)
    if (job ? job.kind === 'bootstrap' : n === 0 && !!i.scaffold) return []
    return [{ id, stage: job?.stage ?? 'cleared', job }]
  })

/** An idea goes done when its specs are decided, not built: it is in flight until its jobs are finished too. */
const inFlight = (board: Board, i: Idea) => i.status === 'waiting' || i.status === 'drafting' || ideaSpecs(board, i).some(unfinished)

const featuresOf = (board: Board, epic: string) => board.ideas.filter((i) => i.from === epic)

/** A feature's title in Ideas: `<epic> · <feature>` when it was started from a list epic still on the board. */
export function featureLabel(board: Board, from: string | null | undefined, feature: string | null | undefined, text: string): string {
  const epic = from ? board.ideas.find((i) => i.id === from && isListEpic(i)) : undefined
  return epic ? `${epicName(epic)} · ${feature ?? text}` : text
}

/** The Ideas column: no drafting list epic, and no repo session once its bootstrap merged. */
export function ideasColumn(board: Board, sessions: SessionSummary[]) {
  const inSession = new Set(sessions.map((x) => x.idea).filter(Boolean))
  return {
    sessions: sessions.filter((x) => !(x.kind === 'repo' && x.phase?.name === 'merged')),
    ideas: board.ideas.filter((i) => i.status !== 'done' && i.status !== 'abandoned' && !inSession.has(i.id)
      && !(isListEpic(i) && i.status === 'drafting')),
  }
}

/** The open epics, or with `closed` the closed ones still on the board. A repo short of its merge is neither: it is in Ideas. */
export const epics = (board: Board, closed: boolean): Idea[] =>
  board.ideas.filter((i) => {
    if (isListEpic(i)) {
      if (i.status === 'waiting' || i.status === 'failed') return false
      return closed !== (i.status === 'drafting' || featuresOf(board, i.id).some((f) => inFlight(board, f)))
    }
    if (i.from || ideaSpecs(board, i).length < 2) return false
    return closed !== (i.status === 'failed' || inFlight(board, i))
  })

/** Where one feature of list epic `epic` stands. */
export function featureState(f: Feature, next: number | null, epic: string, board: Board, sessions: SessionSummary[]): FeatureState {
  if (!f.idea) {
    const s = sessions.find((x) => x.from === epic && same(x.feature, f.heading))
    return s ? { state: 'in session', ref: s.id } : { state: f.k === next ? 'next' : 'not started' }
  }
  const idea = board.ideas.find((i) => i.id === f.idea)
  if (!idea) return { state: 'done' }
  const specs = ideaSpecs(board, idea)
  const job = specs.find((s) => unfinished(s) && s.stage !== 'backlog')
  if (job) return { state: 'in flight', ref: job.id, stage: job.stage }
  if (idea.status === 'abandoned' || idea.status === 'failed') return { state: idea.status }
  if (inFlight(board, idea)) return { state: 'idea', ref: idea.id }
  return { state: specs.length > 0 && specs.every((s) => s.stage === 'discarded') ? 'discarded' : 'done' }
}

/** A feature's state in words. */
export const stateText = (s: FeatureState): string =>
  s.state === 'in flight' ? `${s.ref} ${stageText(s.stage)}`
    : s.state === 'in session' ? `in session ${s.ref}`
      : s.state === 'idea' ? `${s.ref} has specs to approve` : s.state

export type Progress = { done: number; total: number; now: string }

/** The list's line for an epic: how many of its features (or specs) are done, and what is in flight or next. */
export function progress(i: Idea, product: Product | null, board: Board, sessions: SessionSummary[]): Progress | null {
  if (!isListEpic(i)) {
    const specs = ideaSpecs(board, i)
    const now = specs.find(unfinished)
    return { done: specs.filter((s) => DONE.includes(s.stage)).length, total: specs.length, now: now ? `${now.id} ${stageText(now.stage)}` : '' }
  }
  if (!product) return null
  const states = product.features.map((f) => ({ f, s: featureState(f, product.next, i.id, board, sessions) }))
  const now = states.find(({ s }) => ['in flight', 'idea', 'in session'].includes(s.state))
  const next = i.status === 'drafting' ? states.find(({ s }) => s.state === 'next') : undefined
  return {
    done: states.filter(({ s }) => s.state === 'done').length,
    total: states.length,
    now: now ? `${now.f.heading}: ${stateText(now.s)}` : next ? `Next: ${next.f.heading}` : '',
  }
}

/** A drafting list epic with a next feature and nothing of it in flight is waiting on the human. */
export const waitingOnYou = (epic: Idea, product: Product | null, board: Board, sessions: SessionSummary[]): boolean =>
  epic.status === 'drafting' && product?.next != null
  && !sessions.some((x) => x.from === epic.id)
  && !featuresOf(board, epic.id).some((i) => inFlight(board, i))
