// The Epics page (spec 32; contract, "The Epics page"): the list at #epics, and a page per epic at #epics/I-NNN.
// Its actions are RepoActions' and a feature's Edit and Delete; every state is worked out from the board, the sessions and `product`.
import { useState } from 'react'
import { useQueries, useQuery, useQueryClient } from '@tanstack/react-query'
import { useData } from '@/app/data'
import { useUi } from '@/app/ui'
import { api } from '@/lib/api'
import { cn } from '@/lib/cn'
import { epicName, epics, featureState, ideaSpecs, isListEpic, progress, stateText, waitingOnYou, type Spec } from '@/lib/epics'
import { md } from '@/lib/markdown'
import { stageText } from '@/lib/session'
import type { Idea, Product, Result } from '@/lib/types'
import { Empty } from './Evals'
import { productKey, productQuery, RepoActions } from './RepoActions'
import { Button } from './ui/button'
import { control } from './ui/control'

const asProduct = (p: Product | Result | undefined): Product | null => (p && 'features' in p ? p : null)

/** How many epics are waiting on the human: the tab's count, on every page. */
export function useEpicsWaiting(): number {
  const { board, sessions } = useData()
  const drafting = board.ideas.filter((i) => isListEpic(i) && i.status === 'drafting')
  const reads = useQueries({ queries: drafting.map(productQuery) })
  return drafting.filter((i, n) => waitingOnYou(i, asProduct(reads[n]?.data), board, sessions)).length
}

function useProduct(i: Idea): Product | null {
  return asProduct(useQuery({ ...productQuery(i), enabled: isListEpic(i) }).data)
}

function EpicRow({ i }: { i: Idea }) {
  const { board, sessions } = useData()
  const product = useProduct(i)
  const p = progress(i, product, board, sessions)
  const yours = isListEpic(i) && waitingOnYou(i, product, board, sessions)
  return (
    <a href={`#epics/${i.id}`} data-epic={i.id} data-wait={yours ? 'you' : undefined}
      className={cn('grid gap-x-4 gap-y-1 rounded-surface border border-border-subtle bg-surface-raised px-4 py-3 text-content no-underline hover:border-brand md:grid-cols-[5rem_minmax(0,2fr)_minmax(0,2fr)_8rem]',
        yours && 'border-brand')}>
      <span className="text-xs text-content-muted">{i.id}</span>
      <span>
        <span className="block font-semibold">{epicName(i)}</span>
        <span className="block text-xs text-content-muted">{i.target}</span>
      </span>
      <span className={cn('text-sm', yours ? 'font-semibold text-brand' : 'text-content-muted')}>{p?.now}</span>
      <span className="text-sm whitespace-nowrap md:text-right">{p && `${p.done} of ${p.total} done`}</span>
    </a>
  )
}

/** One spec: its title opens its job, beside its stage and PR. A cleared one has no job left to open. */
function SpecLine({ s }: { s: Spec }) {
  const { openModal } = useUi()
  return (
    <div data-spec={s.id} data-stage={s.stage} className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1 border-t border-border-subtle py-2 text-sm">
      {s.job
        ? <button type="button" className="cursor-pointer text-left text-content hover:text-brand" onClick={() => openModal('job', s.id)}>{s.id} · {s.job.title}</button>
        : <span className="text-content-muted">{s.id}</span>}
      <span className="text-xs text-content-muted">
        {stageText(s.stage)}
        {s.job?.pr && <> · <a href={s.job.pr.url} target="_blank" rel="noreferrer" className="text-brand">PR #{s.job.pr.number}</a></>}
      </span>
    </div>
  )
}

/** Edit and Delete for a feature nothing has started (contract, "Changing a feature"). The text is the document's markdown. */
function FeatureEdit({ epic, f }: { epic: string; f: Product['features'][number] }) {
  const { toast, refresh } = useUi()
  const qc = useQueryClient()
  const [mode, setMode] = useState<'edit' | 'delete' | null>(null)
  const [heading, setHeading] = useState('')
  const [text, setText] = useState('')
  const [busy, setBusy] = useState(false)
  const send = async (body: object) => {
    setBusy(true)
    const r = await api('POST', `/api/ideas/${epic}/feature`, { feature: f.heading, ...body })
    if (r.ok) {
      await qc.invalidateQueries({ queryKey: productKey(epic) })
      await refresh()
      setMode(null)
    }
    setBusy(false)
    toast(r.message, !r.ok)
  }
  const cancel = <Button type="button" variant="ghost" size="sm" disabled={busy} onClick={() => setMode(null)}>Cancel</Button>
  if (mode === 'edit') {
    return (
      <form className="mt-2 flex flex-col gap-2" onSubmit={(e) => { e.preventDefault(); void send({ heading, text }) }}>
        <input data-feature-heading aria-label="Feature" required value={heading} onChange={(e) => setHeading(e.target.value)} className={control} />
        <textarea data-feature-text aria-label="What it does" required rows={5} value={text} onChange={(e) => setText(e.target.value)} className={control} />
        <div className="flex gap-2"><Button type="submit" size="sm" data-save-feature loading={busy}>Save</Button>{cancel}</div>
      </form>
    )
  }
  if (mode === 'delete') {
    return (
      <div className="mt-2 flex flex-wrap items-center gap-2 text-sm">
        Delete this feature from the epic?
        <Button type="button" variant="danger" size="sm" data-confirm-delete loading={busy} onClick={() => send({ delete: true })}>Delete</Button>{cancel}
      </div>
    )
  }
  return (
    <div className="mt-2 flex gap-2">
      <Button type="button" variant="secondary" size="sm" data-edit-feature onClick={() => { setHeading(f.heading); setText(f.text); setMode('edit') }}>Edit</Button>
      <Button type="button" variant="ghost" size="sm" data-delete-feature onClick={() => setMode('delete')}>Delete</Button>
    </div>
  )
}

function Features({ i, product }: { i: Idea; product: Product }) {
  const { board, sessions } = useData()
  const { openModal } = useUi()
  return (
    <ol className="m-0 flex list-none flex-col gap-3 p-0">
      {product.features.map((f) => {
        const s = featureState(f, product.next, i.id, board, sessions)
        const idea = board.ideas.find((x) => x.id === f.idea)
        return (
          <li key={f.k} data-feature={f.k} data-state={s.state} className="rounded-surface border border-border-subtle bg-surface-raised px-4 py-3">
            <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
              <h3 className="m-0 text-sm font-semibold">{f.k}. {f.heading}</h3>
              <span className={cn('text-xs', s.state === 'next' ? 'font-semibold text-brand' : 'text-content-muted')}>
                {s.state === 'in session'
                  ? <button type="button" className="cursor-pointer text-brand" onClick={() => openModal('session', s.ref)}>{stateText(s)}</button>
                  : stateText(s)}
              </span>
            </div>
            <div className="md text-sm" dangerouslySetInnerHTML={{ __html: md(f.text) }} />
            {idea && ideaSpecs(board, idea).map((x) => <SpecLine key={x.id} s={x} />)}
            {i.status === 'drafting' && (s.state === 'next' || s.state === 'not started') && <FeatureEdit epic={i.id} f={f} />}
          </li>
        )
      })}
    </ol>
  )
}

function EpicBody({ i }: { i: Idea }) {
  const { board, sessions } = useData()
  const { openModal } = useUi()
  const read = useQuery({ ...productQuery(i), enabled: isListEpic(i) }).data
  const product = asProduct(read)
  // RepoActions says why while the epic is drafting; a closed one has no actions.
  const refused = i.status !== 'drafting' && read && !product ? (read as Result).message : null
  const p = progress(i, product, board, sessions)
  return (
    <>
      <header>
        <h2 className="m-0 text-xl font-semibold">{epicName(i)}</h2>
        <p className="m-0 text-sm text-content-muted">{[i.id, i.target, p && `${p.done} of ${p.total} done`].filter(Boolean).join(' · ')}</p>
      </header>
      {isListEpic(i) && i.status === 'drafting' && <div className="max-w-md"><RepoActions idea={i.id} /></div>}
      {refused && <p data-product-error className="m-0 text-sm text-intent-danger">{refused}</p>}
      {isListEpic(i)
        ? product && <Features i={i} product={product} />
        : (
          <>
            <div><Button type="button" variant="secondary" size="sm" data-open-idea onClick={() => openModal('idea', i.id)}>Open {i.id}</Button></div>
            <div className="rounded-surface border border-border-subtle bg-surface-raised px-4 pb-1">{ideaSpecs(board, i).map((s) => <SpecLine key={s.id} s={s} />)}</div>
          </>
        )}
    </>
  )
}

function EpicPage({ id }: { id: string }) {
  const { board, boardReadAt } = useData()
  const i = board.ideas.find((x) => x.id === id)
  return (
    <main id="epics" data-epic-page={id} className="mx-auto flex w-full max-w-4xl flex-col gap-4 p-4">
      <a href="#epics" className="text-sm text-content-muted hover:text-content">← Epics</a>
      {i ? <EpicBody i={i} /> : boardReadAt > 0 && <Empty>{id} is not on the board. Clear removes a finished epic.</Empty>}
    </main>
  )
}

function EpicList() {
  const { board } = useData()
  const [closed, setClosed] = useState(false)
  const shown = [...epics(board, false), ...(closed ? epics(board, true) : [])]
  return (
    <main id="epics" className="flex flex-col gap-2 p-4">
      <label className="flex items-center gap-2 text-sm text-content-muted">
        <input type="checkbox" data-show-closed checked={closed} onChange={(e) => setClosed(e.target.checked)} />
        Show closed
      </label>
      {shown.map((i) => <EpicRow key={i.id} i={i} />)}
      {!shown.length && <Empty>No open epics. A New repo makes one, and so does a New idea the grill finds is several features.</Empty>}
    </main>
  )
}

export function Epics() {
  const { epic } = useUi()
  return epic ? <EpicPage key={epic} id={epic} /> : <EpicList />
}
