// The Epics page (spec 32; contract, "The Epics page"): list epics and spec epics, off the board. Read-only: the
// actions are the repo card's (RepoActions), and every state is worked out from the board, the sessions and `product`.
import { useState } from 'react'
import { useQueries } from '@tanstack/react-query'
import { useData } from '@/app/data'
import { useUi } from '@/app/ui'
import { leaf } from '@/lib/board'
import { cn } from '@/lib/cn'
import { epicName, featureState, listEpics, specEpics, specJobs, waitingOnYou, type FeatureState } from '@/lib/epics'
import { stageText } from '@/lib/session'
import type { Board, Idea, Product, Result } from '@/lib/types'
import { Empty } from './Evals'
import { productKey, readProduct, RepoActions } from './RepoActions'

const isProduct = (p: Product | Result | undefined): p is Product => !!p && 'features' in p

/** Each drafting list epic's `product`, shared with RepoActions' read, and how many epics are waiting on the human. */
export function useEpics() {
  const { board, sessions } = useData()
  const open = listEpics(board, false)
  const reads = useQueries({
    queries: open.map((i) => ({
      queryKey: [...productKey(i.id), i.features?.length ?? 0],
      queryFn: () => readProduct(i.id),
      staleTime: 60_000,
    })),
  })
  const products = new Map(open.map((i, n) => [i.id, reads[n]?.data]))
  const waiting = open.filter((i) => { const p = products.get(i.id); return isProduct(p) && waitingOnYou(i, p, board, sessions) }).length
  return { products, waiting }
}

function stateText(s: FeatureState): string {
  if (s.state === 'building') return `building ${s.ref} (${stageText(s.stage)})`
  if (s.state === 'in session' || s.state === 'idea') return `${s.state} ${s.ref}`
  return s.state
}

function SpecRow({ id, stage }: { id: string; stage: string }) {
  return (
    <div data-spec={id} data-stage={stage} className="flex justify-between gap-2 pl-3 text-xs text-content-muted">
      <span>{id}</span><span>{stageText(stage)}</span>
    </div>
  )
}

function ListEpicCard({ i, product }: { i: Idea; product: Product | Result | undefined }) {
  const { board, sessions } = useData()
  const { openModal } = useUi()
  const p = isProduct(product) ? product : null
  const yours = !!p && waitingOnYou(i, p, board, sessions)
  return (
    <div className={cn('card idea-card', yours && 'border-brand')} data-epic={i.id} data-wait={yours ? 'you' : undefined}>
      <div className="top"><span>{i.id}</span><span>{i.kind === 'repo' ? 'New repo' : 'epic'} · {i.status}</span></div>
      <div className="title !font-medium">{epicName(i)}</div>
      {i.target && <div className="repo" title={i.target}>→ {leaf(i.target)}</div>}
      {p && (
        <div className="mt-2 flex flex-col gap-1">
          {p.features.map((f) => {
            const s = featureState(f, p.next, i.id, board, sessions)
            const idea = f.idea ? board.ideas.find((x) => x.id === f.idea) : undefined
            const specs = idea ? specJobs(board, idea) : []
            return (
              <div key={f.k} data-feature={f.k} data-state={s.state}
                className={cn('text-sm', s.state === 'in session' && 'cursor-pointer')}
                onClick={s.state === 'in session' ? () => openModal('session', s.ref) : undefined}>
                <div className="flex justify-between gap-2">
                  <span>{f.k}. {f.heading}</span>
                  <span className={cn('text-xs', s.state === 'next' ? 'font-semibold text-brand' : 'text-content-muted')}>{stateText(s)}</span>
                </div>
                {specs.length >= 2 && specs.map((j) => <SpecRow key={j.id} id={j.id} stage={j.stage} />)}
              </div>
            )
          })}
        </div>
      )}
      {i.status === 'drafting' && <RepoActions idea={i.id} />}
    </div>
  )
}

function SpecEpicCard({ i, board }: { i: Idea; board: Board }) {
  const { openModal } = useUi()
  return (
    <div className="card idea-card cursor-pointer" data-epic={i.id} onClick={() => openModal('idea', i.id)}>
      <div className="top"><span>{i.id}</span><span>{specJobs(board, i).length} specs · {i.status}</span></div>
      <div className="title !font-medium">{i.text}</div>
      {i.target && <div className="repo" title={i.target}>→ {leaf(i.target)}</div>}
      <div className="mt-2 flex flex-col gap-1">{specJobs(board, i).map((j) => <SpecRow key={j.id} id={j.id} stage={j.stage} />)}</div>
    </div>
  )
}

export function Epics() {
  const { board } = useData()
  const { products } = useEpics()
  const [closed, setClosed] = useState(false)
  const lists = [...listEpics(board, false), ...(closed ? listEpics(board, true) : [])]
  const specs = [...specEpics(board, false), ...(closed ? specEpics(board, true) : [])]
  return (
    <main id="epics" className="flex flex-col gap-3 p-4">
      <label className="flex items-center gap-2 text-sm text-content-muted">
        <input type="checkbox" data-show-closed checked={closed} onChange={(e) => setClosed(e.target.checked)} />
        Show closed
      </label>
      <div className="grid grid-cols-1 items-start gap-3 md:grid-cols-[repeat(auto-fill,minmax(280px,1fr))]">
        {lists.map((i) => <ListEpicCard key={i.id} i={i} product={products.get(i.id)} />)}
        {specs.map((i) => <SpecEpicCard key={i.id} i={i} board={board} />)}
      </div>
      {!lists.length && !specs.length && <Empty>No epics. A New repo, or a New idea the grill finds is several features, makes one.</Empty>}
    </main>
  )
}
