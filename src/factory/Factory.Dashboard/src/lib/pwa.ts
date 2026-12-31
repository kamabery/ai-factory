// The installable app (spec 25; contract, "Dashboard API", "The installable app"): the service worker, the badge, and
// what notifies. Pure where it can be; the browser objects are passed in.
import { needsPerson, tabOf, type Issue } from '@/lib/issues'
import type { Canary, Job, SessionSummary } from '@/lib/types'

/** What the last read of the board showed: each job's stage, and the canary's status and run (its startedAt). */
export type Seen = { stages: Record<string, string>; canary?: string; canaryRun?: string }

/** Registers /sw.js, which caches nothing; a browser without service workers is left alone. */
export function registerServiceWorker(nav: Navigator = navigator) {
  nav.serviceWorker?.register('/sw.js').catch(() => {})
}

/** The session's turn is the human's. Not a scaffold to merge, whose job is counted, nor a merged one, which is an epic. */
export const sessionWaits = (x: SessionSummary) => x.status !== 'running' && !['scaffold', 'review', 'merged'].includes(x.phase?.name ?? '')

/** What waits on the human: jobs Ready for review or Blocked, issues on Your move, and sessions whose turn is theirs. */
export const waitingCount = (jobs: Job[], issues: Issue[], sessions: SessionSummary[]) =>
  jobs.filter((j) => j.stage === 'ready' || j.stage === 'blocked').length + issues.filter((i) => tabOf(i) === 'proposed').length + sessions.filter(sessionWaits).length

/** By id, the words to notify with; null while it asks nothing. */
export type Asks = Record<string, string | null>

function issueAsk(i: Issue): string | null {
  if (i.status === 'asking') return `${i.id} has a question for you`
  if (i.status !== 'proposed') return null
  return i.proposal?.close || needsPerson(i) ? `${i.id} has a proposal for you` : `${i.id} has a proposed fix to approve`
}
export const issueAsks = (issues: Issue[]): Asks => Object.fromEntries(issues.map((i) => [i.id, issueAsk(i)]))

const SUBMITTED: Record<string, string> = { submit_brief: 'brief', submit_product: 'product', submit_prototype: 'prototype' }
/** Its specs have a notice of their own (SessionNotices), and its questions only the badge: one each turn would be noise. */
export const sessionAsks = (sessions: SessionSummary[]): Asks => Object.fromEntries(sessions.map((x) => {
  const what = SUBMITTED[x.pending ?? '']
  return [x.id, what && sessionWaits(x) ? `The ${what} in ${x.id} is ready for you` : null]
}))

/** What is asked now and was not at the last read. The first read (no seen) is the baseline; one missing from a read keeps what it asked. */
export function newAsks(seen: Asks | null, now: Asks): { seen: Asks; messages: string[] } {
  const messages = seen ? Object.entries(now).flatMap(([id, ask]) => (ask && ask !== seen[id] ? [ask] : [])) : []
  return { seen: { ...seen, ...now }, messages }
}

/** Whether a hidden page (minimised or covered) goes on reading, for its alerts. Not a deployed board's: its container and database sleep only while nothing asks. */
export const pollsHidden = (host: string) => host === 'localhost' || host === '127.0.0.1'

/** The app badge: the count, cleared at 0; nothing where the browser has no badges. */
export function showBadge(count: number, nav: Navigator = navigator) {
  if (!('setAppBadge' in nav)) return
  ;(count > 0 ? nav.setAppBadge(count) : nav.clearAppBadge()).catch(() => {})
}

/**
 * The notifications this read of the board brings, once per transition: a job reaching ready or blocked, and the canary
 * going from running to failed. The first read (no seen) is the baseline and brings none. A job missing from a read keeps its stage.
 */
export function alertsFor(seen: Seen | null, jobs: Job[], canary: Pick<Canary, 'status' | 'startedAt'> | null): { seen: Seen; messages: string[] } {
  const next: Seen = { stages: { ...seen?.stages, ...Object.fromEntries(jobs.map((j) => [j.id, j.stage])) }, canary: canary?.status, canaryRun: canary?.startedAt }
  if (!seen) return { seen: next, messages: [] }
  const messages: string[] = []
  for (const j of jobs) {
    if (seen.stages[j.id] === j.stage) continue
    if (j.stage === 'ready') messages.push(`${j.id} is ready for review`)
    if (j.stage === 'blocked') messages.push(`${j.id} is blocked`)
  }
  // A failure of the run seen running, or of a newer run than the last one read (a fast failure is never seen running).
  // The canary file may be read after the board's baseline: a failure with no earlier read is stale, no news.
  const newRun = seen.canary !== undefined && canary?.startedAt !== seen.canaryRun
  if (canary?.status === 'failed' && (seen.canary === 'running' || newRun)) messages.push('The canary failed')
  return { seen: next, messages }
}
