// Spec 25: while the page is open, the app badge counts what waits on the human (jobs, and since spec 46 issues and
// sessions), and each new one shows one OS notification, once they allowed it with the Notify control (never asked on load).
import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { HIDDEN_POLL, useData } from '@/app/data'
import { issuesQuery } from '@/lib/issues'
import { alertsFor, issueAsks, newAsks, sessionAsks, showBadge, waitingCount, type Asks, type Seen } from '@/lib/pwa'

const supported = () => typeof Notification !== 'undefined'

function notify(messages: string[]) {
  if (!supported() || Notification.permission !== 'granted') return
  for (const m of messages) {
    // renotify, which TypeScript does not know: without it the same words again only replace the old one, with no pop-up.
    const options = { tag: m, renotify: true, icon: '/icon-192.png' }
    try { new Notification(m, options) } catch { /* Chrome on Android has no such constructor; the badge still counts */ }
  }
}

export function AppAlerts() {
  const { board, boardReadAt, canary, sessions, ready } = useData()
  const issues = useQuery({ ...issuesQuery, refetchInterval: 30_000, ...HIDDEN_POLL }).data
  const seen = useRef<Seen | null>(null)
  const issuesSeen = useRef<Asks | null>(null)
  const sessionsSeen = useRef<Asks | null>(null)
  const [permission, setPermission] = useState(() => (supported() ? Notification.permission : 'denied'))

  useEffect(() => {
    if (!boardReadAt) return   // before the first read the board is empty: not a baseline
    const r = alertsFor(seen.current, board.jobs, canary)
    seen.current = r.seen
    notify(r.messages)
  }, [board, boardReadAt, canary])

  useEffect(() => {
    if (!issues) return
    const r = newAsks(issuesSeen.current, issueAsks(issues))
    issuesSeen.current = r.seen
    notify(r.messages)
  }, [issues])

  useEffect(() => {
    if (!ready) return
    const r = newAsks(sessionsSeen.current, sessionAsks(sessions))
    sessionsSeen.current = r.seen
    notify(r.messages)
  }, [sessions, ready])

  useEffect(() => {
    if (boardReadAt) showBadge(waitingCount(board.jobs, issues ?? [], sessions))
  }, [board, boardReadAt, issues, sessions])

  if (permission !== 'default') return null
  return (
    <button id="notify" type="button" title="Show a notification when a job is ready for review or blocked, a fix or a brief waits for you, or the canary fails"
      onClick={async () => setPermission(await Notification.requestPermission())}
      className="mt-0.5 rounded-control border border-border-subtle bg-surface-sunken px-3 py-1.5 text-xs text-content">
      Notify
    </button>
  )
}
