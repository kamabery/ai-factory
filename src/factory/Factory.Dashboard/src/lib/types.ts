// The shapes the dashboard reads: board.json, events.jsonl, canary.json and the API's JSON (contract, "board.json",
// "events.jsonl", "Dashboard API"). Only the fields the page uses.

export type Flag = { reason: string; detail?: string; why?: string; stage?: string; session?: string; resetsAt?: string; log?: string }

export type HistoryEntry = { ts?: string; from: string; to: string; by: string }

export type Deploy = {
  status?: string
  attempts?: number
  /** The job's round the last attempt was for (spec 38). */
  round?: number
  urls?: { frontend?: string | null; api?: string | null; workbook?: string | null } | null
  destroyAt?: string
  destroyError?: string
  destroyFailures?: number
}

export type Merged = { sha: string; repo: string; pr?: string; added?: string[]; modified?: string[] }

export type Job = {
  id: string
  stage: string
  round: number
  /** The round its passes count from, set by a rework; absent means 1 (spec 43). */
  passFrom?: number
  title: string
  target?: string
  idea?: string
  kind?: string
  base?: string
  baseMoved?: { by?: string; sha?: string; at?: string } | null
  createdAt?: string
  approvedAt?: string
  updatedAt?: string
  history?: HistoryEntry[]
  flag?: Flag | null
  reviews?: Record<string, string>
  /** The SRE stage's verdict (spec 27): PASS or CHANGES. */
  sre?: string
  /** The deep review (spec 44): once per job, in the round it names. */
  deepReview?: { status: string; round: number; verdict?: string | null; detail?: string | null } | null
  costUsd?: number | null
  durationMs?: number
  pr?: { number: number; url: string } | null
  merged?: Merged | null
  gate?: Record<string, string> | null
  deploy?: Deploy | null
  /** The evaluation the factory still owes a done job (spec 36). */
  eval?: { status: string; attempts?: number; detail?: string; resetsAt?: string } | null
}

export type Idea = {
  id: string
  text: string
  target?: string
  status: string
  jobs?: string[]
  reason?: string
  base?: string
  /** idea-done ran while specs waited in backlog: it closes when the last is decided (spec 22). */
  closeWhenDecided?: boolean
  /** A New repo idea (spec 22) or an epic idea (spec 32): its features started so far, by heading. */
  kind?: string
  /** A new target's scaffold options: its first job is the bootstrap. */
  scaffold?: unknown
  /** A list epic's changed features, until a PR carries them (spec 32). */
  edits?: unknown[]
  /** An epic idea's document on its target (spec 32). */
  epic?: string
  features?: { heading: string; idea: string }[]
  /** A feature idea started from a repo or epic idea. */
  from?: string
  feature?: string
  /** The human approved its prototype (spec 30). */
  prototype?: string
  prototypeApprovedAt?: string
}

/** GET /api/ideas/<I>/product: a repo idea's features on main (contract, "Ideas", "A New repo idea"). */
export type Product = { features: { k: number; heading: string; text: string; idea: string | null }[]; next: number | null; home: string | null }

export type Board = { jobs: Job[]; ideas: Idea[] }

export type FactoryEvent = {
  ts?: string
  kind: string
  job?: string
  idea?: string
  agent?: string
  agentId?: string
  round?: number
  from?: string
  to?: string
  by?: string
  reason?: string
  detail?: string
  costUsd?: number
  durationMs?: number
}

export type Config = {
  enabled?: boolean
  model?: string
  owner?: string
  templatesRepo?: string
  deploys?: boolean
  /** How many jobs may build at once (FACTORY_MAX_JOBS). */
  maxJobs?: number
  /** How many passes a job gets before it comes to the human (FACTORY_MAX_PASSES). */
  maxPasses?: number
  mode?: string | null
  provider?: string | null
}

/** GET /api/canary (contract, "Canary", "Why it is due"): the due chip. */
export type CanaryDue = { due?: boolean; reasons?: string[]; typicalMinutes?: number }

export type Canary = {
  status?: string
  version?: string
  phase?: 'wake' | 'scaffold' | 'deploy' | 'smoke' | 'signin' | 'telemetry' | null
  deploy?: { done: number; total: number } | null
  run?: string | null
  error?: string | null
  log?: string
  startedAt?: string
  /** The job whose deploy needed it, and why; null for one run by hand (spec 41). */
  job?: string | null
  why?: string | null
  teardown?: { status?: string; error?: string; failures?: number } | null
}

/** A session's phase, worked out by the server (contract, "Idea sessions (dashboard)", "The phase"). */
export type Phase = {
  name: 'brief' | 'prototype' | 'scaffold' | 'specs' | 'build' | 'grill' | 'review' | 'merged'
  /** The prototype phase's file count (spec 30). */
  files?: number
  /** In `specs`: those written and not decided. */
  undecided?: number
  job?: string
  stage?: string
  pr?: { number: number; url: string } | null
  jobs?: { id: string; title?: string; stage: string; pr?: { number: number; url: string } | null; deploy?: Deploy | null }[]
}

export type SessionSummary = {
  /** The UI tool that waits for the human. */
  pending?: string | null
  id: string
  target?: string
  text: string
  status: string
  idea?: string | null
  bootstrap?: string | null
  costUsd?: number
  newTarget?: boolean
  notices?: Partial<Record<'scaffold-ready' | 'specs-ready', string>> | null
  phase?: Phase
  kind?: string | null
  from?: string | null
  feature?: string | null
}

/** Every write's answer (contract, "Dashboard API"). */
export type Result = { ok: boolean; message: string }
