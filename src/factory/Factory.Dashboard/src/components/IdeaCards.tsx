import { useState } from 'react'
import { useUi } from '@/app/ui'
import { api } from '@/lib/api'
import { leaf } from '@/lib/board'
import { cardState, prototypeApproved, stageText } from '@/lib/session'
import { cn } from '@/lib/cn'
import type { Idea, SessionSummary } from '@/lib/types'
import { useData } from '@/app/data'
import { featureLabel } from '@/lib/epics'
import { RepoSteps } from './RepoActions'
import { SpecRows } from './SpecRows'
import { Button, LinkButton } from './ui/button'

/** An Ideas card's Abandon: the first click asks, a second within 4 s abandons (contract, "Ideas"). */
function AbandonButton({ id }: { id: string }) {
  const { armed, abandon } = useUi()
  const on = armed === id
  return (
    <button type="button" data-abandon={id} onClick={(e) => { e.stopPropagation(); abandon(id) }}
      className={cn('chip action cursor-pointer bg-surface-raised', on ? 'danger border-intent-danger text-intent-danger' : 'text-content')}>
      {on ? 'Abandon?' : 'Abandon'}
    </button>
  )
}

/** Beside Abandon: whose move it is (contract, "Advancing and notices"). The factory's gets a moving marker. */
const YOURS = ['your turn', 'Ready: merge the scaffold', 'spec ready to approve', 'specs ready to approve', 'start a feature']
function WaitChip({ text, running }: { text: string; running?: boolean }) {
  const yours = YOURS.includes(text)
  return (
    <span data-session-state data-wait={yours ? 'you' : 'factory'}
      className={cn('chip inline-flex items-center gap-1.5', running && 'running', yours ? 'border-brand font-semibold text-brand' : 'text-content')}>
      {yours ? <span aria-hidden className="inline-block size-2 shrink-0 rounded-full bg-brand" /> : <span data-spinner aria-hidden className="inline-block size-2 shrink-0 animate-pulse rounded-full bg-intent-running" />}
      {text}
    </span>
  )
}

export function IdeaCard({ i, stage }: { i: Idea; stage?: string }) {
  const { openModal } = useUi()
  const { board } = useData()
  const hasSpecs = board.jobs.some((j) => j.stage === 'backlog' && j.idea === i.id)
  return (
    <div className={cn('card idea-card', i.status, i.status === 'failed' && 'border-intent-danger')} data-idea={i.id} onClick={() => openModal('idea', i.id)}>
      <div className="top">
        <span>{i.id}</span>
        <span>{i.status === 'failed' ? 'failed' : i.status === 'waiting' || i.kind === 'repo' ? '' : hasSpecs || i.closeWhenDecided ? 'specs to approve' : <>spec it: <code>/factory:idea {i.id}</code></>}</span>
      </div>
      <div className="title !font-medium">{featureLabel(board, i.from, i.feature, i.text)}</div>
      {i.target && <div className="repo" title={i.target}>→ {leaf(i.target)}</div>}
      {i.reason && <div className="meta">{i.reason}</div>}
      {i.kind === 'repo' && <RepoSteps phase={{ name: i.status === 'waiting' ? 'scaffold' : 'merged' }} prototype={i.prototype === 'approved'} />}
      <div className="meta">
        {i.base && <span className="chip kind">on {i.base}</span>}
        {i.status === 'waiting' && <WaitChip text={`waiting for bootstrap ${i.jobs?.[0] ?? ''} (${stageText(stage)})`} />}
        <AbandonButton id={i.id} />
      </div>
      <SpecRows idea={i.id} />
    </div>
  )
}

/** The step's buttons (spec 40, U9): Open prototype, the main one, and Approve once Claude has submitted it. */
function PrototypeBar({ x }: { x: SessionSummary }) {
  const { toast, refresh } = useUi()
  const [busy, setBusy] = useState(false)
  const approve = async () => {
    setBusy(true)
    const r = await api('POST', `/api/sessions/${x.id}/prototype/approve`)
    toast(r.ok ? prototypeApproved(x) : r.message || 'refused', !r.ok)
    await refresh()
    setBusy(false)
  }
  return (
    <div className="mt-2 flex flex-wrap gap-2">
      <LinkButton size="sm" data-open-prototype={x.idea} href={`/api/ideas/${x.idea}/prototype/index.html`}>Open prototype</LinkButton>
      {x.pending === 'submit_prototype' && (
        <Button size="sm" variant="secondary" type="button" data-approve-prototype disabled={busy} onClick={(e) => { e.stopPropagation(); approve() }}>Approve prototype</Button>
      )}
    </div>
  )
}

export function SessionCard({ x }: { x: SessionSummary }) {
  const { openModal } = useUi()
  const { board } = useData()
  const prototype = board.ideas.some((i) => i.id === x.idea && i.prototype === 'approved')
  return (
    <div className="card idea-card session-card border-l-[3px] border-l-brand" data-session={x.id} onClick={() => openModal('session', x.id)}>
      <div className="top">
        <span>{x.id}{x.idea ? ` · ${x.idea}` : ''}</span>
        <span>{x.costUsd ? `$${Number(x.costUsd).toFixed(2)}` : ''}</span>
      </div>
      <div className="title !font-medium">{featureLabel(board, x.from, x.feature, x.text)}</div>
      {x.target && <div className="repo" title={x.target}>→ {leaf(x.target)}</div>}
      {x.kind === 'repo' && x.phase && <RepoSteps phase={x.phase} prototype={prototype} />}
      <div className="meta">
        {x.status === 'error' ? <span className="flag">error</span>
          : <WaitChip text={cardState(x, prototype)} running={x.status === 'running'} />}
        {x.status !== 'running' && <AbandonButton id={x.id} />}
      </div>
      {/* Not while a turn is changing it: it would open the old one. */}
      {x.idea && x.status !== 'running' && x.phase?.name === 'prototype' && (x.phase.files ?? 0) > 0 && <PrototypeBar x={x} />}
      <SpecRows idea={x.idea} session={x.id} />
    </div>
  )
}
