// What the old page kept in its global `state` besides the polled files: the open card, the toast, the cards with
// an approve in flight, the armed Abandon, the view. Every write goes through `api` and then refreshes the polls.
import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { api } from '@/lib/api'
import { COLUMNS, stateOf } from '@/lib/board'
import type { Board } from '@/lib/types'
import { keys, useServerMerging } from './data'

/** What a move was refused for, and the job's state then: once that changes, a Ready card no longer shows it. */
export type Refusal = { text: string; state: string }
export type OpenKind = 'job' | 'idea' | 'session' | 'new-session'
export type Open = { kind: OpenKind; id: string | null; focusRework?: boolean; dropped?: boolean; n: number }
export type View = 'board' | 'epics' | 'evals' | 'issues' | 'checklist'
/** A feature by its epic and its number in the epic's list. */
export type FeatureAt = { epic: string; k: number }
export type ToastState = { text: string; error: boolean; sticky: boolean; n: number } | null

type Ui = {
  view: View
  setView: (v: View) => void
  /** The feature whose page is open, or null for the table (spec 32). */
  feature: FeatureAt | null
  /** The issue that is unfolded on the Issues tab, or null; setting one does not go there. */
  issue: string | null
  setIssue: (id: string | null) => void
  open: Open | null
  openModal: (kind: OpenKind, id: string | null, opts?: { focusRework?: boolean; dropped?: boolean }) => void
  /** Asks first while the spec has unsaved edits; `force` skips that, for a close that follows a write. */
  closeModal: (force?: boolean) => void
  /** Whether the open job's spec has unsaved edits; its editor sets it. */
  isDirty: () => boolean
  setDirty: (on: boolean) => void
  toastState: ToastState
  /** An error (a refusal) stays until dismissed; so does a `sticky` message. Anything else fades after 4 s. */
  toast: (text: string, error?: boolean, opts?: { sticky?: boolean }) => void
  dismissToast: () => void
  moving: ReadonlySet<string>
  /** The jobs whose merge this page asked for, from the drop until the board has been read after it. */
  mergingHere: ReadonlySet<string>
  /** A refused approval per job, kept until its next try succeeds (contract, "Board columns and stages"). */
  refusals: ReadonlyMap<string, Refusal>
  move: (id: string, to: string, note?: string) => Promise<boolean>
  refresh: () => Promise<void>
  armed: string | null
  abandon: (key: string, now?: boolean) => Promise<void>
}

const UiContext = createContext<Ui | null>(null)

export function useUi(): Ui {
  const ui = useContext(UiContext)
  if (!ui) throw new Error('useUi must be used inside UiProvider.')
  return ui
}

/** The jobs that are merging: what the server says, and at once what this page has just asked for. */
export function useMerging(): ReadonlySet<string> {
  const { mergingHere } = useUi()
  return new Set([...useServerMerging(), ...mergingHere])
}

/**
 * The column a Ready card is shown in while its move is under way, from the drop until the board has been read after it: Done
 * while it merges, Building while its rework is sent or, after a drop there, while its note is written. Null: where its stage says.
 */
export function useHeading(): (j: { id: string; stage: string }) => 'done' | 'building' | null {
  const merging = useMerging()
  const { moving, open } = useUi()
  return (j) => (j.stage !== 'ready' ? null
    : merging.has(j.id) ? 'done'
    : moving.has(j.id) || (open?.kind === 'job' && open.id === j.id && open.dropped) ? 'building' : null)
}

/** The Epics view is the one with an address: #epics, and #epics/I-NNN/<k> for a feature's page (contract, "The Epics page"). */
function epicsAddress(): { view: View; feature: FeatureAt | null } | null {
  const m = /^#epics(?:\/(I-\d+)\/(\d+))?$/.exec(location.hash)
  return m ? { view: 'epics', feature: m[1] ? { epic: m[1], k: Number(m[2]) } : null } : null
}

const TOAST_MS = 4000
const ARM_MS = 4000
let opened = 0

export function UiProvider({ children }: { children: ReactNode }) {
  const qc = useQueryClient()
  const [{ view, feature }, setAt] = useState(() => epicsAddress() ?? { view: 'board' as View, feature: null })
  // A link, Back and Forward change the hash; leaving it by one of them goes back to the board.
  useEffect(() => {
    const follow = () => setAt((was) => epicsAddress() ?? (was.view === 'epics' ? { view: 'board', feature: null } : was))
    window.addEventListener('hashchange', follow)
    return () => window.removeEventListener('hashchange', follow)
  }, [])
  const setView = useCallback((v: View) => {
    const hash = v === 'epics' ? '#epics' : ''
    if (location.hash !== hash) history.pushState(null, '', hash || location.pathname + location.search)
    setAt({ view: v, feature: null })
  }, [])
  const [issue, setIssue] = useState<string | null>(null)
  const [open, setOpen] = useState<Open | null>(null)
  const [toastState, setToast] = useState<ToastState>(null)
  const [moving, setMoving] = useState<ReadonlySet<string>>(new Set())
  const [mergingHere, setMergingHere] = useState<ReadonlySet<string>>(new Set())
  const [refusals, setRefusals] = useState<ReadonlyMap<string, Refusal>>(new Map())
  const [armed, setArmed] = useState<string | null>(null)
  const dirty = useRef(false)
  const toastTimer = useRef<ReturnType<typeof setTimeout>>(undefined)
  const armTimer = useRef<ReturnType<typeof setTimeout>>(undefined)
  const movingNow = useRef(new Set<string>())
  const openRef = useRef<Open | null>(null)
  useEffect(() => { openRef.current = open }, [open])

  const toast = useCallback((text: string, error = false, opts: { sticky?: boolean } = {}) => {
    const sticky = error || !!opts.sticky
    setToast({ text, error, sticky, n: ++opened })
    clearTimeout(toastTimer.current)
    if (!sticky) toastTimer.current = setTimeout(() => setToast(null), TOAST_MS)
  }, [])

  const dismissToast = useCallback(() => { clearTimeout(toastTimer.current); setToast(null) }, [])

  const refresh = useCallback(async () => {
    await Promise.all([keys.board, keys.events, keys.sessions, keys.canary, keys.merging].map((queryKey) => qc.invalidateQueries({ queryKey })))
  }, [qc])

  const openModal = useCallback((kind: OpenKind, id: string | null, opts: { focusRework?: boolean; dropped?: boolean } = {}) => {
    if (openRef.current?.id !== id) dirty.current = false
    setOpen({ kind, id, focusRework: opts.focusRework, dropped: opts.dropped, n: ++opened })
  }, [])

  const closeModal = useCallback((force = false) => {
    if (!force && dirty.current && !confirm('Discard unsaved spec edits?')) return
    dirty.current = false
    setOpen(null)
  }, [])

  const setMove = (id: string, on: boolean) => {
    if (on) movingNow.current.add(id); else movingNow.current.delete(id)
    setMoving(new Set(movingNow.current))
  }

  const move = useCallback(async (id: string, to: string, note?: string) => {
    // Already on its way; a second request would be refused.
    if (movingNow.current.has(id)) {
      if (to !== 'approved') toast(`${id} is already moving`, true)
      return false
    }
    const state = () => stateOf(id, qc.getQueryData<Board>(keys.board)?.jobs ?? [])
    const before = state()
    if (to === 'approved' || to === 'done') setMove(id, true)
    if (to === 'done') setMergingHere((m) => new Set(m).add(id))
    if (to === 'done') toast(`${id}: merging…`)
    const res = await api('POST', `/api/jobs/${id}/move`, note ? { to, note } : { to })
    if (res.ok) toast(`${id} → ${to === 'discarded' ? 'discarded' : to === 'approved' ? 'Approved' : COLUMNS.find((c) => c.key === to)?.label ?? to}`)
    else toast(res.message || 'refused', true)
    await refresh()
    if (to === 'approved' || to === 'done') {
      const after = state()
      // A refusal that changed the job left a flag on it, which says more.
      const flagged = to === 'done' && after !== before
      setRefusals((m) => { const n = new Map(m); if (res.ok || flagged) n.delete(id); else n.set(id, { text: res.message || 'refused', state: after }); return n })
    }
    // Only once the board has been read again: until then it still has the job in Ready, and the card would go there and back.
    setMove(id, false)
    if (to === 'done') { setMergingHere((m) => { const n = new Set(m); n.delete(id); return n }) }
    return res.ok
  }, [toast, refresh, qc])

  // An Ideas card's Abandon asks first: a second click within 4 s abandons. In the opened idea or session it
  // abandons at once (`now`), opening it having been the confirmation.
  const armedRef = useRef<string | null>(null)
  const abandon = useCallback(async (key: string, now = false) => {
    clearTimeout(armTimer.current)
    if (!now && armedRef.current !== key) {
      armedRef.current = key
      setArmed(key)
      armTimer.current = setTimeout(() => { armedRef.current = null; setArmed(null) }, ARM_MS)
      return
    }
    armedRef.current = null
    setArmed(null)
    const r = key.startsWith('S-')
      ? await api('POST', `/api/sessions/${key}/close`, { abandon: true })
      : await api('POST', `/api/ideas/${key}/abandon`, {})
    toast(r.ok ? `${key} abandoned` : r.message, !r.ok)
    const o = openRef.current
    if (r.ok && (o?.kind === 'idea' || o?.kind === 'session') && o.id === key) setOpen(null)
    await refresh()
  }, [toast, refresh])

  const isDirty = useCallback(() => dirty.current, [])
  const setDirty = useCallback((on: boolean) => { dirty.current = on }, [])

  const value = useMemo<Ui>(() => ({
    view, setView, feature, issue, setIssue, open, openModal, closeModal, isDirty, setDirty, toastState, toast, dismissToast, moving, mergingHere, refusals, move, refresh, armed, abandon,
  }), [view, setView, feature, issue, open, openModal, closeModal, isDirty, setDirty, toastState, toast, dismissToast, moving, mergingHere, refusals, move, refresh, armed, abandon])

  return <UiContext.Provider value={value}>{children}</UiContext.Provider>
}
