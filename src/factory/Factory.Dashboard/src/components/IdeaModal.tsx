import { useEffect, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useData } from '@/app/data'
import { useUi } from '@/app/ui'
import { Button } from '@/components/ui/button'
import { api, getJson, getText } from '@/lib/api'
import { md } from '@/lib/markdown'
import { Actions, Body, CloseButton, FlagBox, Head, Md, SubMeta, Tabs, Title } from './Modal'
import { OutputPane } from './OutputPane'

function SpecText({ id }: { id: string }) {
  const [text, setText] = useState('')
  useEffect(() => { getText(`/state/jobs/${id}/spec.md`).then((t) => setText(t ?? '')) }, [id])
  return <Md html={md(text)} data-idea-spec />
}

/** One window for an idea (spec 40): its conversation when it has one, else what is known of it. */
export function IdeaWindow({ id }: { id: string }) {
  const { openModal } = useUi()
  const { data, isPending } = useQuery({ queryKey: ['idea-session', id], queryFn: () => getJson<{ id: string | null }>(`/api/ideas/${id}/session`), retry: false, staleTime: 0, gcTime: 0 })
  const session = data?.id
  useEffect(() => { if (session) openModal('session', session) }, [session, openModal])
  return isPending || session ? <Head><CloseButton /><Title>{id}</Title></Head> : <IdeaModal id={id} />
}

/**
 * An idea with no conversation, such as one from the CLI: its specs waiting for approval, its brief, and the spec-writer's
 * output (contract, "Dashboard API"). Talk to Claude starts one that knows them.
 */
function IdeaModal({ id }: { id: string }) {
  const { board, config } = useData()
  const { abandon, move, moving, openModal, refresh, toast } = useUi()
  const [picked, setTab] = useState<string | null>(null)
  const [brief, setBrief] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  useEffect(() => { getText(`/state/ideas/${id}/brief.md`).then((t) => setBrief(t ?? '')) }, [id])
  const idea = board.ideas.find((x) => x.id === id)
  const specs = board.jobs.filter((j) => j.stage === 'backlog' && j.idea === id).map((j) => j.id)
  // An empty brief is worth a tab only when there is nothing better to read.
  const tabs = [...specs, ...(brief || specs.length === 0 ? ['brief'] : []), 'output']
  const tab = picked && tabs.includes(picked) ? picked : tabs[0]
  const spec = specs.includes(tab) ? tab : null
  const canTalk = idea?.status === 'drafting' && !idea.kind && !!brief && config.enabled
  const talk = async () => {
    setBusy(true)
    const r = await api('POST', `/api/ideas/${id}/session`)
    if (!r.ok) { toast(r.message || 'refused', true); setBusy(false); return }
    openModal('session', r.message)
    await refresh()
  }
  const canAbandon = idea && ['waiting', 'drafting', 'failed'].includes(idea.status)
  return (
    <>
      <Head>
        <CloseButton />
        {idea ? (
          <>
            <Title>{idea.text}</Title>
            <SubMeta>
              {idea.id} · {idea.status}{idea.target && <> · target <code>{idea.target}</code></>}{idea.jobs?.length ? ` · ${idea.jobs.join(', ')}` : ''}
            </SubMeta>
            {idea.reason && <FlagBox>{idea.reason}</FlagBox>}
            {(spec || canAbandon || canTalk) && (
              <Actions>
                {spec && <Button id="idea-approve-btn" disabled={moving.has(spec)} onClick={() => move(spec, 'approved')}>{moving.has(spec) ? 'Approving…' : `Approve ${spec}`}</Button>}
                {spec && <Button id="idea-edit-btn" variant="secondary" onClick={() => openModal('job', spec)}>Edit</Button>}
                {canTalk && <Button id="idea-talk-btn" variant="secondary" disabled={busy} onClick={talk}>Talk to Claude</Button>}
                {canAbandon && <Button id="idea-abandon-btn" variant={spec ? 'secondary' : 'danger'} disabled={busy} onClick={() => { setBusy(true); abandon(idea.id, true) }}>Abandon{spec ? ' idea' : ''}</Button>}
              </Actions>
            )}
          </>
        ) : <p>{id} is not on the board.</p>}
      </Head>
      <Tabs tabs={tabs} tab={tab} onTab={setTab} />
      <Body>
        {spec && <SpecText key={spec} id={spec} />}
        {tab === 'brief' && <Md html={md(brief === '' ? '(no brief)' : brief ?? '')} data-brief />}
        {tab === 'output' && <OutputPane kind="idea" id={id} files={[]} />}
      </Body>
    </>
  )
}
