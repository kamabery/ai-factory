// The Epics page (spec 32; contract, "The Epics page"): a table of features at #epics, and a page per feature at #epics/I-NNN/<k>.
// Its actions are RepoActions' and a feature's Edit and Delete; every state is worked out from the board, the sessions and `product`.
import { useState } from 'react'
import { useQueries, useQuery, useQueryClient } from '@tanstack/react-query'
import { useData } from '@/app/data'
import { useUi } from '@/app/ui'
import { api } from '@/lib/api'
import { cn } from '@/lib/cn'
import { epicName, epics, featureState, ideaSpecs, isListEpic, progress, stateText, waitingOnYou, type FeatureState, type Spec } from '@/lib/epics'
import { md } from '@/lib/markdown'
import { stageText } from '@/lib/session'
import type { Idea, Product, Result } from '@/lib/types'
import { Empty } from './Evals'
import { productKey, productQuery, RepoActions } from './RepoActions'
import { Button, LinkButton } from './ui/button'
import { control } from './ui/control'

const asProduct = (p: Product | Result | undefined): Product | null => (p && 'features' in p ? p : null)

/** How many epics are waiting on the human: the tab's count, on every page. */
export function useEpicsWaiting(): number {
  const { board, sessions } = useData()
  const drafting = board.ideas.filter((i) => isListEpic(i) && i.status === 'drafting')
  const reads = useQueries({ queries: drafting.map(productQuery) })
  return drafting.filter((i, n) => waitingOnYou(i, asProduct(reads[n]?.data), board, sessions)).length
}

/** A list epic's product, or why it cannot be read. */
function useProduct(i: Idea): { product: Product | null; refused: string | null } {
  const read = useQuery({ ...productQuery(i), enabled: isListEpic(i) }).data
  const product = asProduct(read)
  return { product, refused: read && !product ? (read as Result).message : null }
}

/** One spec: it opens its job, beside its stage and PR. A cleared one has no job left to open. */
function SpecLine({ s, title }: { s: Spec; title?: boolean }) {
  const { openModal } = useUi()
  const name = title && s.job ? `${s.id} · ${s.job.title}` : s.id
  return (
    <div data-spec={s.id} data-stage={s.stage} className="flex flex-wrap items-baseline gap-x-3 py-0.5">
      {s.job
        ? <button type="button" className="cursor-pointer text-left text-brand hover:underline" onClick={() => openModal('job', s.id)}>{name}</button>
        : <span className="text-content-muted">{name}</span>}
      <span className="text-content-muted">{stageText(s.stage)}</span>
      {s.job?.pr && <a href={s.job.pr.url} target="_blank" rel="noreferrer" className="text-brand hover:underline">PR #{s.job.pr.number}</a>}
    </div>
  )
}

/** A feature's state in words; a session's opens the session. */
function Status({ s }: { s: FeatureState }) {
  const { openModal } = useUi()
  if (s.state === 'in session') return <button type="button" className="cursor-pointer text-brand hover:underline" onClick={() => openModal('session', s.ref)}>{stateText(s)}</button>
  return <span className={s.state === 'next' ? 'font-semibold text-brand' : 'text-content-muted'}>{stateText(s)}</span>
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
      if ('delete' in body) location.hash = '#epics'
    }
    setBusy(false)
    toast(r.message, !r.ok)
  }
  const cancel = <Button type="button" variant="ghost" size="sm" disabled={busy} onClick={() => setMode(null)}>Cancel</Button>
  if (mode === 'edit') {
    return (
      <form className="mt-2 flex flex-col gap-2" onSubmit={(e) => { e.preventDefault(); void send({ heading, text }) }}>
        <input data-feature-heading aria-label="Feature" required value={heading} onChange={(e) => setHeading(e.target.value)} className={control} />
        <textarea data-feature-text aria-label="What it does" required rows={14} value={text} onChange={(e) => setText(e.target.value)} className={control} />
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

const cell = 'px-4 py-3 align-top'

/** An epic's group in the table: its heading row with its actions, then a row per feature, or per spec for a spec epic. */
function EpicGroup({ i }: { i: Idea }) {
  const { board, sessions } = useData()
  const { openModal } = useUi()
  const { product, refused } = useProduct(i)
  const p = progress(i, product, board, sessions)
  const list = isListEpic(i)
  const acts = list && i.status === 'drafting'
  return (
    <tbody data-epic={i.id} data-wait={list && waitingOnYou(i, product, board, sessions) ? 'you' : undefined}>
      <tr className="border-t border-border-strong bg-surface-sunken">
        <th scope="rowgroup" colSpan={3} className="px-4 py-3 text-left font-normal">
          <div className="flex flex-wrap items-start justify-between gap-x-6 gap-y-2">
            <div>
              {list
                ? <span className="text-base font-semibold">{epicName(i)}</span>
                : <button type="button" data-open-idea className="cursor-pointer text-left text-base font-semibold hover:underline" onClick={() => openModal('idea', i.id)}>{epicName(i)}</button>}
              <div className="text-content-muted">{[i.id, i.target, p && `${p.done} of ${p.total} done`].filter(Boolean).join(' · ')}</div>
              {refused && !acts && <div data-product-error className="text-intent-danger">{refused.replace(/^product refused: /, '')}</div>}
            </div>
            {i.prototype === 'approved' && (
              <LinkButton size="sm" variant="secondary" className="md:ml-auto" data-open-prototype={i.id} href={`/api/ideas/${i.id}/prototype/index.html`}>Open prototype</LinkButton>
            )}
            {acts && <div className="-mt-2 w-full md:w-72"><RepoActions idea={i.id} /></div>}
          </div>
        </th>
      </tr>
      {product?.features.map((f) => {
        const s = featureState(f, product.next, i.id, board, sessions)
        const idea = board.ideas.find((x) => x.id === f.idea)
        return (
          <tr key={f.k} data-feature={f.k} data-state={s.state} className="border-t border-border-subtle">
            <td className={cell}><a href={`#epics/${i.id}/${f.k}`} className="font-medium text-brand hover:underline">{f.heading}</a></td>
            <td className={cell}><Status s={s} /></td>
            <td className={cell}>{idea && ideaSpecs(board, idea).map((x) => <SpecLine key={x.id} s={x} />)}</td>
          </tr>
        )
      })}
      {!list && ideaSpecs(board, i).map((s) => (
        <tr key={s.id} className="border-t border-border-subtle">
          <td className={cell}>{s.job?.title ?? s.id}</td>
          <td className={cn(cell, 'text-content-muted')}>{stageText(s.stage)}</td>
          <td className={cell}><SpecLine s={s} /></td>
        </tr>
      ))}
    </tbody>
  )
}

function EpicsTable() {
  const { board } = useData()
  const [closed, setClosed] = useState(false)
  const shown = [...epics(board, false), ...(closed ? epics(board, true) : [])]
  return (
    <main id="epics" className="mx-auto flex w-full max-w-6xl flex-col gap-3 p-4">
      <label className="flex items-center gap-2 text-sm text-content-muted">
        <input type="checkbox" data-show-closed checked={closed} onChange={(e) => setClosed(e.target.checked)} />
        Show closed
      </label>
      {shown.length ? (
        <div className="overflow-x-auto rounded-surface border border-border-subtle bg-surface-raised">
          <table className="w-full border-collapse text-left text-sm">
            <thead>
              <tr className="text-content-muted">
                <th scope="col" className="w-1/2 px-4 py-2 font-medium">Feature</th>
                <th scope="col" className="w-1/4 px-4 py-2 font-medium">Status</th>
                <th scope="col" className="w-1/4 px-4 py-2 font-medium">Specs</th>
              </tr>
            </thead>
            {shown.map((i) => <EpicGroup key={i.id} i={i} />)}
          </table>
        </div>
      ) : <Empty>No open epics. A New repo makes one, and so does a New idea the grill finds is several features.</Empty>}
    </main>
  )
}

function Breadcrumb({ trail }: { trail: string[] }) {
  return (
    <nav aria-label="Breadcrumb" data-breadcrumb>
      <ol className="m-0 flex list-none flex-wrap gap-x-2 p-0 text-sm text-content-muted">
        <li><a href="#epics" className="text-brand hover:underline">Epics</a></li>
        {trail.map((x, n) => (
          <li key={n} aria-current={n === trail.length - 1 ? 'page' : undefined} className="before:mr-2 before:text-content-muted before:content-['/']">{x}</li>
        ))}
      </ol>
    </nav>
  )
}

function FeaturePage({ i, k }: { i: Idea; k: number }) {
  const { board, sessions } = useData()
  const { product, refused } = useProduct(i)
  const f = product?.features.find((x) => x.k === k)
  if (!product || !f) {
    return (
      <>
        <Breadcrumb trail={[epicName(i)]} />
        {refused && <p data-product-error className="m-0 text-sm text-intent-danger">{refused}</p>}
        {(product || !isListEpic(i)) && <Empty>{epicName(i)} has no feature {k}.</Empty>}
      </>
    )
  }
  const s = featureState(f, product.next, i.id, board, sessions)
  const idea = board.ideas.find((x) => x.id === f.idea)
  const specs = idea ? ideaSpecs(board, idea) : []
  const drafting = i.status === 'drafting'
  return (
    <>
      <Breadcrumb trail={[epicName(i), f.heading]} />
      <article data-feature-page={f.k} data-state={s.state} className="flex flex-col gap-5">
        <header>
          <h2 className="m-0 text-2xl font-semibold">{f.heading}</h2>
          <p className="mt-1 mb-0 text-sm text-content-muted">Feature {f.k} of {product.features.length} · {i.target} · <Status s={s} /></p>
        </header>
        <div className="md text-base leading-relaxed [&_code]:text-sm" dangerouslySetInnerHTML={{ __html: md(f.text) }} />
        {specs.length > 0 && (
          <section className="text-sm">
            <h3 className="mt-0 mb-1 text-base font-semibold">Specs</h3>
            {specs.map((x) => <SpecLine key={x.id} s={x} title />)}
          </section>
        )}
        {drafting && s.state === 'next' && <div className="max-w-xs"><RepoActions idea={i.id} dismiss={false} /></div>}
        {drafting && (s.state === 'next' || s.state === 'not started') && <FeatureEdit epic={i.id} f={f} />}
      </article>
    </>
  )
}

export function Epics() {
  const { feature } = useUi()
  const { board, boardReadAt } = useData()
  if (!feature) return <EpicsTable />
  const i = board.ideas.find((x) => x.id === feature.epic)
  return (
    <main id="epics" className="mx-auto flex w-full max-w-6xl flex-col gap-4 p-4">
      {i ? <FeaturePage key={`${i.id}/${feature.k}`} i={i} k={feature.k} />
        : boardReadAt > 0 && <><Breadcrumb trail={[feature.epic]} /><Empty>{feature.epic} is not on the board. Clear removes a finished epic.</Empty></>}
    </main>
  )
}
