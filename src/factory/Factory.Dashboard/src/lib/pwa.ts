// The installable app (spec 25; contract, "Dashboard API", "The installable app"): the service worker, the badge, and
// which board transitions notify. Pure where it can be; the browser objects are passed in.
import type { Canary, Job } from '@/lib/types'

/** What the last read of the board showed: each job's stage, and the canary's status. */
export type Seen = { stages: Record<string, string>; canary?: string }

/** Registers /sw.js, which caches nothing; a browser without service workers is left alone. */
export function registerServiceWorker(nav: Navigator = navigator) {
  nav.serviceWorker?.register('/sw.js').catch(() => {})
}

/** The jobs waiting on the human: Ready for review, and Blocked. */
export const waitingCount = (jobs: Job[]) => jobs.filter((j) => j.stage === 'ready' || j.stage === 'blocked').length

/** The app badge: the count, cleared at 0; nothing where the browser has no badges. */
export function showBadge(count: number, nav: Navigator = navigator) {
  if (!('setAppBadge' in nav)) return
  ;(count > 0 ? nav.setAppBadge(count) : nav.clearAppBadge()).catch(() => {})
}

/**
 * The notifications this read of the board brings, once per transition: a job reaching ready or blocked, and the canary
 * going from running to failed. The first read (no seen) is the baseline and brings none.
 */
export function alertsFor(seen: Seen | null, jobs: Job[], canary: Pick<Canary, 'status'> | null): { seen: Seen; messages: string[] } {
  const next: Seen = { stages: Object.fromEntries(jobs.map((j) => [j.id, j.stage])), canary: canary?.status }
  if (!seen) return { seen: next, messages: [] }
  const messages: string[] = []
  for (const j of jobs) {
    if (seen.stages[j.id] === j.stage) continue
    if (j.stage === 'ready') messages.push(`${j.id} is ready for review`)
    if (j.stage === 'blocked') messages.push(`${j.id} is blocked`)
  }
  // From running only: the canary file may be read after the board's baseline, and a stale failure is no news.
  if (canary?.status === 'failed' && seen.canary === 'running') messages.push('The canary failed')
  return { seen: next, messages }
}
