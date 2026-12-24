import { useCanaryDue } from '@/app/data'

/** "canary due" by the run-mode chip (contract, "Canary", "Why it is due"): quiet while the templates' infrastructure is proven. */
export function CanaryDueChip() {
  const d = useCanaryDue()
  if (!d?.due) return null
  const why = (d.reasons ?? []).join('; ')
  return (
    <span id="canary-due" data-canary-due title="A canary deploys a sample app first, so a broken template fails there and not in the new app"
      className="mt-1.5 text-xs text-content-muted">
      canary due{why ? `: ${why}` : ''} · the next new app's first deploy runs it (~{d.typicalMinutes ?? 15} min)
    </span>
  )
}
