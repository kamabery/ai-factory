import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import type { CSSProperties, DragEvent } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { keys, useData } from '@/app/data'
import { useHeading, useUi } from '@/app/ui'
import { Button } from '@/components/ui/button'
import { Info } from '@/components/ui/info'
import { api } from '@/lib/api'
import { approvedFirst, COLUMNS, DROP_TARGETS, dropAction, shownColumns } from '@/lib/board'
import { ideasColumn } from '@/lib/epics'
import { cn } from '@/lib/cn'
import type { Board as BoardData, Job } from '@/lib/types'
import { IdeaCard, SessionCard } from './IdeaCards'
import { SpecCard } from './SpecRows'
import { JobCard } from './JobCard'

const TICK_MS = 15_000

type Place = { el: HTMLElement; x: number; y: number; slide?: Animation }

/**
 * FLIP: each card slides from where it was to where it is now. Its place is its offset on the board, which neither scrolling
 * nor a slide under way changes: the board is drawn on every poll, and only a card whose place changed may start one.
 */
function useFlip(root: React.RefObject<HTMLElement | null>) {
  const was = useRef(new Map<string, Place>())
  useLayoutEffect(() => {
    const now = new Map<string, Place>()
    const top = root.current?.offsetTop ?? 0
    for (const el of root.current?.querySelectorAll<HTMLElement>('[data-card]') ?? []) {
      const place: Place = { el, x: el.offsetLeft, y: el.offsetTop - top }
      const before = was.current.get(el.dataset.card!)
      now.set(el.dataset.card!, place)
      if (!before) continue
      if (before.el === el) place.slide = before.slide
      let dx = before.x - place.x, dy = before.y - place.y
      if (!dx && !dy) continue
      // Its place changed again while it slides: go on from where it is seen.
      if (place.slide?.playState === 'running') {
        const at = new DOMMatrix(getComputedStyle(el).transform)
        dx += at.e
        dy += at.f
        place.slide.cancel()
      }
      place.slide = el.animate?.([{ transform: `translate(${dx}px, ${dy}px)` }, { transform: 'none' }], { duration: 450, easing: 'cubic-bezier(.2,.7,.2,1)' })
    }
    was.current = now
  })
}

export function Board() {
  const { board, boardReadAt, sessions, config } = useData()
  const { move, openModal, toast, refresh } = useUi()
  const qc = useQueryClient()
  const [tick, setTick] = useState(() => Date.now())
  const [dragging, setDragging] = useState<{ id: string; stage: string } | null>(null)
  const root = useRef<HTMLElement>(null)
  useFlip(root)
  // The cards' clocks run to the last board read, or to a 15 s tick between changes, as the old page re-rendered.
  useEffect(() => { const t = setInterval(() => setTick(Date.now()), TICK_MS); return () => clearInterval(t) }, [])
  const now = Math.max(tick, boardReadAt)

  const onDragStart = (j: Job, e: DragEvent) => {
    e.dataTransfer.setData('text/plain', j.id)
    e.dataTransfer.effectAllowed = 'move'
    setDragging({ id: j.id, stage: j.stage })
  }
  const onDrop = async (to: string, e: DragEvent) => {
    if (!dragging) return
    e.preventDefault()
    const { id, stage } = dragging
    setDragging(null)
    const action = dropAction(stage, to)
    if (action === 'rework') {
      openModal('job', id, { focusRework: true, dropped: true })
      toast('Add a rework note, then press Rework')
    } else if (action === 'move') await move(id, to)
  }

  const purge = async () => {
    const res = await api('POST', '/api/purge')
    await refresh()
    const fresh = qc.getQueryData<BoardData>(keys.board) ?? board
    const kept = fresh.jobs.filter((j) => j.stage === 'done' || j.stage === 'discarded').map((j) => j.id)
    const keptMsg = kept.length ? `${kept.join(', ')} kept until evaluated` : ''
    const cleared = res.message ? `Cleared ${res.message.split('\n').join(', ')}` : kept.length ? '' : 'Nothing to clear'
    toast(res.ok ? [cleared, keptMsg].filter(Boolean).join(' · ') : res.message, !res.ok)
  }

  // A dropped card stays where it was dropped, and goes back only when the move is refused or given up. One for Building is
  // last in the queue, as it will be once it is approved again.
  const heading = useHeading()
  const jobs = new Map(board.jobs.map((j) => [j.id, j]))
  const placed = board.jobs.map((j) => {
    const to = heading(j)
    return to === 'done' ? { ...j, stage: 'done' } : to === 'building' ? { ...j, stage: 'approved', approvedAt: '9' } : j
  })
  const inSession = new Set(sessions.map((x) => x.idea).filter(Boolean))
  // Epics are off the board (spec 32): a drafting list epic and a merged repo session are on the Epics page.
  const { sessions: shownSessions, ideas: shownIdeas } = ideasColumn(board, sessions)
  // A backlog spec is listed on its idea's card, or its session's; one whose idea is not shown has a card of its own.
  const listed = new Set([...inSession, ...shownIdeas.filter((i) => i.status !== 'failed').map((i) => i.id)])
  const loose = board.jobs.filter((j) => j.stage === 'backlog' && !(j.idea && listed.has(j.idea)))
  const shown = shownColumns(sessions.map((x) => x.phase?.name))
  const columns = COLUMNS.filter((c) => shown.includes(c.key)).map((c) => {
    const items = c.key === 'ideas'
      ? [...shownSessions.map((x) => <SessionCard key={x.id} x={x} />),
        ...shownIdeas.map((i) => <IdeaCard key={i.id} i={i} stage={board.jobs.find((j) => j.id === i.jobs?.[0])?.stage} />),
        ...loose.map((j) => <SpecCard key={j.id} j={j} />)]
      : c.key === 'prototype' ? sessions.filter((x) => x.phase?.name === 'prototype').map((x) => <SessionCard key={x.id} x={x} />)
      : approvedFirst(placed.filter((j) => c.stages!.includes(j.stage))).map((j) => (
        <JobCard key={j.id} j={jobs.get(j.id)!} now={now} onDragStart={onDragStart} onDragEnd={() => setDragging(null)} />
      ))
    // An empty column is a strip, and the others take its room (spec 37). Ideas never is: New idea is there.
    return { ...c, items, strip: !items.length && c.key !== 'ideas' }
  })
  // On a quiet board the cards stop growing at a readable width.
  const widest = columns.some((c) => c.strip) ? '420px' : '1fr'
  const cols = columns.map((c) => (c.strip ? '46px' : `minmax(220px,${widest})`)).join(' ')
  // On Done's strip too: with nothing Done it still removes the discarded jobs, which have no column.
  const clear = (
    <Button id="purge-btn" variant="secondary" size="sm" onClick={purge}
      title="Remove discarded and evaluated done cards, their folders and branches; done ones waiting for their evaluation stay">Clear</Button>
  )
  return (
    <main id="board" ref={root} style={{ '--cols': cols } as CSSProperties}
      className="grid grid-cols-1 items-stretch gap-2.5 overflow-x-auto p-4 md:grid-cols-(--cols)">
      {columns.map(({ items, strip, ...c }) => {
        const lit = dragging && (DROP_TARGETS[dragging.stage] ?? []).includes(c.key)
        return (
          <section key={c.key} data-column={c.key} data-strip={strip ? '' : undefined}
            className={cn('flex min-w-0 flex-col rounded-surface border border-border-subtle bg-surface-sunken', !strip && 'md:min-h-[200px]',
              lit && 'drop-ok outline-2 -outline-offset-2 outline-brand outline-dashed')}
            onDragOver={(e) => { if (dragging) e.preventDefault() }} onDrop={(e) => onDrop(c.key, e)}>
            {strip ? (
              <h2 className="m-0 flex items-center gap-2 px-3 py-2.5 text-sm font-semibold text-content-muted md:flex-col md:px-0 md:py-3">
                <span className="font-normal">0</span>
                <Info label={c.label} text={c.info} />
                <span className="whitespace-nowrap max-md:-order-1 md:[writing-mode:vertical-rl]">{c.label}</span>
                {c.key === 'done' && <span className="max-md:ml-auto md:[writing-mode:vertical-rl] md:[&>button]:px-1 md:[&>button]:py-2.5">{clear}</span>}
              </h2>
            ) : <>
            <h2 className="m-0 flex min-h-11 items-center gap-1.5 px-3 py-2 text-sm font-semibold text-content">
              {c.label}
              <span className="font-normal text-content-muted">{items.length}</span>
              <Info label={c.label} text={c.info} />
              <span className="ml-auto flex items-center gap-2">
                {c.key === 'done' && clear}
                {c.key === 'ideas' && config.enabled && (
                  <Button id="new-idea-btn" size="sm" onClick={() => openModal('new-session', null)}
                    title="Grill an idea with Claude, here">New idea</Button>
                )}
              </span>
            </h2>
            <div className="flex flex-1 flex-col gap-2 px-2 pb-2">{items}</div>
            </>}
          </section>
        )
      })}
    </main>
  )
}
