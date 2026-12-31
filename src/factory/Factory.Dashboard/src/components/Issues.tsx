// The Issues tab (spec 46; contract, "Issues"). Each change is one `factory issue` command; a form keeps what was typed until the command took it.
import { useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { keys, useConfig, useData } from '@/app/data'
import { useUi } from '@/app/ui'
import { getJson } from '@/lib/api'
import { leaf } from '@/lib/board'
import { FLAG_MEANS } from '@/lib/flags'
import { cn } from '@/lib/cn'
import type { EvalEntry } from '@/lib/evals'
import { changeIssue, fixPrompt, issuesQuery, mine, openCount, reason, sections, TABS, tabOf, type Issue, type Tab } from '@/lib/issues'
import type { Result } from '@/lib/types'
import { VIEW_POLL_MS } from './Evals'
import { IssueKind } from './IssueKind'
import { Button } from './ui/button'
import { control } from './ui/control'

const KIND: Record<Issue['kind'], string> = { template: 'Template', factory: 'Factory', app: 'App', outside: 'Outside', unsure: 'Not sure' }
const card = 'rounded-surface border border-border-subtle bg-surface-sunken p-3.5'

/** For the menu item, on every page. */
export function useOpenIssues(): number {
  return openCount(useQuery({ ...issuesQuery, refetchInterval: 30_000 }).data ?? [])
}

/** One change at a time, then the list as the command left it. */
function useChange() {
  const qc = useQueryClient()
  const [busy, setBusy] = useState(false)
  const change = async (body: Record<string, string>): Promise<Result> => {
    setBusy(true)
    const res = await changeIssue(body)
    // The board first: an approved fix has a new job, which the list must not name before the board has it.
    await qc.invalidateQueries({ queryKey: keys.board })
    await qc.invalidateQueries({ queryKey: issuesQuery.queryKey })
    setBusy(false)
    return res
  }
  return { busy, change }
}

function AddIssue({ list, onClose, onAdded }: { list: Issue[]; onClose: () => void; onAdded: (id: string) => void }) {
  const { board } = useData()
  const { config } = useConfig()
  const { busy, change } = useChange()
  const [kind, setKind] = useState('app')
  const [error, setError] = useState('')
  // From the evaluations too: Clear takes a merged job off the board, and its app is still there.
  const evals = useQuery({ queryKey: ['evals'], queryFn: async () => (await getJson<EvalEntry[]>('/api/evals')) ?? [] }).data ?? []
  const targets = [...board.jobs.map((j) => j.target), ...evals.map((e) => e.target), ...list.map((i) => i.app)]
  const apps = [...new Set(targets)].filter((a): a is string => !!a && a !== config.templatesRepo).sort()
  const save = async (form: HTMLFormElement) => {
    const f = new FormData(form)
    const text = (k: string) => String(f.get(k) ?? '').trim()
    if (!text('text')) { setError('Say what is wrong.'); return }
    if (kind === 'app' && !text('app')) { setError('Pick the app you saw it in.'); return }
    const res = await change({ action: 'add', kind, text: text('text'), app: text('app'), job: text('job') })
    if (res.ok) onAdded(res.message.trim())
    else setError(reason(res.message))
  }
  const label = 'grid content-start gap-1 text-[12.5px] text-content-muted'
  return (
    <form data-add-issue noValidate className="grid gap-2.5 rounded-surface border border-brand bg-surface-raised p-3.5"
      onSubmit={(e) => { e.preventDefault(); if (!busy) void save(e.currentTarget) }} onKeyDown={(e) => {
        // Only an empty one: what was written is lost with it, and Cancel is there.
        if (e.key === 'Escape' && !busy && !String(new FormData(e.currentTarget).get('text')).trim()) onClose()
      }}>
      <fieldset disabled={busy} className="contents">
        <label className={label}>What is wrong?<textarea autoFocus name="text" rows={4} className={control} placeholder="What you did, what you saw, and what you expected" /></label>
        <div className="grid gap-2.5 sm:grid-cols-2">
          <label className={label}>What is it?<IssueKind value={kind} onChange={(e) => setKind(e.target.value)} /></label>
          {kind === 'app' ? (
            <label className={label}>Which app?
              <select name="app" className={control}><option value="">Pick the app</option>{apps.map((a) => <option key={a} value={a}>{a}</option>)}</select>
            </label>
          ) : <label className={label}>Job, if you know it<input name="job" className={control} placeholder="J-070" autoComplete="off" /></label>}
        </div>
        {error && <div role="alert" className="text-[13px] text-intent-danger">{error}</div>}
        <p className="text-[13px] text-content-muted">For anything already merged. If the job is still in Ready for review, it is a bug: send it back with <b>Rework</b> on its card.</p>
        <div className="flex gap-2">
          <Button type="submit" loading={busy}>Add issue</Button>
          <Button type="button" variant="secondary" onClick={onClose}>Cancel</Button>
        </div>
      </fieldset>
    </form>
  )
}

/** One line for the person to fill in. It closes only when the command took it, or on Esc when that only closes it. */
function Line({ label, send, choices, onSend, onCancel, cancel }:
  { label: string; send: string; choices?: Issue[]; onSend: (text: string) => Promise<Result>; onCancel: () => void; cancel?: string }) {
  const [text, setText] = useState(choices?.[0]?.id ?? '')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const go = async () => {
    if (!text.trim() || busy) return
    setBusy(true)
    const res = await onSend(text.trim())
    setBusy(false)
    if (!res.ok) setError(reason(res.message))
  }
  return (
    <form className="grid gap-1.5" onSubmit={(e) => { e.preventDefault(); void go() }} onKeyDown={(e) => { if (e.key === 'Escape' && !busy && !cancel) onCancel() }}>
      <div className="flex flex-wrap gap-2">
        {choices ? (
          <select autoFocus aria-label={label} disabled={busy} className={cn(control, 'min-w-60 flex-1')} value={text} onChange={(e) => setText(e.target.value)}>
            {choices.map((c) => <option key={c.id} value={c.id}>{c.id}: {c.title}</option>)}
          </select>
        ) : <input autoFocus aria-label={label} placeholder={label} readOnly={busy} className={cn(control, 'min-w-60 flex-1')} value={text} onChange={(e) => setText(e.target.value)} autoComplete="off" />}
        <Button data-send type="button" loading={busy} onClick={go}>{send}</Button>
        <Button type="button" variant="secondary" disabled={busy} onClick={onCancel}>{cancel ?? 'Cancel'}</Button>
      </div>
      {error && <div role="alert" className="text-[13px] text-intent-danger">{error}</div>}
    </form>
  )
}

const FORMS = {
  say: { label: 'What should be different?', send: 'Send', field: 'text' },
  fixed: { label: 'What fixed it? A PR or a few words', send: 'Mark fixed', field: 'text' },
  dismiss: { label: 'Why is this not a problem to fix?', send: 'Dismiss', field: 'reason' },
  join: { label: 'Same as', send: 'Join them', field: 'into' },
} as const

/** A proposal with nothing to change. Only the person's click closes the issue. */
const CLOSE = { fixed: 'Looks fixed already', dismissed: 'Not a problem to fix' } as const

type InList = { list: Issue[]; onTab: (t: Tab) => void; onOpen: (id: string) => void; onClosing: (id: string | null) => void }

/** While a job builds the fix, only the job's end closes the issue: its merge, or a discard, which opens it again. */
function Fixing({ i }: { i: Issue }) {
  const { board } = useData()
  const { openModal, move } = useUi()
  const [busy, setBusy] = useState(false)
  const j = board.jobs.find((b) => b.id === i.job)
  // Cleared, or the board could not be read: either way nothing more is known here.
  if (!j) return <p className="text-content-muted">{i.job} is not on the board. If it was cleared, this one is closed or opened again shortly.</p>
  if (j.stage === 'done' || j.stage === 'discarded') return <p className="text-content-muted">{j.id} was {j.stage === 'done' ? 'merged' : 'discarded'}. This one follows in a moment.</p>
  const ended = j.stage === 'blocked' || j.stage === 'ready'
  // A job stops in Ready too, with a flag that says why.
  const stopped = j.stage === 'blocked' || (ended && !!j.flag)
  const abort = async () => { setBusy(true); await move(j.id, 'discarded'); setBusy(false) }
  return (
    <div className="grid gap-3">
      <p>{stopped ? `${j.id} stopped: ${FLAG_MEANS[j.flag?.reason ?? ''] ?? 'open it to see why.'}`
        : `${j.id} is ${j.stage === 'ready' ? 'ready for review' : j.stage === 'approved' ? 'in the build queue' : 'building it'}. Its merge marks this one fixed.`}</p>
      {stopped && j.flag?.detail && <p className="break-words whitespace-pre-line text-content-muted">{j.flag.detail}</p>}
      <div className="flex flex-wrap gap-2">
        <Button data-do="job" onClick={() => openModal('job', j.id)}>Open {j.id}</Button>
        {ended && <Button data-do="abort" variant="danger" loading={busy} title={`Discards ${j.id}, its branch and its PR, and opens this one again`}
          onClick={() => void abort()}>Abort fix</Button>}
      </div>
    </div>
  )
}

function Actions({ i, list, onTab, onOpen, onClosing }: { i: Issue } & InList) {
  const { busy, change } = useChange()
  const { toast } = useUi()
  const [form, setForm] = useState<keyof typeof FORMS | null>(null)
  const act = async (action: string, done: (message: string) => void) => {
    const res = await change({ action, id: i.id })
    if (res.ok) done(res.message.trim())
    else toast(reason(res.message), true)
  }
  const copy = async () => {
    try { await navigator.clipboard.writeText(fixPrompt(i)); toast('Prompt copied. Paste it into Claude Code; its PR closes this one when it merges.') } catch { toast('Copy failed', true) }
  }
  const button = (name: string, text: string, onClick: () => void, variant: 'primary' | 'secondary' | 'ghost' = 'secondary') =>
    <Button data-do={name} variant={variant} disabled={busy} onClick={onClick}>{text}</Button>
  const notNow = () => act('reject', () => toast('Back on the open list. Nothing was changed.'))
  if (i.status === 'asking') return <Line label="Your answer" send="Send" cancel="Not now" onCancel={() => void notNow()} onSend={(text) => change({ action: 'say', id: i.id, text })} />
  const others = list.filter((o) => o.id !== i.id && o.kind === i.kind && o.app === i.app && !['fixed', 'dismissed'].includes(o.status))
  if (form) {
    const f = FORMS[form]
    return <Line key={form} label={f.label} send={f.send} choices={form === 'join' ? others : undefined} onCancel={() => setForm(null)} onSend={async (text) => {
      if (form === 'fixed' || form === 'dismiss') onClosing(i.id)
      const res = await change({ action: form, id: i.id, [f.field]: text })
      if (!res.ok) onClosing(null)
      if (res.ok) { setForm(null); if (form === 'join') onOpen(text) }
      return res
    }} />
  }
  if (i.status === 'fixed' || i.status === 'dismissed') return <div>{button('reopen', 'Reopen', () => act('reopen', () => onTab('open')))}</div>
  const prompt = button('copy', 'Copy fix prompt', copy, i.status === 'proposed' ? 'primary' : 'secondary')
  // No job may change the factory, which judges every job.
  const person = !!i.proposal?.person || i.kind === 'factory'
  const close = i.status === 'proposed' ? i.proposal?.close : null
  const accept = async () => {
    const words = i.proposal!.fix
    onClosing(i.id)
    const res = await change(close === 'fixed' ? { action: 'fixed', id: i.id, text: words } : { action: 'dismiss', id: i.id, reason: words })
    if (!res.ok) { onClosing(null); toast(reason(res.message), true) }
  }
  return (
    <div className="flex flex-wrap gap-2">
      {i.status === 'proposed' && <>
        {close ? button('accept', close === 'fixed' ? 'Mark fixed' : 'Dismiss', accept, 'primary') : person ? prompt : button('approve', 'Approve fix', () => act('approve', (job) => { toast(`Approved: ${job} is in the build queue. Its merge marks this one fixed.`); onTab('fixing') }), 'primary')}
        {button('say', 'Ask for changes', () => setForm('say'))}
        {button('reject', 'Not now', notNow, 'ghost')}
      </>}
      {i.status === 'open' && i.kind !== 'outside'
        && button('propose', 'Propose a fix', () => act('propose', () => toast('Writing a proposal. Nothing is changed until you approve it.')), 'primary')}
      {i.status === 'open' && i.kind === 'factory' && prompt}
      {(i.status !== 'proposed' || (person && !close)) && button('fixed', 'Mark fixed', () => setForm('fixed'))}
      {i.status !== 'proposed' && button('dismiss', 'Dismiss', () => setForm('dismiss'))}
      {i.status === 'open' && others.length > 0 && button('join', 'Same as another…', () => setForm('join'), 'ghost')}
    </div>
  )
}

const Fact = ({ label, children }: { label: string; children: ReactNode }) => (
  <><dt className="text-content-muted">{label}</dt><dd className="min-w-0 break-words whitespace-pre-line">{children}</dd></>
)
/** A PR reads as a link; words stay words. */
const By = ({ text }: { text: string }) => (/^https:\/\/\S+$/.test(text)
  ? <a href={text} target="_blank" rel="noopener noreferrer">{text.replace(/^https:\/\/github\.com\//, '')}</a> : <>{text}</>)

function Body({ i, ...rest }: { i: Issue } & InList) {
  return (
    <div className="grid gap-3 px-3.5 pb-3.5 pl-9">
      <dl className="grid gap-x-4 gap-y-1.5 sm:grid-cols-[130px_1fr]">
        <Fact label="What happens">{i.what}</Fact>
        {i.serious && <Fact label="Serious because">{i.serious}</Fact>}
        <Fact label="Cause">{i.cause || (i.kind === 'outside' ? 'Not known yet.' : 'Not known yet. Propose a fix finds it.')}</Fact>
        {i.belongs && <Fact label="Fix belongs in">{i.belongs}</Fact>}
        {i.from && <Fact label="Brought in by">{i.from}</Fact>}
        {i.also && <Fact label="Other apps">It came from the templates, so {i.also} was added for them.</Fact>}
        {i.jobs.length > 0 && <Fact label="Seen in">{i.jobs.map((j) => <div key={j.job}><b>{j.job}</b> {j.note}</div>)}</Fact>}
        {i.fix && <Fact label={i.status === 'dismissed' ? 'Dismissed' : 'Fixed by'}><By text={i.fix} /></Fact>}
        {i.status === 'open' && i.try?.detail && <Fact label="Last proposal"><span className="text-intent-danger">Not written: {i.try.detail}</span></Fact>}
      </dl>
      {i.status === 'writing' && (
        <p className="text-content-muted">
          {i.try?.running ? 'Finding the cause and writing a short proposal.' : 'A proposal is written once no approved job is waiting.'} You can leave this page.
        </p>
      )}
      {i.status === 'asking' && <div className={card}><b>I could not find the cause</b><p className="whitespace-pre-line">{i.ask}</p></div>}
      {i.status === 'proposed' && i.proposal && (
        <div data-proposal className={card}>
          <b>{i.proposal.close ? CLOSE[i.proposal.close] : 'Proposed fix'}</b>
          <p>{i.proposal.fix}</p>
          {i.proposal.shows && <p className="mt-2 whitespace-pre-line text-content-muted">{i.proposal.shows}</p>}
          {i.proposal.changes.length > 0 && <ul className="my-2 list-disc pl-5">{i.proposal.changes.map((c, n) => <li key={n}>{c}</li>)}</ul>}
          {!!i.proposal.unchecked?.length && (
            <div data-unchecked className="my-2">
              <b>Not checked</b>
              <ul className="list-disc pl-5">{i.proposal.unchecked.map((c, n) => <li key={n}>{c}</li>)}</ul>
            </div>
          )}
          {i.proposal.cost && <p className="my-2"><b className="block">Hosting cost</b>{i.proposal.cost}</p>}
          {!i.proposal.close && (i.proposal.person ? <p>No job can make this one: {i.proposal.person}</p>
            : i.kind === 'factory' && <p>No job may change the factory: copy the prompt into Claude Code, and its PR closes this one.</p>)}
          <p className="text-[13px] text-content-muted">{i.proposal.size}</p>
        </div>
      )}
      {i.status === 'fixing' ? <Fixing i={i} /> : i.status !== 'writing' && <Actions i={i} {...rest} />}
    </div>
  )
}

function Row({ i, open, hidden, onToggle, ...rest }: { i: Issue; open: boolean; hidden: boolean; onToggle: () => void } & InList) {
  const n = i.jobs.length
  const doing = { writing: 'Writing a proposal…', asking: 'Needs an answer', proposed: 'Fix proposed', fixing: 'Being fixed' }[i.status as string]
  return (
    <div data-issue={i.id} hidden={hidden} className="border-t border-border-subtle first:border-t-0">
      <button type="button" data-toggle aria-expanded={open} onClick={onToggle}
        className={cn('grid w-full cursor-pointer grid-cols-[14px_1fr_auto] items-baseline gap-x-2.5 gap-y-1 px-3.5 py-2.5 text-left hover:bg-surface-sunken',
          'focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-focus-ring')}>
        <span aria-hidden className={cn('text-content-muted transition-transform duration-[var(--motion-fast)]', open && 'rotate-90')}>›</span>
        <span className="min-w-0 font-medium break-words">{i.title}</span>
        <span className="text-[13px] whitespace-nowrap text-content-muted">{n > 0 && `${n} job${n > 1 ? 's' : ''}`}</span>
        <span className="col-start-2 col-end-4 flex min-w-0 flex-wrap items-center gap-x-2 gap-y-1 text-[13px] text-content-muted">
          <span>{i.id}</span><span className="chip">{KIND[i.kind]}</span>
          {i.app && <b className="font-semibold" title={i.app}>{leaf(i.app)}</b>}
          {mine(i) && <span>reported by you</span>}
          {doing && <span className="chip running">{doing}</span>}
          {i.status === 'fixing' && <span>{i.job}</span>}
          {i.status === 'fixed' && <span className="chip PASS">Fixed</span>}
          {i.status === 'open' && n > 0 && !mine(i) && <span>last seen in {i.jobs[n - 1].job}</span>}
          {i.again && <span className="chip CHANGES">Came back</span>}
        </span>
      </button>
      {open && <Body i={i} {...rest} />}
    </div>
  )
}

/** Whether every word is somewhere in what the issue shows, or in an id that was joined into it. */
function matches(i: Issue, words: string[]): boolean {
  const p = i.proposal
  const text = [i.id, i.title, i.what, i.cause, i.belongs, i.app, i.from, i.also, i.job, i.fix, i.ask, i.serious, i.try?.detail, p?.fix, p?.shows, p?.person, p?.cost,
    ...(p?.changes ?? []), ...(p?.unchecked ?? []), ...(i.was ?? []).map((w) => w.id), ...i.jobs.flatMap((j) => [j.job, j.note])]
    .join('\n').toLowerCase()
  return words.every((w) => text.includes(w))
}

export function Issues() {
  const { issue: shown, setIssue, toast } = useUi()
  const { data, isError } = useQuery({ ...issuesQuery, refetchInterval: VIEW_POLL_MS })
  const all = data ?? []
  const [picked, setTab] = useState<Tab | null>(null)
  const at = all.find((i) => i.id === shown)
  const [filter, setFilter] = useState({ kind: '', text: '' })
  const latest = useRef(filter)
  const narrow = (f: typeof filter) => { latest.current = f; setFilter(f) }
  const [closing, setClosing] = useState<string | null>(null)
  const [adding, setAdding] = useState(false)
  if (isError && !data) return (
    <main id="issues" className="mx-auto max-w-[1080px] px-4 py-5">
      <p role="alert">The issues cannot be read. <span className="text-content-muted">Run <code>factory issue</code> to see why; this page tries again by itself.</span></p>
    </main>
  )
  const { kind, text } = filter
  const words = text.toLowerCase().split(/\s+/).filter(Boolean)
  const found = all.filter((i) => (!kind || i.kind === kind) && matches(i, words))
  const hidden = (i: Issue) => !found.includes(i)
  // The page follows the unfolded one to where a change moved it, or it would seem to vanish. One the person closed here is
  // done with: they stay in the list they are working down.
  const to = at && !hidden(at) ? tabOf(at) : null
  const closed = (to === 'fixed' || to === 'dismissed') && at?.id === closing && picked !== null
  if (to && to !== picked && !closed) setTab(to)
  const tab = picked ?? (at ? tabOf(at) : 'open')
  // The unfolded one stays, out of sight: what was typed in its form is still there when the filter is cleared.
  const list = all.filter((i) => tabOf(i) === tab && (!hidden(i) || i.id === shown)).sort((a, b) => b.jobs.length - a.jobs.length)
  // The filter would hide where an action leads. One typed while its command ran is the person's next step, and stays.
  const go = (t: Tab) => {
    setClosing(null)
    if (latest.current !== filter) return
    setTab(t)
    narrow({ kind: '', text: '' })
  }
  const onOpen = (id: string) => { go(tabOf(all.find((i) => i.id === id)!)); setIssue(id) }
  const rows = (items: Issue[]) => (
    <div hidden={items.every(hidden)} className="overflow-hidden rounded-surface border border-border-subtle bg-surface-raised">
      {items.map((i) => (
        <Row key={i.id} i={i} hidden={hidden(i)} list={all} open={shown === i.id} onToggle={() => { setTab(tab); setIssue(shown === i.id ? null : i.id) }} onTab={go} onOpen={onOpen} onClosing={setClosing} />
      ))}
    </div>
  )
  return (
    <main id="issues" className="mx-auto grid max-w-[1080px] gap-6 px-4 py-5">
      <div className="grid gap-3">
        <div className="flex flex-wrap items-center gap-2">
          <div className="min-w-56 flex-1">
            <input data-filter type="search" aria-label="Filter issues" placeholder="Filter: ISS-34, J-073 or words" className={control} value={text} onChange={(e) => narrow({ kind, text: e.target.value })} />
          </div>
          <div>
            <select data-kind-filter aria-label="Kind" className={control} value={kind} onChange={(e) => narrow({ text, kind: e.target.value })}>
              <option value="">Every kind</option>
              {Object.entries(KIND).map(([k, label]) => <option key={k} value={k}>{label}</option>)}
            </select>
          </div>
          <Button data-add className="shrink-0 whitespace-nowrap" disabled={adding} onClick={() => setAdding(true)}>Add issue</Button>
        </div>
        <div role="group" aria-label="Status" className="flex flex-wrap gap-1">
          {(Object.keys(TABS) as Tab[]).map((t) => (
            <button key={t} type="button" data-status={t} aria-pressed={tab === t} onClick={() => { setTab(t); setIssue(null) }}
              className={cn('cursor-pointer rounded-control border px-3 py-1.5 text-sm focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus-ring',
                tab === t ? 'border-brand bg-brand-subtle text-content' : 'border-border-subtle bg-surface-raised text-content-muted hover:text-content')}>
              {TABS[t]} {found.filter((i) => tabOf(i) === t).length}
            </button>
          ))}
        </div>
      </div>
      {adding && <AddIssue list={all} onClose={() => setAdding(false)} onAdded={(id) => { setAdding(false); go('open'); setIssue(id); toast('Added') }} />}
      {tab === 'open' ? sections(list).map((g) => (
        <section key={g.title} hidden={g.items.every(hidden)}>
          <h2 className="text-[15px] font-semibold">{g.title}</h2>
          <p className="mb-2.5 text-content-muted">{g.lead}</p>
          {rows(g.items)}
        </section>
      )) : list.length > 0 && rows(list)}
      {data && list.every(hidden) && (
        <p className="text-content-muted">{tab === 'open' && !kind && !words.length ? 'No open issues. What evaluations find shows here when it is serious or on its third job; Add issue adds what you saw.' : 'Nothing here.'}</p>
      )}
    </main>
  )
}
