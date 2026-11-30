// Spec 25: while the page is open, the app badge counts the jobs waiting on the human, and each transition that needs
// them shows one OS notification, once the human has allowed it with the Notify control (never asked on load).
import { useEffect, useRef, useState } from 'react'
import { useData } from '@/app/data'
import { alertsFor, showBadge, waitingCount, type Seen } from '@/lib/pwa'

const supported = () => typeof Notification !== 'undefined'

export function AppAlerts() {
  const { board, boardReadAt, canary } = useData()
  const seen = useRef<Seen | null>(null)
  const [permission, setPermission] = useState(() => (supported() ? Notification.permission : 'denied'))

  useEffect(() => {
    if (!boardReadAt) return   // before the first read the board is empty: not a baseline
    showBadge(waitingCount(board.jobs))
    const r = alertsFor(seen.current, board.jobs, canary)
    seen.current = r.seen
    if (!supported() || Notification.permission !== 'granted') return
    for (const m of r.messages) new Notification(m, { tag: m, icon: '/icon-192.png' })
  }, [board, boardReadAt, canary])

  if (permission !== 'default') return null
  return (
    <button id="notify" type="button" title="Show a notification when a job is ready for review or blocked, or the canary fails"
      onClick={async () => setPermission(await Notification.requestPermission())}
      className="mt-0.5 rounded-control border border-border-subtle bg-surface-sunken px-3 py-1.5 text-xs text-content">
      Notify
    </button>
  )
}
