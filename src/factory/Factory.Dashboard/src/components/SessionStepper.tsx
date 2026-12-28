import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useData } from '@/app/data'
import { useUi } from '@/app/ui'
import { Button } from '@/components/ui/button'
import { getText } from '@/lib/api'
import { cn } from '@/lib/cn'
import { md } from '@/lib/markdown'
import { phaseSteps, stageText, waitingText, type Phase } from '@/lib/session'
import { Actions, Md } from './Modal'
import { RepoActions } from './RepoActions'

type Session = { status: string; newTarget?: boolean; target?: string; bootstrap?: string | null; idea?: string | null; kind?: string | null; pending?: { name: string } | null; specs?: unknown[] }

const link = 'inline-flex items-center rounded-control border border-border-subtle bg-surface-raised px-3.5 py-2 text-sm font-medium text-content hover:border-brand'

/** The finished phases that leave something to read; the prototype has its own button. */
const READABLE = ['brief', 'grill', 'specs']

/**
 * A session's phases, Brief → Scaffold (J-NNN, a new repo only) → Specs → Build, with the current one lit: the window's
 * heading. A finished one opens again to read (spec 40).
 */
export function SessionSteps({ s, phase, reading, onRead }: { s: Session; phase: Phase; reading?: string | null; onRead: (step: string) => void }) {
  const { board } = useData()
  const prototype = phase.name === 'prototype' || board.ideas.some((i) => i.id === s.idea && i.prototype === 'approved')
  return (
    <ol data-stepper data-phase={phase.name} className="m-0 flex list-none flex-wrap items-center gap-1 p-0 text-sm">
      {phaseSteps(phase, s.bootstrap, s.kind === 'repo', prototype, !!s.newTarget).map((st) => (
        <li key={st.key} data-step={st.key} data-state={st.state} aria-current={st.state === 'now' ? 'step' : undefined}
          className={cn('rounded-control px-2.5 py-0.5',
            st.state === 'now' ? 'bg-brand-subtle font-semibold text-content' : st.state === 'done' ? 'text-content' : 'text-content-muted')}>
          {st.state === 'done' && READABLE.includes(st.key)
            ? <button type="button" aria-pressed={reading === st.key} className={cn('cursor-pointer hover:underline', reading === st.key && 'text-brand underline')} onClick={() => onRead(st.key)}>{st.label}</button>
            : st.label}
        </li>
      ))}
    </ol>
  )
}

/**
 * What the current phase waits on, in plain text (contract, "Idea sessions (dashboard)", "The phase"). The scaffold is
 * merged here or on the board; the specs then start with no click.
 */
export function PhaseInfo({ s, phase }: { s: Session; phase: Phase }) {
  const { move } = useUi()
  const [merging, setMerging] = useState(false)
  const toMerge = (phase.name === 'scaffold' && phase.stage === 'ready') || phase.name === 'review'
  const merge = async () => {
    setMerging(true)
    await move(phase.job!, 'done')
    setMerging(false)
  }
  return (
    <div data-phase-info className="mb-3 rounded-surface border border-border-subtle bg-surface-sunken px-3 py-2.5">
      <p data-waiting className="m-0">{waitingText(phase, s)}</p>
      {toMerge && (
        <>
          <Actions>
            {phase.pr && <a id="s-boot-pr" className={link} href={phase.pr.url} target="_blank" rel="noopener">Open PR #{phase.pr.number}</a>}
            <Button id="s-merge-boot" disabled={merging} onClick={merge}>{merging ? 'Merging…' : 'Merge'}</Button>
          </Actions>
          <p className="mt-1.5 mb-0 text-xs text-content-muted">
            Merged it on GitHub instead? The dashboard records that at its next PR sync, while it is open, and {s.kind === 'repo' ? 'its features can start then' : 'the specs start then'}.
          </p>
        </>
      )}
      {(phase.name === 'scaffold' || phase.name === 'review') && phase.job && <BootSpec job={phase.job} stage={phase.stage} />}
      {phase.name === 'merged' && s.idea && <RepoActions idea={s.idea} />}
      {phase.name === 'build' && (
        <ul className="mt-2 mb-0 pl-4" data-build>
          {(phase.jobs ?? []).map((j) => (
            <li key={j.id} data-build-job={j.id}>
              <b>{j.id}</b> {j.title} <span className="text-content-muted">{stageText(j.stage)}</span>
              {j.pr?.url && <> · <a href={j.pr.url} target="_blank" rel="noopener" className="text-brand">PR #{j.pr.number}</a></>}
              {j.deploy?.status === 'up' && j.deploy.urls?.frontend && <> · <a href={j.deploy.urls.frontend} target="_blank" rel="noopener" className="text-brand">preview</a></>}
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}

function BootSpec({ job, stage }: { job: string; stage?: string }) {
  const spec = useQuery({ queryKey: ['text', `/state/jobs/${job}/spec.md`, stage], queryFn: () => getText(`/state/jobs/${job}/spec.md`) }).data
  return (
    <details className="mt-2">
      <summary className="cursor-pointer font-semibold">Bootstrap spec</summary>
      <Md html={spec === undefined ? '…' : md(spec)} data-boot-spec />
    </details>
  )
}
