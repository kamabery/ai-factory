// The Issues tab (spec 46; contract, "Issues"): what was found wrong after a merge, one entry each until it is fixed.
import { api, getJson } from './api'
import type { Result } from './types'

export type Kind = 'template' | 'factory' | 'app' | 'outside' | 'unsure'
export type Issue = {
  id: string; kind: Kind; app: string | null; title: string; what: string; cause: string | null; belongs: string | null; from: string | null
  by: string; jobs: { job: string; note: string }[]; status: 'open' | 'writing' | 'asking' | 'proposed' | 'fixing' | 'fixed' | 'dismissed'
  openedAt: string; again: boolean; job: string | null; fix: string | null; also: string | null; said: string[]; ask: string | null
  proposal: { fix: string; changes: string[]; unchecked?: string[]; size: string; cost?: string | null; person: string | null; close?: 'fixed' | 'dismissed' | null; shows?: string | null } | null
  try: { attempts: number; running: boolean; detail?: string | null } | null
  /** Why it is shown before its third job. The server leaves out the ones that wait for theirs. */
  serious?: string | null
  /** The ids that were joined into this one: a PR or an evaluation may still name them. */
  was?: { id: string }[]
}

export const issuesQuery = {
  queryKey: ['issues'],
  /** A failed read throws, so the query keeps the list it had, and an open form with it. */
  queryFn: async () => {
    const list = await getJson<{ issues: Issue[] }>('/api/issues')
    if (!list) throw new Error('the issues cannot be read')
    return list.issues
  },
}
export const changeIssue = (body: Record<string, string>): Promise<Result> => api('POST', '/api/issues', body)
export const reason = (message: string) => message.replace(/^(factory: )?issue refused: /, '')

export const TABS = { open: 'Open', proposed: 'Your move', fixing: 'In progress', fixed: 'Fixed', dismissed: 'Dismissed' } as const
export type Tab = keyof typeof TABS
export const tabOf = (i: Issue): Tab => (i.status === 'writing' ? 'fixing' : i.status === 'asking' ? 'proposed' : i.status)

/** No job may make the fix: it is in the factory, which judges every job, or the proposal says why. */
export const needsPerson = (i: Issue) => !!i.proposal?.person || i.kind === 'factory'

export const mine = (i: Issue) => i.by === 'human'
/** Theirs, or found through theirs. */
const yours = (i: Issue) => !i.by.startsWith('J-')

/** For the menu: the Open tab's number. */
export const openCount = (list: Issue[]) => list.filter((i) => tabOf(i) === 'open').length

/** The open ones, each in one section. */
export function sections(list: Issue[]): { title: string; lead: string; items: Issue[] }[] {
  const ours = (i: Issue) => i.kind !== 'app' && i.kind !== 'outside' && !yours(i)
  return [
    { title: 'Issues in your apps', lead: 'Only you add these. A proposal finds the cause and the job that brought it in.', items: list.filter((i) => i.kind === 'app') },
    { title: 'Other problems you reported', lead: 'In the templates, the factory, or not sure yet.', items: list.filter((i) => i.kind !== 'app' && i.kind !== 'outside' && yours(i)) },
    { title: 'Serious', lead: 'Shown at once, however many jobs met it.', items: list.filter((i) => ours(i) && !!i.serious) },
    { title: 'Keeps coming back', lead: 'Hit three or more jobs, or open again after it was closed or worked on.', items: list.filter((i) => ours(i) && !i.serious) },
    { title: 'Outside our control', lead: 'GitHub, Azure or Docker. Kept so that a repeat is noticed.', items: list.filter((i) => i.kind === 'outside') },
  ].filter((s) => s.items.length > 0)
}

/** What a human session needs to fix one no job may. */
export function fixPrompt(i: Issue): string {
  const line = (label: string, value: string | null | undefined) => (value ? `${label}: ${value}\n` : '')
  return `Fix this problem in ${i.kind === 'factory' ? 'the factory' : i.app ?? 'the templates'} (${i.id}).\n\n${i.title}\n${line('What happens', i.what)}${line('Cause', i.cause)}${line('Fix belongs in', i.belongs)}`
    + line('Seen in', i.jobs.map((j) => `${j.job}: ${j.note}`).join('; '))
    + (i.proposal ? `${line('Proposed fix', i.proposal.fix)}${i.proposal.changes.map((c) => `- ${c}\n`).join('')}` : '')
    + (i.proposal?.unchecked?.length ? `Not checked:\n${i.proposal.unchecked.map((c) => `- ${c}\n`).join('')}` : '')
    + `\nWrite "Fixes ${i.id}" in the PR.`
}
