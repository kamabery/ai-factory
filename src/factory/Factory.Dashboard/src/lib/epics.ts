// Epics (spec 32; contract, "Ideas", "Epics"; "Epics are off the board"; "The Epics page"). All of it is read from the
// board, the open sessions and each list epic's `product`: an epic has no state of its own.
import { leaf } from './board'
import type { Board, Idea, Job, Product, SessionSummary } from './types'

type Feature = Product['features'][number]

export type FeatureState =
  | { state: 'not started' | 'next' | 'done' }
  | { state: 'in session' | 'idea' | 'abandoned' | 'failed'; ref: string }
  | { state: 'building'; ref: string; stage: string }

const OPEN = ['waiting', 'drafting', 'failed']
const FINISHED = ['done', 'discarded']
const same = (a?: string | null, b?: string | null) => (a ?? '').trim().toLowerCase() === (b ?? '').trim().toLowerCase()

/** A list epic: an idea with a feature list, a New repo idea or an epic idea. */
export const isListEpic = (i: Idea) => i.kind === 'repo' || i.kind === 'epic'

/** A list epic's name: its repo's for a repo idea, its text for an epic idea. */
export const epicName = (i: Idea) => (i.kind === 'repo' ? leaf(i.target) : i.text)

/** An idea's specs on the board (a bootstrap is not one). */
export const specJobs = (board: Board, i: Idea): Job[] =>
  (i.jobs ?? []).map((id) => board.jobs.find((j) => j.id === id)).filter((j): j is Job => !!j && j.kind !== 'bootstrap')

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

/** Open list epics (drafting), or with `closed` the done and abandoned ones still on the board. */
export const listEpics = (board: Board, closed: boolean) =>
  board.ideas.filter((i) => isListEpic(i) && (closed ? ['done', 'abandoned'].includes(i.status) : i.status === 'drafting'))

/** Spec epics: ideas with 2+ specs that are not a list epic's feature; open, or with `closed` the finished ones. */
export const specEpics = (board: Board, closed: boolean) =>
  board.ideas.filter((i) => !isListEpic(i) && !i.from && specJobs(board, i).length >= 2
    && (closed ? i.status === 'done' || i.status === 'abandoned' : OPEN.includes(i.status)))

/** Where one feature of list epic `epic` stands. */
export function featureState(f: Feature, next: number | null, epic: string, board: Board, sessions: SessionSummary[]): FeatureState {
  if (!f.idea) {
    const s = sessions.find((x) => x.from === epic && same(x.feature, f.heading))
    if (s) return { state: 'in session', ref: s.id }
    return { state: f.k === next ? 'next' : 'not started' }
  }
  const idea = board.ideas.find((i) => i.id === f.idea)
  if (!idea || idea.status === 'done') return { state: 'done' }
  if (idea.status === 'abandoned' || idea.status === 'failed') return { state: idea.status, ref: idea.id }
  const building = specJobs(board, idea).find((j) => j.stage !== 'backlog' && !FINISHED.includes(j.stage))
  return building ? { state: 'building', ref: building.id, stage: building.stage } : { state: 'idea', ref: idea.id }
}

/** A drafting list epic with a next feature and nothing of it in flight is waiting on the human. */
export function waitingOnYou(epic: Idea, product: Product | null | undefined, board: Board, sessions: SessionSummary[]): boolean {
  if (epic.status !== 'drafting' || !product || product.next == null) return false
  if (sessions.some((x) => x.from === epic.id)) return false
  const features = board.ideas.filter((i) => i.from === epic.id)
  if (features.some((i) => i.status === 'waiting' || i.status === 'drafting')) return false
  return !features.some((i) => specJobs(board, i).some((j) => !FINISHED.includes(j.stage)))
}

