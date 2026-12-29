// The Evaluations tab (contract, "Evaluations").
import type { Job } from './types'

export type EvalEntry = {
  job: string; title?: string; idea?: string; target?: string; rating: string; pending?: boolean
  /** Who wrote it, and what the factory's cost; `why` an owed one failed (spec 36). */
  by?: string; evalCostUsd?: number | null; why?: string
  human?: { rating: string } | null; evaluatedAt?: string
  stage?: string; round?: number; flag?: string; gate?: string; decision?: string; merged?: string
  costUsd?: number | null; durationMs?: number; gateMs?: number
  models?: Record<string, { costUsd?: number; outputTokens?: number }>
  agents?: { agent: string; round?: number; ms?: number }[]
}

const num = (id: string) => Number(id.replace(/\D/g, ''))

/** How far the evaluation the factory owes a done job is (contract, "The factory's evaluation"), or '' for none owed. */
export const evalState = (j: Job) => ({ pending: 'eval pending', running: 'evaluating', failed: 'eval failed' })[j.eval?.status ?? ''] ?? ''

/** Done jobs on the board with no evaluation yet, and discarded ones that are owed one (spec 46). */
export function pendingEvals(list: EvalEntry[], jobs: Job[]): EvalEntry[] {
  const done = new Set(list.map((e) => e.job))
  return jobs.filter((j) => (j.stage === 'done' || (j.stage === 'discarded' && evalState(j))) && !done.has(j.id))
    .map((j) => ({ job: j.id, idea: j.idea, title: j.title, target: j.target, rating: evalState(j) || 'not evaluated', pending: true,
      why: j.eval?.detail,
      stage: j.stage, round: j.round, flag: j.flag?.reason, merged: j.merged?.sha, costUsd: j.costUsd, durationMs: j.durationMs }))
}

export const evalRows = (list: EvalEntry[], jobs: Job[]) => [...list, ...pendingEvals(list, jobs)].sort((a, b) => num(b.job) - num(a.job))

export function parseFeedback(text: string): { rating: string; note: string } {
  const m = text.match(/^Rating: (good|mixed|poor)(?:\r?\n){0,2}([\s\S]*)$/)
  return m ? { rating: m[1], note: m[2].trimEnd() } : { rating: '', note: '' }
}

export const feedbackBody = (rating: string, note: string) => `Rating: ${rating}\n\n${note}\n`
