import { useEffect, useRef } from 'react'
import { useData } from '@/app/data'
import { useUi } from '@/app/ui'
import { epicName, offTheBoard } from '@/lib/epics'

/**
 * Work that leaves the board for the Epics page takes the human along (spec 40; contract, "The move is shown"), so a card
 * never just vanishes. An id is announced once and never forgotten: a board read empty during a restart moves nothing.
 */
export function EpicMoves() {
  const { board, sessions, ready } = useData()
  const { view, setView, open, toast } = useUi()
  const seen = useRef<Set<string> | null>(null)
  useEffect(() => {
    if (!ready) return
    const there = offTheBoard(board, sessions)
    const known = seen.current
    seen.current = new Set([...(known ?? []), ...there.map((i) => i.id)])
    const moved = known ? there.filter((i) => !known.has(i.id)) : []
    if (!moved.length) return
    toast(moved.map((i) => `${epicName(i)} is on the Epics page now. Implement its first feature there.`).join('\n'), false, { sticky: true })
    // The epic's own window may be open over the board, and stays open; anyone else's keeps the page it is on.
    const own = !open || sessions.some((x) => x.id === open.id && moved.some((i) => i.id === x.idea))
    if (view === 'board' && own) setView('epics')
  }, [board, sessions, ready, view, setView, open, toast])
  return null
}
