import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useData } from '@/app/data'
import { useUi } from '@/app/ui'
import { api } from '@/lib/api'
import { cn } from '@/lib/cn'
import { parked } from '@/lib/epics'
import { Button } from './ui/button'
import { phaseSteps, type Phase } from '@/lib/session'
import type { Idea, Product, Result } from '@/lib/types'

export const productKey = (idea: string) => ['product', idea]

/** GET /api/ideas/<I>/product answers the product, or { ok: false, message } when PRODUCT.md cannot be read. */
async function readProduct(idea: string): Promise<Product | Result> {
  const r = await fetch(`/api/ideas/${idea}/product`, { cache: 'no-store' })
  try { return (await r.json()) as Product | Result } catch { return { ok: false, message: `HTTP ${r.status}` } }
}

/** A list epic's `product`: read again when a feature starts or changes (the board records both), not only after 60 s. */
export const productQuery = (i: Pick<Idea, 'id' | 'features' | 'edits'>) => ({
  queryKey: [...productKey(i.id), i.features?.length ?? 0, i.edits?.length ?? 0], queryFn: () => readProduct(i.id), staleTime: 60_000,
})

/** The New repo chip and its four steps, the current one lit (contract, "The phase"). */
/** A repo idea's steps; `prototype` adds Prototype after Grill (spec 30). */
export function RepoSteps({ phase, prototype = false }: { phase: Phase; prototype?: boolean }) {
  return (
    <div className="meta">
      <span data-repo-chip className="chip kind border-brand text-brand">New repo</span>
      {phaseSteps(phase, null, true, prototype || phase.name === 'prototype').map((st) => (
        <span key={st.key} data-repo-step data-state={st.state}
          className={cn('text-xs', st.state === 'now' ? 'font-semibold text-brand' : st.state === 'done' ? 'text-content' : 'text-content-muted')}>
          {st.label}
        </span>
      ))}
    </div>
  )
}

/**
 * A list epic's next move (specs 22, 32), in its group of the Epics table, and on the next feature's page (`dismiss`
 * false: the epic is not dismissed from there): Implement its next feature in a session of its own, or Dismiss. While a session
 * works on a feature, the card shows it instead; a PRODUCT.md that cannot be read leaves Dismiss only.
 */
export function RepoActions({ idea, dismiss = true }: { idea: string; dismiss?: boolean }) {
  const { sessions, board } = useData()
  const { openModal, setView, toast, refresh } = useUi()
  const qc = useQueryClient()
  const [busy, setBusy] = useState(false)
  const product = useQuery(productQuery(board.ideas.find((i) => i.id === idea) ?? { id: idea })).data
  const open = sessions.find((x) => x.from === idea && !parked(x, board))
  const stop = (e: React.MouseEvent) => e.stopPropagation()
  const write = async (action: 'implement' | 'dismiss') => {
    setBusy(true)
    const r = await api('POST', `/api/ideas/${idea}/${action}`, {})
    await qc.invalidateQueries({ queryKey: productKey(idea) })
    await refresh()
    setBusy(false)
    if (!r.ok) { toast(r.message || 'refused', true); return }
    // Its card is on the board now, so the human goes there with it (spec 37).
    if (action === 'implement') { setView('board'); openModal('session', r.message) }
    else toast(`${idea} dismissed`)
  }
  const refused = product && 'ok' in product && !product.ok ? product.message : null
  const p = product && 'features' in product ? product : null
  const next = p?.features.find((f) => f.k === p.next)
  const first = !!p && p.features.every((f) => !f.idea)
  // The next move is the card's call to action: a full-width primary button on its own row (Kurt, spec 28).
  const cta = 'w-full whitespace-normal font-semibold'
  return (
    <div data-repo-actions className="mt-2 flex flex-col gap-1.5" onClick={stop}>
      {open ? (
        <Button type="button" data-feature-open data-cta className={cta} onClick={() => openModal('session', open.id)}>
          {open.id} is working on {open.feature}
        </Button>
      ) : next ? (
        <Button type="button" data-implement data-cta disabled={busy} className={cta} onClick={() => write('implement')}>
          {first ? 'Implement first feature' : `Implement ${next.heading}`}
        </Button>
      ) : null}
      {dismiss && <div className="meta">
        {!open && next && <span data-next-feature className="text-xs text-content-muted">{next.heading}</span>}
        {!open && !next && refused && <span data-product-error className="text-xs text-intent-danger">{refused.replace(/^product refused: /, '')}</span>}
        <button type="button" data-dismiss disabled={busy} className="chip action cursor-pointer bg-surface-raised text-content" onClick={() => write('dismiss')}>Dismiss</button>
      </div>}
    </div>
  )
}
