// The board's rules, as the old page applied them (contract, "Board columns and stages", "Blocked", "Deploy").
import type { FactoryEvent, Job } from './types'

/** `info` is what its info button says: what happens in the column, and whose move it is (spec 39). */
export type Column = { key: string; label: string; info: string; stages?: string[] }

export const COLUMNS: Column[] = [
  { key: 'ideas', label: 'Ideas',
    info: 'Ideas being talked through with Claude and turned into specs. Your move: answer its questions, then approve each spec.' },
  { key: 'prototype', label: 'Prototype',
    info: 'Claude is making a clickable mock-up of the screens, before any real code. Your move: open it, then approve it or ask for changes.' },
  { key: 'building', label: 'Building', stages: ['approved', 'canary', 'build', 'review', 'deploy', 'sre', 'approve', 'gate', 'blocked'],
    info: 'A card marked Approved is waiting its turn and says what for. Then agents write the code, review it, deploy a preview when the job has one, and run the final checks. Your move only if a card is blocked.' },
  { key: 'ready', label: 'Ready for review', stages: ['ready'],
    info: 'Built and checked. Your move: try it, then merge it, or drag it back to Building with a note.' },
  { key: 'done', label: 'Done', stages: ['done'],
    info: 'Merged. Clear removes the finished cards that have been evaluated.' },
]

/** The columns on the board now, in order: Prototype only while a session is in that phase (spec 39). */
export const shownColumns = (phases: (string | undefined)[]): string[] =>
  COLUMNS.map((c) => c.key).filter((k) => k !== 'prototype' || phases.includes('prototype'))
/** Where a card may be dropped, by its stage: the columns that light up while it is dragged. */
export const DROP_TARGETS: Record<string, string[]> = { ready: ['building', 'done'] }
export const ROLES = ['security', 'code', 'ux', 'ui']
export const NODES: (string | string[])[] = ['spec-writer', 'builder', ['security-reviewer', 'code-reviewer', 'ux-reviewer', 'ui-reviewer'], 'deep-reviewer', 'devops', 'sre', 'approver', 'gate']
/** Stages that are building. Blocked waits in Building but is not building. */
export const BUILDING = ['build', 'review', 'deploy', 'sre', 'approve', 'gate']

/** A job blocked from deploy or sre (spec 27) can retry the deploy; one blocked from build or review never had a passing round. */
export const blockedFromDeploy = (j: Job) => j.stage === 'blocked' && ['deploy', 'sre'].includes((j.history ?? []).at(-1)?.from ?? '')
/** The pass the job is on (contract, "Passes"): its rounds since the human last started it. */
export const passOf = (j: Job) => Math.max(1, j.round - (j.passFrom ?? 1) + 1)

/** What a refused move depended on: the job, and the one it is built on. */
export function stateOf(id: string, jobs: Job[]): string {
  const j = jobs.find((x) => x.id === id)
  return JSON.stringify([j?.stage, j?.round, j?.updatedAt, j?.flag, jobs.find((x) => x.id === j?.base)?.stage])
}

export const usageLimited = (j: Job) => j.flag?.reason === 'usage-limit'

export const leaf = (p: string | undefined) => String(p ?? '').split(/[\\/]/).filter(Boolean).pop() ?? ''

export function duration(ms: number | undefined | null): string {
  if (!ms) return ''
  const s = Math.round(ms / 1000)
  return s < 60 ? `${s}s` : s < 3600 ? `${Math.floor(s / 60)}m ${s % 60}s` : `${Math.floor(s / 3600)}h ${Math.floor((s % 3600) / 60)}m`
}

/** The card's clock: from approval (or creation) to now, or to its last update once it stopped. */
export function elapsed(j: Job, now: number): string {
  const start = Date.parse(j.approvedAt ?? j.createdAt ?? '')
  const end = ['done', 'discarded', 'ready', 'blocked', 'backlog'].includes(j.stage) ? Date.parse(j.updatedAt ?? '') : now
  if (!start || !end) return ''
  const s = Math.max(0, Math.round((end - start) / 1000))
  return s < 60 ? `${s}s` : duration(s * 1000)
}

/** Approved, and `canary`, where an older factory held a job (spec 41): the queue takes both. */
export const queued = (j: Job) => j.stage === 'approved' || j.stage === 'canary'
const queueOrder = (a: Job, b: Job) => String(a.approvedAt ?? '').localeCompare(String(b.approvedAt ?? '')) || a.id.localeCompare(b.id)

/** Building's cards: the approved queue first, in the order it is taken, then the rest as the board has them. */
export const approvedFirst = (jobs: Job[]) =>
  [...jobs.filter(queued).sort(queueOrder), ...jobs.filter((j) => !queued(j))]

/**
 * How many reviews passed when every one did (the SRE's and the deep one too, when they ran), else 0. The deep review runs
 * once: what it asked for in an earlier round was checked by the code reviewer since, so it no longer counts either way.
 */
export function reviewsPassed(j: Job): number {
  const d = j.deepReview
  const deep = d?.verdict && (d.verdict === 'PASS' || d.round === j.round) ? [d.verdict] : []
  const all = [...ROLES.map((r) => j.reviews?.[r]), ...(j.sre ? [j.sre] : []), ...deep]
  return all.every((v) => v === 'PASS') ? all.length : 0
}

/** What an approved job waits on, by the rules `next` applies. */
export function waitReason(j: Job, jobs: Job[], maxJobs = 1): string {
  const building = jobs.filter((x) => BUILDING.includes(x.stage))
  const evaluating = jobs.find((x) => x.eval?.status === 'running')
  if (evaluating && building.length < maxJobs && building.length + 1 >= maxJobs) return `waiting: evaluating ${evaluating.id}`
  if (building.length >= maxJobs) return `waiting: ${building.map((x) => x.id).join(', ')} ${building.length > 1 ? 'are' : 'is'} building`
  const limited = jobs.find(usageLimited)
  if (limited) return `held: usage limit on ${limited.id}`
  const ahead = jobs.filter((x) => queued(x) && queueOrder(x, j) < 0).sort(queueOrder).pop()
  return ahead ? `after ${ahead.id}` : 'next'
}

/** `opens`: it can be opened and signed in to (live, or a failed deploy that got that far). `current`: it is this round's. */
export type Preview = { status: string; label: string; url: string | null; live: boolean; opens: boolean; current: boolean }

/** The preview's state (up, or expired once its auto-destroy time has passed) and where to open it. */
export function preview(j: Job, now: number): Preview {
  const d = j.deploy ?? {}
  const url = d.urls?.frontend ?? (d.urls?.api ? `${d.urls.api}/openapi/v1.json` : null)
  // A failed destroy outranks the timer: what it left behind is still there, and still billing.
  if (d.destroyError && d.status !== 'destroying' && d.status !== 'down') return { status: 'failed', label: 'destroy failed', url, live: false, opens: false, current: true }
  const expired = d.status === 'up' && !!d.destroyAt && Date.parse(d.destroyAt) < now
  const status = expired ? 'expired' : String(d.status)
  return { status, label: status, url, live: status === 'up', opens: status === 'up' || (status === 'failed' && !!url), current: d.round === undefined || d.round === j.round }
}

/** Agents between their start and stop, by node, with the ids they run for; a job in gate lights the gate. */
export function activeAgents(events: FactoryEvent[], jobs: Job[]): Record<string, string[]> {
  const running = new Map<string, { id: string; agent: string }>()
  for (const ev of events) {
    if (ev.kind !== 'agent-start' && ev.kind !== 'agent-stop') continue
    const id = ev.job ?? ev.idea ?? ''
    const key = `${id}|${ev.agent}`
    if (ev.kind === 'agent-start') running.set(key, { id, agent: String(ev.agent) })
    else running.delete(key)
  }
  // An escalated or killed run never logs agent-stop, so a job's agents count only while it is on the board and
  // building (a purged job is gone from the board but not from the events).
  const stage = new Map(jobs.map((j) => [j.id, j.stage]))
  const byAgent: Record<string, string[]> = {}
  const add = (agent: string, id: string) => { if (!(byAgent[agent] ??= []).includes(id)) byAgent[agent].push(id) }
  for (const { id, agent } of running.values()) {
    if (/^J-/.test(id) && !BUILDING.includes(stage.get(id) ?? '')) continue
    add(agent, id)
  }
  for (const j of jobs) if (j.stage === 'gate') add('gate', j.id)
  return byAgent
}

/** A card dropped on a column: nothing on its own column, the rework note from Ready to Building, else a move. */
export function dropAction(stage: string, to: string): 'none' | 'rework' | 'move' {
  if (COLUMNS.find((c) => c.key === to)?.stages?.includes(stage)) return 'none'
  if (stage === 'ready' && to === 'building') return 'rework'
  return 'move'
}
