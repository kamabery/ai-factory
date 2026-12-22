import { useEffect, useState } from 'react'
import { useData } from '@/app/data'
import { useUi } from '@/app/ui'
import { Button } from '@/components/ui/button'
import { getText } from '@/lib/api'
import { md } from '@/lib/markdown'
import { Actions, Body, CloseButton, FlagBox, Head, Md, SubMeta, Tabs, Title } from './Modal'
import { OutputPane } from './OutputPane'

function SpecText({ id }: { id: string }) {
  const [text, setText] = useState('')
  useEffect(() => { getText(`/state/jobs/${id}/spec.md`).then((t) => setText(t ?? '')) }, [id])
  return <Md html={md(text)} data-idea-spec />
}

/** An idea card opens its specs waiting for approval, its brief, and the spec-writer's output (contract, "Dashboard API"). */
export function IdeaModal({ id }: { id: string }) {
  const { board } = useData()
  const { abandon, move, moving, openModal } = useUi()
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
            {(spec || canAbandon) && (
              <Actions>
                {spec && <Button id="idea-approve-btn" disabled={moving.has(spec)} onClick={() => move(spec, 'approved')}>{moving.has(spec) ? 'Approving…' : `Approve ${spec}`}</Button>}
                {spec && <Button id="idea-edit-btn" variant="secondary" onClick={() => openModal('job', spec)}>Edit</Button>}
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
