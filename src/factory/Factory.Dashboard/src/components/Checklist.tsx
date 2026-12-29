// The Checklist tab (spec 44; contract, "The checklist"): what the deep review never skips, and what the evaluations want
// changed. Each change is one `factory checklist` command; a form keeps what was typed until the command took it.
import { useState } from 'react'
import type { ReactNode } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useData } from '@/app/data'
import { useUi } from '@/app/ui'
import { api, getJson } from '@/lib/api'
import { leaf } from '@/lib/board'
import { cn } from '@/lib/cn'
import type { Result } from '@/lib/types'
import { Button } from './ui/button'
import { control } from './ui/control'
import { VIEW_POLL_MS } from './Evals'

type Item = { name: string; lookFor: string; app?: string | null; on: boolean; by?: string | null; reason?: string | null; standard: boolean }
type Proposal = { id: string; change: string; name: string; lookFor?: string | null; reason: string; by: string }
type List = { items: Item[]; proposals: Proposal[] }

const KEY = ['checklist']
/** A failed read throws, so the query keeps the list it had: an empty one would take an open form away with its row. */
const readList = async () => {
  const list = await getJson<List>('/api/checklist')
  if (!list) throw new Error('the checklist cannot be read')
  return list
}

/** The evaluations' rewords and removals that wait on the human, for the menu item. */
export function useChecklistWaiting(): number {
  return useQuery({ queryKey: KEY, queryFn: readList, refetchInterval: 30_000 }).data?.proposals.length ?? 0
}

/** One change, then the list as the command left it. */
function useChange() {
  const qc = useQueryClient()
  return async (body: Record<string, string>): Promise<Result> => {
    const res = await api('POST', '/api/checklist', body)
    await qc.invalidateQueries({ queryKey: KEY })
    return res
  }
}

/** The same for a button or a switch: a refusal is a toast, and it cannot be pressed twice. */
function useAct() {
  const change = useChange()
  const { toast } = useUi()
  const [busy, setBusy] = useState(false)
  const act = async (body: Record<string, string>) => {
    setBusy(true)
    const res = await change(body)
    setBusy(false)
    if (!res.ok) toast(res.message, true)
  }
  return { busy, act }
}

const Why = ({ by, children }: { by?: string | null; children: ReactNode }) => (
  <span><b className="font-semibold text-content">{by === 'human' ? 'You' : by}:</b> {children}</span>
)
const Name = ({ children }: { children: ReactNode }) => <span className="font-mono text-[12.5px] font-semibold">{children}</span>

function ProposalCard({ p, was }: { p: Proposal; was?: string }) {
  const { busy, act } = useAct()
  return (
    <div data-proposal={p.id} className="mb-2 flex flex-wrap items-center gap-x-4 gap-y-2 rounded-surface border border-border-subtle bg-surface-raised px-3.5 py-3">
      <div className="min-w-60 flex-1">
        <div>{p.change === 'reword' ? 'Reword' : 'Remove'} <Name>{p.name}</Name></div>
        {was && <div className="text-content-muted line-through">{was}</div>}
        {p.lookFor && <div>{p.lookFor}</div>}
        <div className="text-[13px] text-content-muted"><Why by={p.by}>{p.reason}</Why></div>
      </div>
      <div className="flex gap-1.5">
        <Button data-accept disabled={busy} onClick={() => act({ action: 'accept', id: p.id })}>Accept</Button>
        <Button data-reject variant="secondary" disabled={busy} onClick={() => act({ action: 'reject', id: p.id })}>Reject</Button>
      </div>
    </div>
  )
}

/** Adds an item, or rewords `item`. It closes only when the command took it. */
function ItemForm({ item, apps, onClose }: { item?: Item; apps?: string[]; onClose: () => void }) {
  const change = useChange()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const save = async (form: HTMLFormElement) => {
    const f = new FormData(form)
    const text = (k: string) => String(f.get(k) ?? '').trim()
    setBusy(true)
    const res = await change(item
      ? { action: 'reword', name: item.name, text: text('text'), reason: text('reason') }
      : { action: 'add', name: text('name'), text: text('text'), app: text('app'), reason: text('reason') })
    setBusy(false)
    if (res.ok) onClose()
    else setError(res.message.replace(/^checklist refused: /, ''))
  }
  const label = 'grid gap-1 text-[12.5px] text-content-muted'
  return (
    <form data-add-form={item ? undefined : ''} data-edit-form={item ? '' : undefined}
      className="grid gap-2.5 rounded-surface border border-brand bg-surface-raised p-3.5"
      onSubmit={(e) => { e.preventDefault(); void save(e.currentTarget) }}
      onKeyDown={(e) => { if (e.key === 'Escape' && !busy) onClose() }}>
      {/* Read-only while it saves: what is typed then would be lost when the form closes. */}
      <fieldset disabled={busy} className="contents">
        {item ? <Name>{item.name}</Name> : (
          <div className="grid gap-2.5 sm:grid-cols-2">
            <label className={label}>Name<input autoFocus required name="name" className={control} placeholder="time-zone" autoComplete="off" /></label>
            <label className={label}>For
              <select name="app" className={control}>
                <option value="">Every app</option>
                {apps?.map((a) => <option key={a} value={a}>{a}</option>)}
              </select>
            </label>
          </div>
        )}
        <label className={label}>What to look for, in one line
          <input autoFocus={!!item} required name="text" maxLength={300} className={control} defaultValue={item?.lookFor} autoComplete="off" />
        </label>
        <label className={label}>Why (optional)<input name="reason" className={control} defaultValue={item?.reason ?? ''} autoComplete="off" /></label>
        {error && <div role="alert" className="text-[13px] text-intent-danger">{error}</div>}
        <div className="flex gap-2">
          <Button type="submit" loading={busy}>{item ? 'Save' : 'Add item'}</Button>
          <Button type="button" variant="secondary" onClick={onClose}>Cancel</Button>
        </div>
      </fieldset>
    </form>
  )
}

function ItemRow({ i }: { i: Item }) {
  const { busy, act } = useAct()
  const [editing, setEditing] = useState(false)
  const [edited, setEdited] = useState(false)
  const line = 'border-t border-border-subtle first:border-t-0'
  if (editing) return <div data-item={i.name} className={cn(line, 'p-2.5')}><ItemForm item={i} onClose={() => { setEditing(false); setEdited(true) }} /></div>
  return (
    <div data-item={i.name} className={cn(line, 'grid grid-cols-[34px_1fr] items-start gap-x-3 gap-y-1 px-3.5 py-2.5 md:grid-cols-[34px_170px_1fr_auto]', !i.on && 'text-content-disabled')}>
      <input type="checkbox" role="switch" aria-label={i.name} checked={i.on} disabled={busy} onChange={(e) => act({ action: e.target.checked ? 'on' : 'off', name: i.name })}
        className={cn('relative h-5 w-[34px] cursor-pointer appearance-none rounded-pill bg-border-strong transition-colors duration-[var(--motion-fast)] checked:bg-brand disabled:cursor-wait',
          'after:absolute after:top-[3px] after:left-[3px] after:size-3.5 after:rounded-pill after:bg-surface-raised after:transition-transform after:duration-[var(--motion-fast)] checked:after:translate-x-3.5',
          'focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus-ring')} />
      <Name>{i.name}</Name>
      <div className="col-start-2 md:col-start-3">
        {i.lookFor}
        {(i.app || i.reason) && (
          <div className="mt-1 text-[13px] text-content-muted">
            {i.app && <span className="chip mr-1.5" title={i.app}>only {leaf(i.app)}</span>}
            {i.reason && <Why by={i.by}>{i.reason}</Why>}
          </div>
        )}
      </div>
      <div className="col-start-2 -ml-2.5 flex md:col-start-4 md:row-start-1 md:ml-0">
        {/* Back where the keyboard was, once its form closed. */}
        <Button data-edit size="sm" variant="ghost" autoFocus={edited} aria-label={`Edit ${i.name}`} onClick={() => setEditing(true)}>Edit</Button>
        {!i.standard && <Button data-remove size="sm" variant="ghost" disabled={busy} aria-label={`Remove ${i.name}`} onClick={() => act({ action: 'remove', name: i.name })}>Remove</Button>}
      </div>
    </div>
  )
}

export function Checklist() {
  const { board } = useData()
  const { data, isError } = useQuery({ queryKey: KEY, queryFn: readList, refetchInterval: VIEW_POLL_MS })
  const { items, proposals } = data ?? { items: [], proposals: [] }
  const [chosen, setApp] = useState('')
  const [adding, setAdding] = useState(false)
  const own = [...new Set(items.flatMap((i) => i.app ?? []))].sort()
  const targets = [...new Set([...own, ...board.jobs.flatMap((j) => j.target ?? [])])].sort()
  // The last item of the app that was chosen may have gone, and its option with it.
  const app = own.includes(chosen) ? chosen : ''
  const lead = 'text-content-muted'
  if (isError && !data) return (
    <main id="checklist" className="mx-auto max-w-[1080px] px-4 py-5">
      <p role="alert">The checklist cannot be read. <span className={lead}>Run <code>factory checklist</code> to see why; this page tries again by itself.</span></p>
    </main>
  )
  return (
    <main id="checklist" className="mx-auto grid max-w-[1080px] gap-6 px-4 py-5">
      {proposals.length > 0 && (
        <section data-waiting>
          <h2 className="text-[15px] font-semibold">Waiting for you</h2>
          <p className={cn(lead, 'mb-3')}>Evaluations add items by themselves. Changing or removing one is yours to decide.</p>
          {proposals.map((p) => <ProposalCard key={p.id} p={p} was={items.find((i) => i.name === p.name)?.lookFor} />)}
        </section>
      )}
      <section>
        <div className="mb-2.5 flex flex-wrap items-end justify-between gap-2.5">
          <div>
            <h2 className="text-[15px] font-semibold">What the deep review never skips</h2>
            <p className={lead}>It still looks for anything else. Items that are off are left out of the next job's review.</p>
          </div>
          <div className="flex gap-2">
            <select data-filter aria-label="Show items for" className={cn(control, 'w-auto')} value={app} onChange={(e) => setApp(e.target.value)}>
              <option value="">All items</option>
              {own.map((a) => <option key={a} value={a}>For {leaf(a)}</option>)}
            </select>
            <Button data-add className="shrink-0 whitespace-nowrap" disabled={adding} onClick={() => setAdding(true)}>Add item</Button>
          </div>
        </div>
        {adding && <div className="mb-2.5"><ItemForm apps={targets} onClose={() => setAdding(false)} /></div>}
        <div className="overflow-hidden rounded-surface border border-border-subtle bg-surface-raised">
          {items.filter((i) => !app || !i.app || i.app === app).map((i) => <ItemRow key={i.name} i={i} />)}
        </div>
      </section>
    </main>
  )
}
