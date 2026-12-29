import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { POLL_MS, useData } from '@/app/data'
import { useMerging, useUi } from '@/app/ui'
import { Button } from '@/components/ui/button'
import { control } from '@/components/ui/control'
import { api, enc, getJson, getText } from '@/lib/api'
import { blockedFromDeploy, BUILDING, duration, passOf, preview, ROLES, usageLimited } from '@/lib/board'
import { cn } from '@/lib/cn'
import { FLAG_MEANS, resetTime } from '@/lib/flags'
import { md } from '@/lib/markdown'
import { type OpenNote, openNotes, withNotes } from '@/lib/notes'
import type { FactoryEvent, Job } from '@/lib/types'
import { Actions, Body, CloseButton, FlagBox, Head, Md, Pane, Split, SubMeta, Tabs, Title } from './Modal'
import { OutputPane } from './OutputPane'

const TABS = ['spec', 'artifacts', 'output', 'timeline']

/** The job's artifact paths (relative to jobs/<id>/), polled while it is open. */
function useFiles(id: string) {
  return useQuery({
    queryKey: ['files', id],
    queryFn: async () => (await getJson<string[]>(`/api/jobs/${enc(id)}/files`)) ?? [],
    refetchInterval: POLL_MS,
  }).data ?? []
}

export function JobModal({ id, focusRework }: { id: string; focusRework: boolean }) {
  const { board } = useData()
  const { setDirty } = useUi()
  const j = board.jobs.find((x) => x.id === id)
  const [tab, setTab] = useState(() => (j && BUILDING.includes(j.stage) ? 'output' : 'spec'))
  const [spec, setSpec] = useState<string | null>(null)
  const files = useFiles(id)
  useEffect(() => { getText(`/state/jobs/${id}/spec.md`).then((t) => setSpec((s) => (s === null ? t : s))) }, [id])
  const edit = (t: string) => { setDirty(true); setSpec(t) }

  if (!j) return <><Head><CloseButton /><p>{id} is not on the board.</p></Head><Tabs tabs={TABS} tab={tab} onTab={setTab} /><Body>{null}</Body></>
  return (
    <>
      <JobHead j={j} />
      <Tabs tabs={TABS} tab={tab} onTab={setTab} />
      <Split sideFirst
        main={
          <Pane>
            {tab === 'spec' && <SpecTab j={j} spec={spec} onEdit={edit} />}
            {tab === 'artifacts' && <ArtifactsTab j={j} files={files} />}
            {tab === 'output' && <OutputPane kind="job" id={id} files={files} />}
            {tab === 'timeline' && <Timeline j={j} />}
          </Pane>
        }
        side={<JobSide j={j} files={files} focusRework={focusRework} />} />
    </>
  )
}

/** What it is: its title, where it stands, and the idea it came from, which opens as its conversation (spec 40, U2). */
function JobHead({ j }: { j: Job }) {
  const { config } = useData()
  const { openModal } = useUi()
  return (
    <Head>
      <CloseButton />
      <Title>{j.title}</Title>
      <SubMeta>
        {j.id} · {j.stage} · round {j.round}{config.maxPasses && j.stage !== 'backlog' && ` · pass ${passOf(j)} of ${config.maxPasses}`}
        {j.target && <> · target <code>{j.target}</code></>}
        {j.pr?.url && <> · <a data-pr href={j.pr.url} target="_blank" rel="noopener" className="text-brand">PR #{j.pr.number}</a></>}
        {j.idea && <> · <button type="button" data-from-idea className="cursor-pointer text-brand hover:underline" onClick={() => openModal('idea', j.idea!)}>from the idea {j.idea}</button></>}
      </SubMeta>
    </Head>
  )
}

const VERDICT: Record<string, string> = { PASS: 'passed', CHANGES: 'asked for changes', pending: 'not in yet' }

/** The deep review (spec 44): it runs once, so its round is told when a later one is on. */
const deepText = (d: NonNullable<Job['deepReview']>) =>
  d.status === 'done' ? `${VERDICT[d.verdict ?? ''] ?? d.verdict} in round ${d.round}` : d.status === 'running' ? 'running' : `${d.status === 'skipped' ? 'skipped' : 'did not finish'}: ${d.detail}`

/** The reviews of the last round, the final checks, and what it cost. */
function Facts({ j }: { j: Job }) {
  const reviews = [...ROLES.map((r) => [r, j.reviews?.[r]] as const), ['sre', j.sre] as const].filter(([, v]) => v)
  const gate = j.gate ? Object.entries(j.gate).filter(([k]) => k !== 'at' && k !== 'sha').map(([k, v]) => `${k}=${v}`).join(' ') + (j.gate.sha ? ` · ${j.gate.sha.slice(0, 7)}` : '') : ''
  const cost = [j.costUsd != null && `$${Number(j.costUsd).toFixed(2)}`, duration(j.durationMs)].filter(Boolean).join(' · ')
  const h = 'mt-4 mb-1 text-sm font-semibold first:mt-0'
  return (
    <div className="text-[13px]">
      <h4 className={h}>Reviews</h4>
      {reviews.length ? reviews.map(([r, v]) => (
        <div key={r} data-review-fact={r}>{r}: <span className={cn(v === 'PASS' ? 'text-intent-success' : v === 'CHANGES' && 'text-intent-danger')}>{VERDICT[v!] ?? v}</span></div>
      )) : <div className="text-content-muted">None yet</div>}
      {j.deepReview && <div data-review-fact="deep">deep: {deepText(j.deepReview)}</div>}
      <h4 className={h}>Final checks</h4>
      {gate ? <div data-gate className="font-mono text-xs break-words">{gate}</div> : <div className="text-content-muted">Not run yet</div>}
      <h4 className={h}>Cost</h4>
      <div data-cost className={cn(!cost && 'text-content-muted')}>{cost || 'Nothing yet'}</div>
    </div>
  )
}

/** The last round's open Notes, for a job the human can send back (spec 43). */
function useOpenNotes(j: Job, files: string[]): OpenNote[] {
  const reviews = files.filter((f) => f.startsWith(`round-${j.round}/review-`) && f.endsWith('.md')).sort()
  return useQuery({
    queryKey: ['open-notes', j.id, ...reviews],
    enabled: reviews.length > 0 && (j.stage === 'ready' || j.stage === 'blocked'),
    queryFn: async () => (await Promise.all(reviews.map(async (f) => {
      const role = f.slice(f.indexOf('/review-') + '/review-'.length, -'.md'.length)
      return openNotes(await getText(`/state/jobs/${j.id}/${f}`)).map((text) => ({ role, text }))
    }))).flat(),
  }).data ?? []
}

/** The job's facts, and under them what the human can do, in a bar that stays in sight (spec 40, U4). */
function JobSide({ j, files, focusRework }: { j: Job; files: string[]; focusRework: boolean }) {
  const notes = useOpenNotes(j, files)
  const [unticked, setUnticked] = useState<ReadonlySet<string>>(new Set())
  const { moving, move, closeModal, toast, isDirty, refresh } = useUi()
  const merging = useMerging().has(j.id)
  const [now] = useState(() => Date.now())
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState<string | null>(null)
  const noteRef = useRef<HTMLTextAreaElement>(null)
  useEffect(() => { if (focusRework) setTimeout(() => noteRef.current?.focus(), 50) }, [focusRework])

  const flag = j.flag
  const shown = j.deploy?.status ? preview(j, now) : null
  const live = shown?.current ? shown : null
  const workbook = live?.live && j.deploy?.urls?.workbook
  const previewBtn = live?.opens && live.url && <>
    <a className="button" id="preview-btn" href={live.url} target="_blank" rel="noopener">{btn('Open preview')}</a>
    {workbook && <a className="button" id="observability-btn" href={workbook} target="_blank" rel="noopener">{btn('Open observability')}</a>}
  </>
  const prBtn = j.pr?.url && <a className="button" id="pr-btn" href={j.pr.url} target="_blank" rel="noopener">{btn(`Open PR #${j.pr.number}`)}</a>
  const m = j.merged

  // A write that takes a while: block a second click, and on success get out of the way so the card is seen moving.
  const run = async (what: string, act: () => Promise<boolean>) => {
    setBusy(what)
    if (await act()) closeModal(true); else setBusy(null)
  }
  const post = (what: 'resume' | 'redeploy', done: string) => run(what, async () => {
    const res = await api('POST', `/api/jobs/${enc(j.id)}/${what}`, {})
    toast(res.ok ? `${j.id}: ${done}` : res.message, !res.ok)
    await refresh()
    return res.ok
  })
  const approve = () => {
    if (isDirty()) { toast('Save the spec first', true); return }
    // factory approve takes seconds: close at once, and the card spins until it lands.
    closeModal(true)
    move(j.id, 'approved')
  }
  const rework = () => {
    if (!note.trim()) { toast('A rework needs a note', true); return }
    run('rework', () => move(j.id, 'approved', withNotes(note.trim(), notes.filter((n) => !unticked.has(key(n))))))
  }
  const copyPaths = async () => {
    try { await navigator.clipboard.writeText([...(m?.added ?? []), ...(m?.modified ?? [])].join('\n')); toast('Paths copied') } catch { toast('Copy failed', true) }
  }

  const discard = <Button id="discard-btn" variant="danger" disabled={moving.has(j.id) || merging} onClick={() => move(j.id, 'discarded')}>Discard</Button>
  const resume = usageLimited(j) && <Button id="resume-btn" disabled={busy === 'resume'} onClick={() => post('resume', 'resuming')}>Resume</Button>
  let actions = null
  if (j.stage === 'backlog') actions = moving.has(j.id)
    ? <><Button id="approve-btn" loading>Approving…</Button>{discard}</>
    : <><Button id="approve-btn" onClick={approve}>Approve</Button>{discard}</>
  if (j.stage === 'ready') actions = <>{resume}{previewBtn}{prBtn}<Button id="merge-btn" disabled={merging || busy === 'merge'} onClick={() => run('merge', () => move(j.id, 'done'))}>{merging || busy === 'merge' ? 'Merging…' : 'Merge (Done)'}</Button>{discard}</>
  if (j.stage === 'blocked') actions = <>{resume}{previewBtn}{prBtn}
    {!usageLimited(j) && blockedFromDeploy(j) && <Button id="redeploy-btn" disabled={busy === 'redeploy'} onClick={() => post('redeploy', 'retrying deploy')}>Retry deploy</Button>}{discard}</>

  const canRework = j.stage === 'ready' || j.stage === 'blocked'
  const bar = (actions || canRework) && (
    <div className="flex w-full flex-col gap-2">
      {actions && <Actions className="mt-0">{actions}</Actions>}
      {canRework && (
        <div className="rework">
          <textarea id="rework-note" ref={noteRef} rows={2} value={note} onChange={(e) => setNote(e.target.value)}
            placeholder="Rework: what should change? The note goes to the builder."
            className={cn(control, 'font-mono text-[12.5px]')} />
          <Actions><Button id="rework-btn" variant="secondary" disabled={merging || busy === 'rework' || !note.trim()} title={note.trim() ? undefined : 'Write what should change first'}
            onClick={rework}>{busy === 'rework' ? 'Reworking…' : 'Rework'}</Button></Actions>
        </div>
      )}
    </div>
  )

  return (
    <Pane bar={bar}>
      {flag && (
        <FlagBox data-flagbox>
          <b>{flag.reason}</b>{FLAG_MEANS[flag.reason] && `: ${FLAG_MEANS[flag.reason]}`}
          {flag.resetsAt && <div>The limit resets {resetTime(flag.resetsAt)}; the factory resumes it by itself two minutes later.</div>}
          {flag.why ? <Md html={md(flag.why)} /> : <div>{flag.detail}</div>}
        </FlagBox>
      )}
      {m && (
        <div className="merged mt-2 rounded-control bg-intent-success-subtle px-2.5 py-2 text-[12.5px]" data-merged>
          Merged into <code>{m.repo}</code> @ <code>{m.sha.slice(0, 7)}</code>
          {m.pr && <> by <a href={m.pr} target="_blank" rel="noopener" className="underline">pull request</a></>}{' '}
          <Button id="copy-paths" variant="secondary" size="sm" onClick={copyPaths}>Copy paths</Button>
          <ul className="mt-1 mb-0 max-h-[30vh] overflow-auto pl-4 font-mono text-xs">
            {(m.added ?? []).map((p) => <li key={`A${p}`}><span className="text-content-muted">A</span> {p}</li>)}
            {(m.modified ?? []).map((p) => <li key={`M${p}`}><span className="text-content-muted">M</span> {p}</li>)}
          </ul>
        </div>
      )}
      {canRework && notes.length > 0 && (
        <fieldset className="mt-2 mb-0 rounded-control border border-border-subtle px-2.5 py-1.5 text-[12.5px]">
          <legend className="px-1 text-content-muted">Open notes from the reviews, sent with the rework</legend>
          {notes.map((n) => (
            <label key={key(n)} data-open-note className="flex cursor-pointer items-start gap-2 py-0.5">
              <input type="checkbox" className="mt-0.5" checked={!unticked.has(key(n))}
                onChange={() => setUnticked((was) => { const next = new Set(was); if (!next.delete(key(n))) next.add(key(n)); return next })} />
              <span><b>{n.role}</b>: {n.text}</span>
            </label>
          ))}
        </fieldset>
      )}
      <Facts j={j} />
    </Pane>
  )
}

const key = (n: OpenNote) => `${n.role}: ${n.text}`

/** A link styled as the template's secondary button. */
function btn(text: string) {
  return <span className="inline-flex items-center rounded-control border border-border-subtle bg-surface-raised px-3.5 py-2 text-sm font-medium text-content hover:border-brand">{text}</span>
}

function SpecTab({ j, spec, onEdit }: { j: Job; spec: string | null; onEdit: (t: string) => void }) {
  const { toast, setDirty } = useUi()
  if (j.stage !== 'backlog') return <Md html={md(spec)} />
  const save = async () => {
    const res = await api('PUT', `/api/jobs/${j.id}/spec`, spec ?? '', 'text/markdown')
    if (res.ok) { setDirty(false); toast(res.message || 'spec saved') } else toast(res.message, true)
  }
  return (
    <div className="grid h-full min-h-0 grid-cols-1 gap-3 md:grid-cols-2">
      <div className="flex min-h-0 flex-col gap-2">
        <textarea id="spec-editor" spellCheck={false} value={spec ?? ''} onChange={(e) => onEdit(e.target.value)}
          className={cn(control, 'min-h-[200px] flex-1 resize-none font-mono text-[12.5px]')} />
        <Actions className="mt-0">
          <Button id="spec-save" onClick={save}>Save spec</Button>
          <span className="text-xs text-content-muted">Edit on the left; the preview is live.</span>
        </Actions>
      </div>
      <Md id="spec-preview" html={md(spec)} className="overflow-auto rounded-control border border-border-subtle px-3.5 py-1" />
    </div>
  )
}

function ArtifactsTab({ j, files }: { j: Job; files: string[] }) {
  const [viewer, setViewer] = useState<{ file: string; text: string } | null>(null)
  const all = ['spec.md', ...files.filter((f) => f !== 'spec.md')]
  const pick = async (file: string) => setViewer({ file, text: (await getText(`/state/jobs/${j.id}/${file}`)) || '(empty)' })
  return (
    <div className="grid h-full min-h-0 grid-cols-1 gap-3 md:grid-cols-[220px_1fr]">
      <div className="flex flex-col gap-0.5 overflow-auto">
        {all.map((f) => (
          <a key={f} href="#" data-file={f} onClick={(e) => { e.preventDefault(); pick(f) }}
            className={cn('rounded-control px-1.5 py-0.5 font-mono text-xs text-brand no-underline', f === viewer?.file && 'on bg-brand-subtle')}>{f}</a>
        ))}
      </div>
      <div id="viewer" className="min-h-0 overflow-auto">
        {!viewer ? <p className="text-content-muted">Pick a file.</p>
          : viewer.file.endsWith('.md') ? <Md html={md(viewer.text)} />
          : <pre className="m-0 overflow-auto rounded-control border border-border-subtle bg-surface-sunken px-2.5 py-2 font-mono text-[12.5px] break-words whitespace-pre-wrap">{viewer.text}</pre>}
      </div>
    </div>
  )
}

function timelineText(e: FactoryEvent): string {
  if (e.kind === 'stage') return `${e.from ?? '∅'} → ${e.to}${e.by ? ` (${e.by})` : ''}${e.reason ? ` [${e.reason}]` : ''}`
  if (e.kind === 'cost') return `cost $${Number(e.costUsd).toFixed(2)}, ${Math.round(Number(e.durationMs) / 1000)}s`
  return `${e.kind}${e.agent ? ` ${e.agent}` : ''}${e.round ? ` r${e.round}` : ''}${e.detail ? ` — ${e.detail}` : ''}`
}

function Timeline({ j }: { j: Job }) {
  const { events } = useData()
  const items = events.filter((e) => e.job === j.id || (j.idea && e.idea === j.idea && !e.job))
  return (
    <ul data-timeline className="m-0 list-none p-0 text-[12.5px]">
      {items.map((e, i) => (
        <li key={i} className="grid grid-cols-[80px_1fr] gap-2 border-b border-dotted border-border-subtle py-0.5">
          <time className="font-mono text-content-muted">{new Date(e.ts ?? '').toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', second: '2-digit' })}</time>
          <span>{timelineText(e)}</span>
        </li>
      ))}
    </ul>
  )
}
